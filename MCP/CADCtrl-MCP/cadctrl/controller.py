"""AutoCAD COM 控制器。

稳定性设计（对应 docs/PITFALLS.md）：
- 所有 COM 调用经 COMExecutor 的单一 STA 线程串行执行（线程安全）
- 单次 COM 调用级重试：CAD 忙碌(RPC_E_CALL_REJECTED)/瞬态保存冲突
- 每次工具操作使用独立撤销组（UNDO 1 只撤销一步）
- CAD 进程退出后自动重置连接状态，下次调用重连
- 启动弹窗后台清理（图形修复/许可证/缺失字体等）
- FILEDIA/CMDDIA 连接后立即关闭，避免文件/命令对话框阻塞
- 截图优先 PrintWindow（不受遮挡），重生成后再截
- SaveAs 后校验文件真实落盘；DXF 使用格式码避免静默失败
"""

from __future__ import annotations

import io
import json
import logging
import math
import os
import re
import subprocess
import tempfile
import time
from contextlib import contextmanager
from typing import Any, Dict, List, Optional, Tuple

import pythoncom
import win32com.client

from .com_executor import COMExecutor
from .com_utils import DEAD_COM_HRESULTS, call_with_retry
from .config import get_config
from .winutil import PopupDismisser, capture_window, find_acad_exe

logger = logging.getLogger("cadctrl.controller")

# acad.exe SaveAs 格式码（AcSaveAsType）。不同版本支持的码不同，按"新→旧"依次尝试，
# 最后回退到 SaveAs(path) 让 CAD 按扩展名自动判定。
_DWG_FORMAT_CODES = {
    "2018": 64, "2013": 60, "2010": 48, "2007": 36, "2004": 24, "2000": 12,
}
_DXF_FORMAT_CODES = {
    "2018": 65, "2013": 61, "2010": 49, "2007": 37, "2004": 25, "2000": 13,
}

_FRIENDLY_TYPES = {
    "AcDbLine": "line",
    "AcDbCircle": "circle",
    "AcDbArc": "arc",
    "AcDbEllipse": "ellipse",
    "AcDbPolyline": "polyline",
    "AcDb2dPolyline": "polyline",
    "AcDb3dPolyline": "polyline",
    "AcDbText": "text",
    "AcDbMText": "mtext",
    "AcDbHatch": "hatch",
    "AcDbPoint": "point",
    "AcDbBlockReference": "block_reference",
    "AcDbDimension": "dimension",
    "AcDbAlignedDimension": "dimension",
    "AcDbRotatedDimension": "dimension",
    "AcDbRadialDimension": "dimension",
    "AcDbDiametricDimension": "dimension",
    "AcDb2LineAngularDimension": "dimension",
    "AcDb3PointAngularDimension": "dimension",
    "AcDbAttributeDefinition": "attribute_definition",
}

_VALID_LINEWEIGHTS = [
    0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211,
]


class CADController:
    def __init__(self) -> None:
        self.app = None
        self.doc = None
        self.executor = COMExecutor()
        self.last_error: str = ""
        self.last_connect_error: str = ""

        cfg = get_config()
        self.cad_cfg = cfg.get("cad", {})
        self.cad_type = str(self.cad_cfg.get("type", "AUTOCAD"))
        self.startup_wait_time = int(self.cad_cfg.get("startup_wait_time", 20))
        self.command_delay = float(self.cad_cfg.get("command_delay", 0.5))
        self.dismiss_popups = bool(self.cad_cfg.get("dismiss_popups", True))
        self.dismiss_timeout = float(self.cad_cfg.get("dismiss_timeout", 60))
        self.acad_exe_candidates = [str(p) for p in (self.cad_cfg.get("acad_exe") or [])]
        self.visible = bool(self.cad_cfg.get("visible", True))
        self.plot_device = str(self.cad_cfg.get("plot_device", "PublishToWeb PNG.pc3"))
        self.allow_pngout = bool(self.cad_cfg.get("allow_pngout", False))
        # AutoCAD 首次 PlotToFile 会忽略 layout 设置（按设备默认 1:1 出图），
        # 每个文档先预热一次才能稳定获得“范围 + 适配纸张”的结果。
        self._plot_warmed = False
        logger.info("CAD 控制器已初始化 (type=%s, command_delay=%.2fs)", self.cad_type, self.command_delay)

    # ==================== 连接状态 / 启动 ====================

    def is_running(self) -> bool:
        return self.app is not None and self.doc is not None

    def reset_connection(self) -> None:
        self.app = None
        self.doc = None
        self._plot_warmed = False

    def progid_candidates(self) -> Tuple[List[str], str]:
        return self._get_app_info()

    def acad_exe_path(self) -> Optional[str]:
        return find_acad_exe(self.acad_exe_candidates)

    def _get_app_info(self) -> Tuple[List[str], str]:
        """返回 (候选 COM ProgID 列表, 显示名)"""
        app_map = {
            "autocad": (["AutoCAD.Application"], "AutoCAD"),
            "gcad": (["GCAD.Application", "GstarCAD.Application"], "浩辰CAD"),
            "gstarcad": (["GCAD.Application", "GstarCAD.Application"], "浩辰CAD"),
            "zwcad": (["ZWCAD.Application"], "中望CAD"),
        }
        base_ids, app_name = app_map.get(
            self.cad_type.lower(), (["AutoCAD.Application"], "AutoCAD")
        )

        candidates: List[str] = []
        custom = str((get_config().get("cad") or {}).get("progid") or "").strip()
        if custom:
            candidates.append(custom)
        if self.cad_type.lower() == "autocad":
            candidates.extend(self._discover_autocad_progids())
        candidates.extend(base_ids)

        seen = set()
        unique: List[str] = []
        for prog_id in candidates:
            if prog_id and prog_id not in seen:
                seen.add(prog_id)
                unique.append(prog_id)
        return unique, app_name

    @staticmethod
    def _discover_autocad_progids() -> List[str]:
        """从注册表发现版本化 ProgID（AutoCAD.Application.25.1 等），版本倒序"""
        prefix = "AutoCAD.Application."
        found: List[str] = []
        try:
            import winreg

            with winreg.OpenKey(winreg.HKEY_CLASSES_ROOT, "") as root:
                index = 0
                while True:
                    try:
                        name = winreg.EnumKey(root, index)
                        index += 1
                    except OSError:
                        break
                    if name.startswith(prefix):
                        found.append(name)
        except Exception as exc:
            logger.warning("扫描 AutoCAD 版本化 ProgID 失败: %s", exc)
            return []

        def version_key(name: str) -> tuple:
            try:
                return tuple(int(x) for x in name[len(prefix):].split("."))
            except ValueError:
                return ()

        return sorted(found, key=version_key, reverse=True)

    @staticmethod
    def _com_error_text(exc: BaseException) -> str:
        parts: List[str] = []
        hresult = getattr(exc, "hresult", None)
        if hresult is not None:
            parts.append(f"HRESULT 0x{hresult & 0xFFFFFFFF:08X}")
        info = tuple(getattr(exc, "excepinfo", None) or ())
        if len(info) > 3 and info[3]:
            parts.append(str(info[3]))
        return " ".join(parts) if parts else str(exc)

    def start_cad(self) -> bool:
        """连接/启动 CAD 并准备一个文档（在 COM 线程上执行）

        顺序：连接已运行实例 → Dispatch 启动 → acad.exe 冷启动（可选）
        每一步都记录候选 ProgID 与实际错误，失败原因写入 last_connect_error。
        """
        if self.is_running():
            return True

        if bool(self.cad_cfg.get("kill_existing_on_start", False)):
            from .winutil import kill_acad_processes

            logger.warning("配置要求启动前结束现有 CAD 进程")
            kill_acad_processes()

        old_app = self.app
        self.reset_connection()
        failures: List[str] = []

        try:
            pythoncom.CoInitialize()
            app_ids, app_name = self._get_app_info()
            logger.info("%s 候选 ProgID: %s", app_name, app_ids)

            dismisser: Optional[PopupDismisser] = None
            try:
                if self.dismiss_popups:
                    dismisser = PopupDismisser(self.dismiss_timeout).start()

                # 1) 连接已运行实例
                for app_id in app_ids:
                    try:
                        logger.info("尝试连接已运行的 %s（%s）...", app_name, app_id)
                        self.app = win32com.client.GetActiveObject(app_id)
                        logger.info("已连接到运行中的 %s", app_name)
                        break
                    except Exception as exc:
                        logger.info("未找到运行中的实例（%s）: %s", app_id, self._com_error_text(exc))
                        failures.append(f"{app_id}: {self._com_error_text(exc)}")

                # 2) Dispatch 启动新实例
                if self.app is None:
                    for app_id in app_ids:
                        try:
                            logger.info("Dispatch 启动 %s（%s）...", app_name, app_id)
                            self.app = win32com.client.Dispatch(app_id)
                            break
                        except Exception as exc:
                            logger.info("Dispatch 失败（%s）: %s", app_id, self._com_error_text(exc))
                            failures.append(f"{app_id}: {self._com_error_text(exc)}")
                    if self.app is not None:
                        logger.info("等待 CAD 初始化 %ss...", self.startup_wait_time)
                        time.sleep(self.startup_wait_time)

                # 3) 冷启动 acad.exe（可自动关闭启动弹窗）
                if self.app is None and bool(self.cad_cfg.get("cold_start", True)):
                    start_failures = self._cold_start(app_ids, app_name)
                    failures.extend(start_failures)

                if self.app is None:
                    raise RuntimeError(f"无法连接或启动{app_name}（候选 ProgID: {app_ids}）")

                try:
                    hwnd = self._call(getattr, self.app, "HWND")
                    if dismisser is not None:
                        dismisser.set_main_hwnd(hwnd)
                except Exception:
                    pass

                self._call(setattr, self.app, "Visible", self.visible)

                docs = self._call(getattr, self.app, "Documents")
                if self._call(getattr, docs, "Count") == 0:
                    logger.info("没有打开的文档，新建一个...")
                    self.doc = self._call_attr(docs, "Add")
                else:
                    try:
                        self.doc = self._call(getattr, self.app, "ActiveDocument")
                    except Exception:
                        # 配置为"启动不新建文档"时没有活动文档；绝不关闭用户已打开的图纸
                        logger.info("无活动文档，改为新建文档")
                        self.doc = self._call_attr(docs, "Add")

                time.sleep(2)
                if self.doc is None:
                    raise RuntimeError("无法获取有效的 Document 对象")

                name = self._call(getattr, self.doc, "Name")
                version = self._safe_attr(self.app, "Version", "?")
                logger.info("CAD 就绪: %s v%s，文档=%s", app_name, version, name)
                self._init_environment()
                self.last_connect_error = ""
                return True
            finally:
                if dismisser is not None:
                    dismisser.stop()
        except Exception as exc:
            logger.exception("启动 CAD 失败")
            detail = str(exc)
            if failures:
                unique_failures = list(dict.fromkeys(failures))
                detail = f"{detail}；各 ProgID 尝试结果: {'; '.join(unique_failures)}"
            self.last_connect_error = detail
            self.reset_connection()
            return False
        finally:
            if old_app is not None:
                try:
                    del old_app
                except Exception:
                    pass

    def _cold_start(self, app_ids: List[str], app_name: str) -> List[str]:
        """用 acad.exe 冷启动，轮询等待 ROT 中出现实例；返回失败信息列表"""
        exe = find_acad_exe(self.acad_exe_candidates)
        if not exe:
            logger.error("冷启动失败：未找到 acad.exe（请在 config.json 的 cad.acad_exe 配置）")
            return ["cold_start: 未找到 acad.exe"]

        script_path = ""
        try:
            fd, script_path = tempfile.mkstemp(prefix="cadctrl_boot_", suffix=".scr")
            with os.fdopen(fd, "w", encoding="utf-8") as f:
                f.write("FILEDIA\n0\nCMDDIA\n0\n")
            args = [exe, "/s", "/nologo", "/pl", "/b", script_path]
            logger.info("冷启动: %s", " ".join(args))
            subprocess.Popen(args, close_fds=True)
        except Exception as exc:
            logger.error("acad.exe 启动失败: %s", exc)
            return [f"cold_start: {exc}"]

        timeout = float(self.cad_cfg.get("startup_wait_time", 20)) + self.dismiss_timeout
        deadline = time.time() + timeout
        while time.time() < deadline:
            for app_id in app_ids:
                try:
                    self.app = win32com.client.GetActiveObject(app_id)
                    logger.info("冷启动后已连接到 %s（%s）", app_name, app_id)
                    return []
                except Exception:
                    continue
            time.sleep(2)

        logger.error("冷启动超时（%.0fs）：未能在 ROT 中发现 %s 实例", timeout, app_name)
        return [f"cold_start: {timeout:.0f}s 内未连接到实例"]

    def _init_environment(self) -> None:
        """连上 CAD 后的环境初始化：关文件/命令对话框（踩坑 1.2）"""
        try:
            # 前导减号命令不弹对话框；Visible=False 时也只走命令行模式
            self._call_attr(self.doc, "SendCommand", "FILEDIA 0 CMDDIA 0\n")
            time.sleep(0.3)
            logger.info("已设置 FILEDIA=0 CMDDIA=0")
        except Exception as exc:
            logger.warning("设置 FILEDIA/CMDDIA 失败（不影响绘图，但保存/样式命令可能弹窗）: %s", exc)

    # ==================== COM 调用基础设施 ====================

    def _call(self, fn, *args, **kwargs):
        """带重试执行单次 COM 调用；CAD 已退出时重置连接状态"""
        try:
            return call_with_retry(fn, args, kwargs)
        except Exception as exc:
            if getattr(exc, "hresult", None) in DEAD_COM_HRESULTS:
                logger.warning("CAD 进程已退出，重置连接（下次调用将重新启动）")
                self.reset_connection()
            raise

    def _call_attr(self, obj, name: str, *args, **kwargs):
        """带重试执行 obj.name(*args)；成员查找本身也被重试保护"""
        return call_with_retry(lambda: getattr(obj, name)(*args, **kwargs), (), {}, retry_attr=name)

    @staticmethod
    def _safe_attr(obj, name: str, default=None):
        try:
            return getattr(obj, name)
        except Exception:
            return default

    def _ms(self):
        return self._call(getattr, self.doc, "ModelSpace")

    def _pt(self, point) -> "win32com.client.VARIANT":
        if point is None or len(point) < 2:
            raise ValueError(f"坐标点至少需要两个分量: {point}")
        x, y = float(point[0]), float(point[1])
        z = float(point[2]) if len(point) > 2 else 0.0
        return win32com.client.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [x, y, z])

    @contextmanager
    def _undo_group(self):
        """把本次操作打包成独立撤销组（UNDO 1 正好撤销一步）"""
        doc = self.doc
        self._call_attr(doc, "StartUndoMark")
        try:
            yield
        finally:
            try:
                self._call_attr(doc, "EndUndoMark")
            except Exception:
                pass  # 文档已切换等极端情况，标记随文档重置

    @staticmethod
    def _friendly_type(object_name: str) -> str:
        return _FRIENDLY_TYPES.get(object_name, object_name)

    @classmethod
    def _read_color(cls, obj) -> Optional[int]:
        for name in ("color", "Color", "ColorIndex"):
            raw = cls._safe_attr(obj, name)
            if raw is None:
                continue
            if isinstance(raw, int):
                return raw
            idx = cls._safe_attr(raw, "ColorIndex")
            if idx is not None:
                return int(idx)
        return None

    @staticmethod
    def _write_color(entity, color: int) -> None:
        try:
            entity.color = color  # gen_py 静态包装下为小写 color
        except AttributeError:
            entity.Color = color  # 动态派发大小写不敏感

    @staticmethod
    def _unpack_point(value) -> Optional[List[float]]:
        if value is None:
            return None
        try:
            return [float(x) for x in pythoncom.unpack_variant(value)]
        except Exception:
            try:
                return [float(x) for x in value]
            except Exception:
                return None

    @classmethod
    def _bbox_of(cls, entity) -> Optional[List[float]]:
        """GetBoundingBox 真值框 → [minX, minY, maxX, maxY]"""
        try:
            raw = entity.GetBoundingBox()
            if not raw or len(raw) < 2:
                return None
            mn = cls._unpack_point(raw[0])
            mx = cls._unpack_point(raw[1])
            if not mn or not mx:
                return None
            return [round(mn[0], 6), round(mn[1], 6), round(mx[0], 6), round(mx[1], 6)]
        except Exception:
            return None

    def _apply_style(self, entity, layer=None, color=None, lineweight=None) -> None:
        if layer:
            target_layer = self._ensure_layer(layer)
            self._call(setattr, entity, "Layer", self._call(getattr, target_layer, "Name"))
        if color is not None:
            self._call(self._write_color, entity, color)
        if lineweight is not None:
            lw = self.validate_lineweight(lineweight)
            try:
                self._call(setattr, entity, "Lineweight", lw)
            except AttributeError:
                self._call(setattr, entity, "LineWeight", lw)

    def validate_lineweight(self, lineweight) -> Optional[int]:
        if lineweight is None:
            return None
        if lineweight in _VALID_LINEWEIGHTS:
            return lineweight
        logger.warning("线宽 %s 不在有效值列表，使用默认 0", lineweight)
        return 0

    # ==================== 绘图 ====================

    def draw_line(self, start, end, layer=None, color=None, lineweight=None):
        if not self.is_running():
            return None
        try:
            start_array, end_array = self._pt(start), self._pt(end)
            with self._undo_group():
                line = self._call_attr(self._ms(), "AddLine", start_array, end_array)
                self._apply_style(line, layer, color, lineweight)
            logger.debug("已绘制直线: %s -> %s", start, end)
            return line
        except Exception as exc:
            self.last_error = f"绘制直线失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_circle(self, center, radius, layer=None, color=None, lineweight=None):
        if not self.is_running():
            return None
        if radius <= 0:
            self.last_error = f"绘制圆失败: 半径({radius})必须为正数"
            logger.error(self.last_error)
            return None
        try:
            with self._undo_group():
                circle = self._call_attr(self._ms(), "AddCircle", self._pt(center), radius)
                self._apply_style(circle, layer, color, lineweight)
            logger.debug("已绘制圆: 中心=%s 半径=%s", center, radius)
            return circle
        except Exception as exc:
            self.last_error = f"绘制圆失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_arc(self, center, radius, start_angle, end_angle, layer=None, color=None, lineweight=None):
        if not self.is_running():
            return None
        if radius <= 0:
            self.last_error = f"绘制圆弧失败: 半径({radius})必须为正数"
            logger.error(self.last_error)
            return None
        try:
            with self._undo_group():
                arc = self._call_attr(
                    self._ms(), "AddArc", self._pt(center), radius,
                    math.radians(start_angle), math.radians(end_angle),
                )
                self._apply_style(arc, layer, color, lineweight)
            logger.debug("已绘制圆弧: 中心=%s 半径=%s 角度=%s~%s", center, radius, start_angle, end_angle)
            return arc
        except Exception as exc:
            self.last_error = f"绘制圆弧失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_ellipse(self, center, major_axis, minor_axis, rotation=0, layer=None, color=None, lineweight=None):
        if not self.is_running():
            return None
        if major_axis <= 0 or minor_axis <= 0 or minor_axis > major_axis:
            self.last_error = (
                f"绘制椭圆失败: 长轴({major_axis})必须为正且不小于短轴({minor_axis})"
            )
            logger.error(self.last_error)
            return None
        try:
            rotation_rad = math.radians(rotation or 0)
            major_vector = win32com.client.VARIANT(
                pythoncom.VT_ARRAY | pythoncom.VT_R8,
                [major_axis * math.cos(rotation_rad), major_axis * math.sin(rotation_rad), 0],
            )
            with self._undo_group():
                ellipse = self._call_attr(
                    self._ms(), "AddEllipse", self._pt(center), major_vector, minor_axis / major_axis
                )
                self._apply_style(ellipse, layer, color, lineweight)
            logger.debug("已绘制椭圆: 中心=%s 长轴=%s 短轴=%s", center, major_axis, minor_axis)
            return ellipse
        except Exception as exc:
            self.last_error = f"绘制椭圆失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_polyline(self, points, closed=False, layer=None, color=None, lineweight=None):
        if not self.is_running():
            return None
        try:
            processed = [
                (p[0], p[1], p[2] if len(p) > 2 else 0) for p in points
            ]
            flat = [float(coord) for point in processed for coord in point]
            point_array = win32com.client.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, flat)
            with self._undo_group():
                polyline = self._call_attr(self._ms(), "AddPolyline", point_array)
                if closed and len(processed) > 2:
                    self._call(setattr, polyline, "Closed", True)
                self._apply_style(polyline, layer, color, lineweight)
            logger.debug("已绘制多段线: %s 点, closed=%s", len(points), closed)
            return polyline
        except Exception as exc:
            self.last_error = f"绘制多段线失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_rectangle(self, corner1, corner2, layer=None, color=None, lineweight=None):
        if not self.is_running():
            return None
        try:
            x1, y1 = float(corner1[0]), float(corner1[1])
            x2, y2 = float(corner2[0]), float(corner2[1])
            z = float(corner1[2]) if len(corner1) > 2 else 0.0
            points = [(x1, y1, z), (x2, y1, z), (x2, y2, z), (x1, y2, z), (x1, y1, z)]
            return self.draw_polyline(points, True, layer, color, lineweight)
        except Exception as exc:
            self.last_error = f"绘制矩形失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_point(self, position, layer=None, color=None):
        if not self.is_running():
            return None
        try:
            with self._undo_group():
                point = self._call_attr(self._ms(), "AddPoint", self._pt(position))
                self._apply_style(point, layer, color)
            return point
        except Exception as exc:
            self.last_error = f"绘制点失败: {exc}"
            logger.error(self.last_error)
            return None

    def _text_style_exists(self, name: str) -> bool:
        styles = self._call(getattr, self.doc, "TextStyles")
        for i in range(self._call(getattr, styles, "Count")):
            style = self._call_attr(styles, "Item", i)
            if str(self._safe_attr(style, "Name", "")).casefold() == name.casefold():
                return True
        return False

    def draw_text(self, position, text, height=2.5, rotation=0, layer=None, color=None, style=None):
        if not self.is_running():
            return None
        try:
            with self._undo_group():
                text_obj = self._call_attr(self._ms(), "AddText", text, self._pt(position), height)
                if rotation:
                    self._call(setattr, text_obj, "Rotation", math.radians(rotation))
                if style:
                    if not self._text_style_exists(style):
                        raise ValueError(
                            f"文字样式 '{style}' 不存在，请先调用 cad_create_text_style 创建"
                        )
                    self._call(setattr, text_obj, "StyleName", style)
                self._apply_style(text_obj, layer, color)
            logger.debug("已添加文字: '%s' 位置=%s 高度=%s", text, position, height)
            return text_obj
        except Exception as exc:
            self.last_error = f"添加文字失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_mtext(self, position, text, width=0, height=None, rotation=0, layer=None, color=None):
        if not self.is_running():
            return None
        try:
            with self._undo_group():
                mtext = self._call_attr(self._ms(), "AddMText", self._pt(position), float(width), text)
                if height is not None:
                    self._call(setattr, mtext, "Height", height)
                if rotation:
                    self._call(setattr, mtext, "Rotation", math.radians(rotation))
                self._apply_style(mtext, layer, color)
            logger.debug("已添加多行文字: '%s'", text[:40])
            return mtext
        except Exception as exc:
            self.last_error = f"添加多行文字失败: {exc}"
            logger.error(self.last_error)
            return None

    def draw_hatch(self, points, pattern_name="SOLID", scale=1.0, layer=None, color=None):
        if not self.is_running():
            return None
        closed_polyline = None
        try:
            if not points or len(points) < 3:
                self.last_error = "创建填充失败: 至少需要 3 个点"
                logger.error(self.last_error)
                return None
            with self._undo_group():
                closed_polyline = self.draw_polyline(points, closed=True, layer=layer)
                if not closed_polyline:
                    self.last_error = "创建填充失败: 无法创建边界多段线"
                    logger.error(self.last_error)
                    return None
                hatch = self._call_attr(self._ms(), "AddHatch", 0, pattern_name, True)
                object_ids = win32com.client.VARIANT(
                    pythoncom.VT_ARRAY | pythoncom.VT_DISPATCH, [closed_polyline]
                )
                self._call_attr(hatch, "AppendOuterLoop", object_ids)
                self._call(setattr, hatch, "PatternScale", scale)
                self._apply_style(hatch, layer, color)
                self._call_attr(hatch, "Evaluate")
            logger.debug("已创建填充: %s scale=%s", pattern_name, scale)
            return hatch
        except Exception as exc:
            if closed_polyline is not None:
                try:
                    self._call_attr(closed_polyline, "Delete")
                except Exception:
                    pass
            self.last_error = f"创建填充失败: {exc}"
            logger.error(self.last_error)
            return None

    def add_dimension(
        self,
        dim_type: str,
        point1,
        point2,
        text_position=None,
        second_point=None,
        angle_degrees=0,
        leader_length=None,
        textheight=5,
        layer=None,
        color=None,
    ):
        """添加标注。

        dim_type:
          aligned/linear: point1~point2 为尺寸界线两点，text_position 为文字位置
          diametric: point1/point2 为直径尺寸线的两个定义点
          radial: point1 为圆心，point2 为圆周上的点
          angular: point1 为顶点，point2 为第一条边端点，second_point 为第二条边端点
        """
        if not self.is_running():
            return None
        dim_type = (dim_type or "aligned").lower()
        try:
            if text_position is None:
                if second_point is not None:
                    text_position = (
                        (point1[0] + point2[0] + second_point[0]) / 3,
                        (point1[1] + point2[1] + second_point[1]) / 3,
                        0,
                    )
                else:
                    text_position = (
                        (point1[0] + point2[0]) / 2,
                        (point1[1] + point2[1]) / 2 + 5,
                        0,
                    )

            ms = self._ms()
            with self._undo_group():
                if dim_type == "aligned":
                    dim = self._call_attr(
                        ms, "AddDimAligned", self._pt(point1), self._pt(point2), self._pt(text_position)
                    )
                elif dim_type == "linear":
                    dim = self._call_attr(
                        ms, "AddDimRotated", self._pt(point1), self._pt(point2),
                        self._pt(text_position), math.radians(angle_degrees),
                    )
                elif dim_type == "diametric":
                    length = leader_length if leader_length is not None else 20.0
                    dim = self._call_attr(
                        ms, "AddDimDiametric", self._pt(point1), self._pt(point2), length
                    )
                elif dim_type == "radial":
                    length = leader_length if leader_length is not None else 20.0
                    dim = self._call_attr(
                        ms, "AddDimRadial", self._pt(point1), self._pt(point2), length
                    )
                elif dim_type == "angular":
                    if second_point is None:
                        raise ValueError("角度标注需要 second_point（第二条边的端点）")
                    dim = self._call_attr(
                        ms, "AddDimAngular", self._pt(point1), self._pt(point2),
                        self._pt(second_point), self._pt(text_position),
                    )
                else:
                    raise ValueError(f"不支持的标注类型: {dim_type}")

                if textheight is not None:
                    self._call(setattr, dim, "TextHeight", textheight)
                self._apply_style(dim, layer, color)
            logger.info("已添加 %s 标注: %s -> %s", dim_type, point1, point2)
            return dim
        except Exception as exc:
            self.last_error = f"添加标注失败: {exc}"
            logger.error(self.last_error)
            return None

    # ==================== 查询 ====================

    def get_entity_info(self, entity, include_bbox: bool = False) -> Dict[str, Any]:
        info = {
            "handle": str(self._safe_attr(entity, "Handle", "")),
            "entity_type": self._friendly_type(str(self._safe_attr(entity, "ObjectName", ""))),
            "layer": self._safe_attr(entity, "Layer"),
            "color": self._read_color(entity),
        }
        if include_bbox:
            info["bbox"] = self._bbox_of(entity)
        return info

    def list_entities(self, entity_type=None, limit=50, include_bbox=False) -> Dict[str, Any]:
        if not self.is_running():
            return {"total": 0, "entities": []}
        ms = self._ms()
        total = self._call(getattr, ms, "Count")
        entities = []
        for i in range(total):
            info = self.get_entity_info(self._call_attr(ms, "Item", i), include_bbox)
            if entity_type and info["entity_type"].lower() != entity_type.lower():
                continue
            entities.append(info)
            if len(entities) >= limit:
                break
        return {"total": total, "entities": entities}

    def _entity_properties(self, entity, handle: str) -> Dict[str, Any]:
        object_name = str(self._safe_attr(entity, "ObjectName", ""))
        props: Dict[str, Any] = {
            "handle": str(handle),
            "entity_type": self._friendly_type(object_name),
            "layer": self._safe_attr(entity, "Layer"),
            "color": self._read_color(entity),
            "linetype": self._safe_attr(entity, "Linetype"),
            "lineweight": self._safe_attr(entity, "Lineweight"),
            "bbox": self._bbox_of(entity),
        }

        detail: Dict[str, Any] = {}
        if object_name == "AcDbLine":
            detail["start_point"] = self._unpack_point(self._safe_attr(entity, "StartPoint"))
            detail["end_point"] = self._unpack_point(self._safe_attr(entity, "EndPoint"))
            detail["length"] = self._safe_attr(entity, "Length")
        elif object_name == "AcDbCircle":
            detail["center"] = self._unpack_point(self._safe_attr(entity, "Center"))
            detail["radius"] = self._safe_attr(entity, "Radius")
            detail["area"] = self._safe_attr(entity, "Area")
        elif object_name == "AcDbArc":
            detail["center"] = self._unpack_point(self._safe_attr(entity, "Center"))
            detail["radius"] = self._safe_attr(entity, "Radius")
            start_rad = self._safe_attr(entity, "StartAngle")
            end_rad = self._safe_attr(entity, "EndAngle")
            detail["start_angle"] = math.degrees(start_rad) if start_rad is not None else None
            detail["end_angle"] = math.degrees(end_rad) if end_rad is not None else None
        elif object_name == "AcDbEllipse":
            detail["center"] = self._unpack_point(self._safe_attr(entity, "Center"))
            detail["radius_ratio"] = self._safe_attr(entity, "RadiusRatio")
            detail["start_param"] = self._safe_attr(entity, "StartParam")
            detail["end_param"] = self._safe_attr(entity, "EndParam")
        elif object_name == "AcDbPoint":
            detail["coordinates"] = self._unpack_point(self._safe_attr(entity, "Coordinates"))
        elif object_name == "AcDbText":
            detail["text"] = self._safe_attr(entity, "TextString")
            detail["insertion_point"] = self._unpack_point(self._safe_attr(entity, "InsertionPoint"))
            detail["height"] = self._safe_attr(entity, "Height")
            rotation_rad = self._safe_attr(entity, "Rotation")
            detail["rotation"] = math.degrees(rotation_rad) if rotation_rad is not None else None
            detail["style"] = self._safe_attr(entity, "StyleName")
        elif object_name == "AcDbMText":
            detail["text"] = self._safe_attr(entity, "TextString")
            detail["insertion_point"] = self._unpack_point(self._safe_attr(entity, "InsertionPoint"))
            detail["width"] = self._safe_attr(entity, "Width")
            detail["height"] = self._safe_attr(entity, "Height")
        elif object_name in ("AcDbPolyline", "AcDb2dPolyline", "AcDb3dPolyline"):
            coords = self._safe_attr(entity, "Coordinates") or []
            step = 2 if object_name == "AcDbPolyline" else 3
            detail["coordinates"] = [list(coords[i : i + step]) for i in range(0, len(coords), step)]
            detail["closed"] = bool(self._safe_attr(entity, "Closed", False))
            detail["length"] = self._safe_attr(entity, "Length")
        elif object_name == "AcDbHatch":
            detail["pattern_name"] = self._safe_attr(entity, "PatternName")
            detail["area"] = self._safe_attr(entity, "Area")
        elif object_name == "AcDbBlockReference":
            detail["name"] = self._safe_attr(entity, "Name")
            detail["insertion_point"] = self._unpack_point(self._safe_attr(entity, "InsertionPoint"))
            detail["x_scale"] = self._safe_attr(entity, "XScaleFactor")
            detail["y_scale"] = self._safe_attr(entity, "YScaleFactor")
            rotation_rad = self._safe_attr(entity, "Rotation")
            detail["rotation"] = math.degrees(rotation_rad) if rotation_rad is not None else None
            try:
                attrs = self._call_attr(entity, "GetAttributes")
                detail["attributes"] = [
                    {
                        "tag": self._safe_attr(attr, "TagString"),
                        "text": self._safe_attr(attr, "TextString"),
                    }
                    for attr in (attrs or [])
                ]
            except Exception:
                pass
        elif object_name.startswith("AcDb") and "Dimension" in object_name:
            detail["dimension_text"] = self._safe_attr(entity, "DimensionText")
            detail["measurement"] = self._safe_attr(entity, "Measurement")
            detail["text_override"] = self._safe_attr(entity, "TextOverride")
            detail["text_position"] = self._unpack_point(self._safe_attr(entity, "TextPosition"))

        props["properties"] = detail
        return props

    def get_entity_properties(self, handle: str) -> Dict[str, Any]:
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        entity = self._get_entity_by_handle(handle)
        return self._entity_properties(entity, str(handle))

    def get_entity_bbox(self, handle: str) -> Dict[str, Any]:
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        entity = self._get_entity_by_handle(handle)
        bbox = self._bbox_of(entity)
        if bbox is None:
            raise RuntimeError("该实体不支持 GetBoundingBox")
        return {
            "handle": str(handle),
            "entity_type": self._friendly_type(str(self._safe_attr(entity, "ObjectName", ""))),
            "bbox": bbox,
            "width": round(bbox[2] - bbox[0], 6),
            "height": round(bbox[3] - bbox[1], 6),
        }

    def get_drawing_info(self) -> Dict[str, Any]:
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        ms = self._ms()
        total = self._call(getattr, ms, "Count")
        type_counts: Dict[str, int] = {}
        extents: Optional[List[float]] = None
        for i in range(total):
            entity = self._call_attr(ms, "Item", i)
            friendly = self._friendly_type(str(self._safe_attr(entity, "ObjectName", "")))
            type_counts[friendly] = type_counts.get(friendly, 0) + 1
            bbox = self._bbox_of(entity)
            if bbox:
                if extents is None:
                    extents = list(bbox)
                else:
                    extents = [
                        min(extents[0], bbox[0]), min(extents[1], bbox[1]),
                        max(extents[2], bbox[2]), max(extents[3], bbox[3]),
                    ]
        docs = self._call(getattr, self.app, "Documents")
        layers = self._call(getattr, self.doc, "Layers")
        active_layer = self._safe_attr(self._call(getattr, self.doc, "ActiveLayer"), "Name")
        return {
            "document_name": self._call(getattr, self.doc, "Name"),
            "full_name": self._safe_attr(self.doc, "FullName") or None,
            "saved": bool(self._safe_attr(self.doc, "Saved", True)),
            "entity_count": total,
            "layer_count": self._call(getattr, layers, "Count"),
            "active_layer": active_layer,
            "extents": [round(v, 6) for v in extents] if extents else None,
            "type_counts": type_counts,
            "open_documents": self._call(getattr, docs, "Count"),
        }

    def list_layers(self) -> List[Dict[str, Any]]:
        if not self.is_running():
            return []
        active_name = self._call(getattr, self._call(getattr, self.doc, "ActiveLayer"), "Name")
        layer_set = self._call(getattr, self.doc, "Layers")
        layers = []
        for i in range(self._call(getattr, layer_set, "Count")):
            layer = self._call_attr(layer_set, "Item", i)
            name = self._call(getattr, layer, "Name")
            lw = self._safe_attr(layer, "Lineweight")
            lw_mm = round(lw / 100.0, 2) if isinstance(lw, (int, float)) and lw >= 0 else lw
            layers.append(
                {
                    "name": name,
                    "color": self._read_color(layer),
                    "linetype": self._safe_attr(layer, "Linetype"),
                    "lineweight_mm": lw_mm,
                    "is_current": name == active_name,
                    "is_frozen": bool(self._safe_attr(layer, "Freeze", False)),
                    "is_locked": bool(self._safe_attr(layer, "Lock", False)),
                    "is_on": bool(self._safe_attr(layer, "LayerOn", True)),
                }
            )
        return layers

    def list_blocks(self) -> List[Dict[str, Any]]:
        if not self.is_running():
            return []
        blocks = []
        try:
            block_set = self._call(getattr, self.doc, "Blocks")
            for i in range(self._call(getattr, block_set, "Count")):
                block = self._call_attr(block_set, "Item", i)
                name = str(self._call(getattr, block, "Name"))
                if not name.startswith("*"):
                    blocks.append({"name": name, "entity_count": self._safe_attr(block, "Count", 0)})
        except Exception as exc:
            logger.error("列出图块失败: %s", exc)
        return blocks

    def get_drawing_stats(self) -> Dict[str, Any]:
        if not self.is_running():
            return {"running": False}
        return {
            "running": True,
            "entity_count": self._call(getattr, self._ms(), "Count"),
            "layer_count": self._call(getattr, self._call(getattr, self.doc, "Layers"), "Count"),
            "document_name": self._call(getattr, self.doc, "Name"),
        }

    def list_open_drawings(self) -> List[Dict[str, Any]]:
        if self.app is None:
            return []
        docs = self._call(getattr, self.app, "Documents")
        active_name = self._safe_attr(self._safe_attr(self.app, "ActiveDocument"), "FullName")
        result = []
        for i in range(self._call(getattr, docs, "Count")):
            doc = self._call_attr(docs, "Item", i)
            full = self._safe_attr(doc, "FullName")
            result.append(
                {
                    "name": self._call(getattr, doc, "Name"),
                    "full_name": full,
                    "active": bool(full and active_name and os.path.normcase(str(full)) == os.path.normcase(str(active_name))),
                }
            )
        return result

    # ==================== 修改 ====================

    def _get_entity_by_handle(self, handle: str):
        entity = self._call_attr(self.doc, "HandleToObject", str(handle))
        if entity is None:
            raise ValueError(f"未找到句柄为 {handle} 的实体")
        return entity

    def erase_entity(self, handle: str) -> bool:
        if not self.is_running():
            return False
        try:
            with self._undo_group():
                self._call_attr(self._get_entity_by_handle(handle), "Delete")
            return True
        except Exception as exc:
            self.last_error = f"删除实体失败: {exc}"
            logger.error(self.last_error)
            return False

    def move_entity(self, handle: str, displacement) -> bool:
        if not self.is_running():
            return False
        try:
            entity = self._get_entity_by_handle(handle)
            with self._undo_group():
                self._call_attr(entity, "Move", self._pt((0, 0, 0)), self._pt(displacement))
            return True
        except Exception as exc:
            self.last_error = f"移动实体失败: {exc}"
            logger.error(self.last_error)
            return False

    def rotate_entity(self, handle: str, base_point, angle_degrees: float) -> bool:
        if not self.is_running():
            return False
        try:
            entity = self._get_entity_by_handle(handle)
            with self._undo_group():
                self._call_attr(entity, "Rotate", self._pt(base_point), math.radians(angle_degrees))
            return True
        except Exception as exc:
            self.last_error = f"旋转实体失败: {exc}"
            logger.error(self.last_error)
            return False

    def scale_entity(self, handle: str, base_point, scale_factor: float) -> bool:
        if not self.is_running():
            return False
        if scale_factor <= 0:
            self.last_error = f"缩放失败: 缩放系数({scale_factor})必须为正数"
            logger.error(self.last_error)
            return False
        try:
            entity = self._get_entity_by_handle(handle)
            with self._undo_group():
                self._call_attr(entity, "ScaleEntity", self._pt(base_point), scale_factor)
            return True
        except Exception as exc:
            self.last_error = f"缩放实体失败: {exc}"
            logger.error(self.last_error)
            return False

    def copy_entity(self, handle: str, displacement):
        if not self.is_running():
            return None
        try:
            entity = self._get_entity_by_handle(handle)
            with self._undo_group():
                copy = self._call_attr(entity, "Copy")
                if copy is not None and displacement:
                    self._call_attr(copy, "Move", self._pt((0, 0, 0)), self._pt(displacement))
            return copy
        except Exception as exc:
            self.last_error = f"复制实体失败: {exc}"
            logger.error(self.last_error)
            return None

    def mirror_entity(self, handle: str, point1, point2):
        if not self.is_running():
            return None
        try:
            entity = self._get_entity_by_handle(handle)
            with self._undo_group():
                mirrored = self._call_attr(entity, "Mirror", self._pt(point1), self._pt(point2))
            return mirrored
        except Exception as exc:
            self.last_error = f"镜像实体失败: {exc}"
            logger.error(self.last_error)
            return None

    def offset_entity(self, handle: str, distance: float) -> List[Any]:
        if not self.is_running():
            return []
        try:
            entity = self._get_entity_by_handle(handle)
            with self._undo_group():
                result = self._call_attr(entity, "Offset", distance)
            return list(result) if result else []
        except Exception as exc:
            self.last_error = f"偏移实体失败: {exc}"
            logger.error(self.last_error)
            return []

    def array_linear_entity(self, handle: str, count: int, displacement) -> List[Any]:
        if not self.is_running():
            return []
        try:
            src = self._get_entity_by_handle(handle)
            dx, dy = float(displacement[0]), float(displacement[1])
            dz = float(displacement[2]) if len(displacement) > 2 else 0.0
            copies = []
            with self._undo_group():
                for i in range(1, count):
                    copy = self._call_attr(src, "Copy")
                    self._call_attr(
                        copy, "Move", self._pt((0, 0, 0)), self._pt((dx * i, dy * i, dz * i))
                    )
                    copies.append(copy)
            return copies
        except Exception as exc:
            self.last_error = f"线性阵列失败: {exc}"
            logger.error(self.last_error)
            return []

    def array_polar_entity(self, handle: str, count: int, center, total_angle_degrees=360.0) -> List[Any]:
        if not self.is_running():
            return []
        try:
            src = self._get_entity_by_handle(handle)
            step = math.radians(total_angle_degrees / count)
            center_pt = self._pt(center)
            copies = []
            with self._undo_group():
                for i in range(1, count):
                    copy = self._call_attr(src, "Copy")
                    self._call_attr(copy, "Rotate", center_pt, step * i)
                    copies.append(copy)
            return copies
        except Exception as exc:
            self.last_error = f"环形阵列失败: {exc}"
            logger.error(self.last_error)
            return []

    def explode_entity(self, handle: str) -> List[Any]:
        if not self.is_running():
            return []
        try:
            entity = self._get_entity_by_handle(handle)
            with self._undo_group():
                result = self._call_attr(entity, "Explode")
            return list(result) if result else []
        except Exception as exc:
            self.last_error = f"分解实体失败: {exc}"
            logger.error(self.last_error)
            return []

    def undo(self) -> bool:
        if not self.is_running():
            return False
        try:
            # 实测 "_.UNDO 1" 不生效，纯英文 "UNDO 1" 可靠
            self._call_attr(self.doc, "SendCommand", "UNDO 1\n")
            time.sleep(self.command_delay)
            return True
        except Exception as exc:
            self.last_error = f"撤销失败: {exc}"
            logger.error(self.last_error)
            return False

    def redo(self) -> bool:
        if not self.is_running():
            return False
        try:
            self._call_attr(self.doc, "SendCommand", "_.REDO\n")
            time.sleep(self.command_delay)
            return True
        except Exception as exc:
            self.last_error = f"重做失败: {exc}"
            logger.error(self.last_error)
            return False

    # ==================== 图层 ====================

    def _iter_layers(self):
        layers = self._call(getattr, self.doc, "Layers")
        for i in range(self._call(getattr, layers, "Count")):
            yield self._call_attr(layers, "Item", i)

    def _ensure_layer(self, layer_name: str):
        """确保图层存在并返回图层对象；不存在则创建（不切换当前图层）"""
        for layer in self._iter_layers():
            if self._call(getattr, layer, "Name").casefold() == layer_name.casefold():
                return layer
        layers = self._call(getattr, self.doc, "Layers")
        with self._undo_group():
            return self._call_attr(layers, "Add", layer_name)

    def create_layer(self, layer_name: str, color=None, linetype=None) -> bool:
        if not self.is_running():
            return False
        try:
            layer = self._ensure_layer(layer_name)
            if color is not None:
                self._call(setattr, layer, "Color", int(color))
            if linetype:
                self._call(setattr, layer, "Linetype", linetype)
            self._call(setattr, self.doc, "ActiveLayer", layer)
            logger.info("已创建/激活图层: %s", layer_name)
            return True
        except Exception as exc:
            self.last_error = f"创建图层失败: {exc}"
            logger.error(self.last_error)
            return False

    def set_current_layer(self, layer_name: str) -> bool:
        if not self.is_running():
            return False
        try:
            for layer in self._iter_layers():
                if self._call(getattr, layer, "Name").casefold() == layer_name.casefold():
                    self._call(setattr, self.doc, "ActiveLayer", layer)
                    logger.info("当前图层切换为: %s", layer_name)
                    return True
            self.last_error = f"图层 {layer_name} 不存在"
            logger.warning(self.last_error)
            return False
        except Exception as exc:
            self.last_error = f"切换图层失败: {exc}"
            logger.error(self.last_error)
            return False

    def set_layer_properties(
        self, layer_name: str, color=None, frozen=None, locked=None, on=None
    ) -> bool:
        if not self.is_running():
            return False
        try:
            for layer in self._iter_layers():
                if self._call(getattr, layer, "Name").casefold() != layer_name.casefold():
                    continue
                if color is not None:
                    self._call(setattr, layer, "Color", int(color))
                if frozen is not None:
                    self._call(setattr, layer, "Freeze", bool(frozen))
                if locked is not None:
                    self._call(setattr, layer, "Lock", bool(locked))
                if on is not None:
                    self._call(setattr, layer, "LayerOn", bool(on))
                logger.info(
                    "图层属性已更新: %s color=%s frozen=%s locked=%s on=%s",
                    layer_name, color, frozen, locked, on,
                )
                return True
            self.last_error = f"图层 {layer_name} 不存在"
            logger.warning(self.last_error)
            return False
        except Exception as exc:
            self.last_error = f"设置图层属性失败: {exc}"
            logger.error(self.last_error)
            return False

    # ==================== 文字样式 ====================

    def create_text_style(self, name: str, font_file: str, big_font_file: Optional[str] = None, height=0.0) -> bool:
        """创建/更新文字样式（SHX 中文必须同时设置大字体，踩坑 2.2/2.3）"""
        if not self.is_running():
            return False
        try:
            is_shx = font_file.lower().endswith(".shx")
            # 命令行 -STYLE 最稳：不弹对话框（前导减号）
            parts = ["-STYLE", name, font_file]
            if is_shx:
                parts.append(big_font_file or "")
            parts.extend([str(height), "1.0", "0", "N", "N", "N"])
            command = " ".join(parts) + "\n"
            self._call_attr(self.doc, "SendCommand", command)
            time.sleep(self.command_delay)

            styles = self._call(getattr, self.doc, "TextStyles")
            for i in range(self._call(getattr, styles, "Count")):
                style = self._call_attr(styles, "Item", i)
                if str(self._safe_attr(style, "Name", "")).casefold() != name.casefold():
                    continue
                # 命令行设置可能在某些版本未生效，读取校验并用 API 兜底
                current_font = str(self._safe_attr(style, "FontFile", "") or "")
                if font_file.casefold() not in current_font.casefold():
                    self._call(setattr, style, "FontFile", font_file)
                if is_shx and big_font_file:
                    current_big = str(self._safe_attr(style, "BigFontFile", "") or "")
                    if big_font_file.casefold() not in current_big.casefold():
                        self._call(setattr, style, "BigFontFile", big_font_file)
                logger.info(
                    "文字样式就绪: %s font=%s big=%s", name,
                    self._safe_attr(style, "FontFile"), self._safe_attr(style, "BigFontFile"),
                )
                return True
            self.last_error = f"文字样式 {name} 创建后无法找到"
            logger.error(self.last_error)
            return False
        except Exception as exc:
            self.last_error = f"创建文字样式失败: {exc}"
            logger.error(self.last_error)
            return False

    # ==================== 块 ====================

    def create_block(self, name: str, base_point=None):
        if not self.is_running():
            return None
        try:
            blocks = self._call(getattr, self.doc, "Blocks")
            for i in range(self._call(getattr, blocks, "Count")):
                block = self._call_attr(blocks, "Item", i)
                if self._call(getattr, block, "Name") == name:
                    return block
            with self._undo_group():
                return self._call_attr(blocks, "Add", self._pt(base_point or (0, 0, 0)), name)
        except Exception as exc:
            self.last_error = f"创建图块失败: {exc}"
            logger.error(self.last_error)
            return None

    def insert_block(self, name: str, position, x_scale=1.0, y_scale=1.0, z_scale=1.0, rotation_degrees=0.0):
        if not self.is_running():
            return None
        try:
            with self._undo_group():
                block_ref = self._call_attr(
                    self._ms(), "InsertBlock", self._pt(position), name,
                    x_scale, y_scale, z_scale, math.radians(rotation_degrees),
                )
            return block_ref
        except Exception as exc:
            self.last_error = f"插入图块失败: {exc}"
            logger.error(self.last_error)
            return None

    # ==================== 文档 ====================

    def new_drawing(self) -> bool:
        if self.app is None:
            return False
        try:
            docs = self._call(getattr, self.app, "Documents")
            self.doc = self._call_attr(docs, "Add")
            self._plot_warmed = False
            logger.info("已新建文档: %s", self._call(getattr, self.doc, "Name"))
            return self.doc is not None
        except Exception as exc:
            self.last_error = f"新建文档失败: {exc}"
            logger.error(self.last_error)
            return False

    def open_drawing(self, file_path: str, read_only: bool = False) -> bool:
        if self.app is None:
            return False
        file_path = os.path.abspath(file_path)
        if not os.path.exists(file_path):
            raise FileNotFoundError(f"文件不存在: {file_path}")
        dismisser = PopupDismisser(self.dismiss_timeout).start() if self.dismiss_popups else None
        try:
            docs = self._call(getattr, self.app, "Documents")
            try:
                opened = self._call_attr(docs, "Open", file_path, bool(read_only))
            except Exception:
                # 某些版本 Open 不接受 ReadOnly 参数
                opened = self._call_attr(docs, "Open", file_path)
            self.doc = opened if opened is not None else self._call(getattr, self.app, "ActiveDocument")
            self._plot_warmed = False
            logger.info("已打开文档: %s (read_only=%s)", file_path, read_only)
            return True
        except Exception as exc:
            self.last_error = f"打开文档失败: {exc}"
            logger.error(self.last_error)
            return False
        finally:
            if dismisser is not None:
                dismisser.stop()

    def activate_drawing(self, target: str) -> bool:
        if self.app is None:
            return False
        try:
            docs = self._call(getattr, self.app, "Documents")
            norm_target = os.path.normcase(os.path.abspath(target)) if os.path.isabs(target) else target.casefold()
            for i in range(self._call(getattr, docs, "Count")):
                doc = self._call_attr(docs, "Item", i)
                full = str(self._safe_attr(doc, "FullName", ""))
                name = str(self._safe_attr(doc, "Name", ""))
                match = (
                    os.path.normcase(full) == norm_target
                    if os.path.isabs(target)
                    else name.casefold() == norm_target
                )
                if match:
                    self._call_attr(doc, "Activate")
                    self.doc = doc
                    self._plot_warmed = False
                    logger.info("已激活文档: %s", name)
                    return True
            self.last_error = f"未找到已打开的文档: {target}"
            logger.warning(self.last_error)
            return False
        except Exception as exc:
            self.last_error = f"激活文档失败: {exc}"
            logger.error(self.last_error)
            return False

    def _check_target_not_occupied(self, file_path: str) -> None:
        """目标文件被其他打开的图纸占用时提前失败（SaveAs 会持续报错且重试无效）"""
        try:
            norm = os.path.normcase(file_path)
            current_name = self._safe_attr(self.doc, "Name")
            docs = self._call(getattr, self.app, "Documents")
            for i in range(self._call(getattr, docs, "Count")):
                doc = self._call_attr(docs, "Item", i)
                full = self._safe_attr(doc, "FullName")
                if full and os.path.normcase(str(full)) == norm:
                    if self._safe_attr(doc, "Name") == current_name:
                        continue
                    raise ValueError(
                        f"目标文件已被其他打开的图纸占用，请先关闭占用它的图纸: {file_path}"
                    )
        except ValueError:
            raise
        except Exception:
            pass

    def _format_codes(self, file_path: str, save_format: Optional[str]) -> List[Optional[int]]:
        ext = os.path.splitext(file_path)[1].lower()
        codes = _DXF_FORMAT_CODES if ext == ".dxf" else _DWG_FORMAT_CODES
        fmt = (save_format or "").strip().lower()
        for token in ("dwg", "dxf"):
            if fmt.startswith(token):
                fmt = fmt[len(token):]
        if fmt in codes:
            return [codes[fmt]]
        # 未指定版本：按"新→旧"逐个尝试，最后让 CAD 按扩展名自行决定
        return list(codes.values()) + [None]

    def save_drawing(self, file_path: str, save_format: Optional[str] = None) -> Dict[str, Any]:
        """保存图纸并校验文件真实落盘；失败抛出 RuntimeError（含每次尝试的详情）"""
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        file_path = os.path.abspath(file_path)
        os.makedirs(os.path.dirname(file_path), exist_ok=True)
        self._check_target_not_occupied(file_path)

        existed = os.path.exists(file_path)
        before_mtime = os.path.getmtime(file_path) if existed else 0.0
        attempts: List[str] = []

        for code in self._format_codes(file_path, save_format):
            try:
                if code is None:
                    self._call_attr(self.doc, "SaveAs", file_path)
                    label = "SaveAs(auto)"
                else:
                    self._call_attr(self.doc, "SaveAs", file_path, code)
                    label = f"SaveAs(code={code})"
                deadline = time.time() + 3.0
                while time.time() < deadline:
                    if os.path.exists(file_path):
                        size = os.path.getsize(file_path)
                        mtime = os.path.getmtime(file_path)
                        if size > 0 and (not existed or mtime > before_mtime):
                            logger.info("图纸已保存: %s (%s, %s bytes)", file_path, label, size)
                            return {"path": file_path, "size": size, "method": label}
                    time.sleep(0.2)
                attempts.append(f"{label}: 调用成功但文件未落盘")
            except Exception as exc:
                attempts.append(f"{label or 'SaveAs'}: {exc}")
                logger.warning("保存尝试失败 (%s): %s", label, exc)

        detail = "；".join(attempts) or "未知原因"
        raise RuntimeError(f"保存图纸失败: {detail}")

    def close_drawing(self, save: bool = False) -> bool:
        """关闭当前文档（save=True 可能在未保存文档上弹保存对话框，默认不保存）"""
        if not self.is_running():
            return False
        try:
            self._call_attr(self.doc, "Close", save)
            self._plot_warmed = False
            try:
                self.doc = self._call(getattr, self.app, "ActiveDocument")
            except Exception:
                self.doc = None
            logger.info("已关闭当前文档（save=%s）", save)
            return True
        except Exception as exc:
            self.last_error = f"关闭文档失败: {exc}"
            logger.error(self.last_error)
            return False

    # ==================== 渲染 / 导出 ====================

    def zoom_extents(self) -> bool:
        """缩放到全图范围。

        优先走应用级 COM ZoomExtents（不经命令行，不会像 SendCommand("-ZOOM E")
        那样在异常状态下把 AutoCAD 卡在缩放提示上）；仅失败时回退命令行。
        """
        if not self.is_running():
            return False
        try:
            self._call_attr(self.app, "ZoomExtents")
            time.sleep(0.3)
            logger.info("已缩放到全图范围（COM ZoomExtents）")
            return True
        except Exception as exc:
            logger.warning("COM ZoomExtents 失败，回退命令行 -ZOOM E: %s", exc)
        try:
            self._call_attr(self.doc, "SendCommand", "-ZOOM E\n")
            time.sleep(0.5)
            logger.info("已缩放到全图范围（-ZOOM E）")
            return True
        except Exception as exc:
            self.last_error = f"缩放全图失败: {exc}"
            logger.error(self.last_error)
            return False

    def zoom_window(self, x1: float, y1: float, x2: float, y2: float) -> bool:
        """缩放到模型坐标窗口 [x1,y1]-[x2,y2]（应用级 COM ZoomWindow，用于局部截图/核对）"""
        if not self.is_running():
            return False
        try:
            p1 = win32com.client.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [float(x1), float(y1), 0.0])
            p2 = win32com.client.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [float(x2), float(y2), 0.0])
            self._call_attr(self.app, "ZoomWindow", p1, p2)
            time.sleep(0.3)
            logger.info("已缩放到窗口 (%s,%s)-(%s,%s)", x1, y1, x2, y2)
            return True
        except Exception as exc:
            self.last_error = f"缩放窗口失败: {exc}"
            logger.error(self.last_error)
            return False

    def plot_png(self, output_path: str, plot_device: Optional[str] = None) -> Dict[str, Any]:
        """把模型空间渲染为 PNG。

        优先用 Plot.PlotToFile + 显式 PNG 绘图仪（PublishToWeb PNG.pc3），
        该路径不依赖命令行交互，不会像 _PNGOUT 那样卡在命令等待上。
        allow_pngout=true 时才回退到 _PNGOUT（部分环境会阻塞，默认禁用）。
        """
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        path = os.path.abspath(output_path)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        if os.path.exists(path):
            os.remove(path)
        device = plot_device or self.plot_device

        self._call_attr(self.doc, "SetVariable", "FILEDIA", 0)
        self._call_attr(self.doc, "SetVariable", "CMDDIA", 0)
        self._call_attr(self.doc, "SetVariable", "BACKGROUNDPLOT", 0)

        try:
            layout = self._call(getattr, self.doc, "ActiveLayout")
            self._call(setattr, layout, "PlotType", 1)  # acExtents
            self._call(setattr, layout, "CenterPlot", True)
            try:
                self._call(setattr, layout, "UseStandardScale", True)
                self._call(setattr, layout, "StandardScale", 0)  # acScaleToFit
            except Exception as exc:
                logger.warning("设置打印比例失败（继续按原设置）: %s", exc)
            plot = self._call(getattr, self.doc, "Plot")
            try:
                self._call(setattr, plot, "QuietErrorMode", True)
            except Exception:
                pass
            if not self._plot_warmed:
                warm_path = path + ".warmup.png"
                try:
                    self._call_attr(plot, "PlotToFile", warm_path, device)
                    self._plot_warmed = True
                    logger.info("已完成首次绘图预热（丢弃预热输出）")
                finally:
                    if os.path.exists(warm_path):
                        try:
                            os.remove(warm_path)
                        except OSError:
                            pass
            self._call_attr(plot, "PlotToFile", path, device)
        except Exception as exc:
            self.last_error = f"PNG 渲染失败（绘图仪 {device}）: {exc}"
            logger.error(self.last_error)
            if not self.allow_pngout:
                raise RuntimeError(self.last_error) from exc
            logger.warning("PlotToFile 失败，回退 _PNGOUT（allow_pngout=true）")
        else:
            deadline = time.time() + 20.0
            while time.time() < deadline:
                if os.path.exists(path) and os.path.getsize(path) > 100:
                    size = os.path.getsize(path)
                    logger.info("已导出 PNG: %s (%s bytes, device=%s)", path, size, device)
                    return {"path": path, "size": size, "device": device, "method": "PlotToFile"}
                time.sleep(0.5)
            raise RuntimeError(f"PlotToFile 已返回但未生成有效 PNG: {path}")

        forward = path.replace("\\", "/")
        self._call_attr(self.doc, "SendCommand", "-ZOOM E\n")
        time.sleep(0.8)
        commands = [f'_PNGOUT "{forward}"\n', f'-PNGOUT "{forward}"\n']
        for command in commands:
            try:
                self._call_attr(self.doc, "SendCommand", command)
            except Exception as exc:
                logger.warning("发送渲染命令失败: %s", exc)
                continue
            deadline = time.time() + 20.0
            while time.time() < deadline:
                if os.path.exists(path) and os.path.getsize(path) > 100:
                    size = os.path.getsize(path)
                    logger.info("已导出 PNG: %s (%s bytes, cmd=%s)", path, size, command.split()[0])
                    return {"path": path, "size": size, "command": command.split()[0], "method": "PNGOUT"}
                time.sleep(0.5)
            logger.warning("渲染命令 %s 未产生输出，尝试下一种", command.split()[0])
        raise RuntimeError("PNG 渲染失败（-ZOOM E 后 _PNGOUT 未产生输出，详见日志）")

    @staticmethod
    def _parse_plot_scale(scale) -> Tuple[float, float]:
        """解析打印比例：'1:5'/'1/5'/(1,5)/0.2 -> (分子, 分母)"""
        if isinstance(scale, str):
            text = scale.strip().replace("：", ":")
            sep = ":" if ":" in text else ("/" if "/" in text else None)
            if sep is None:
                factor = float(text)
                return (factor, 1.0) if factor < 1 else (1.0, factor)
            num, den = text.split(sep, 1)
            return float(num), float(den)
        if isinstance(scale, (tuple, list)) and len(scale) == 2:
            return float(scale[0]), float(scale[1])
        factor = float(scale)
        return (factor, 1.0) if factor < 1 else (1.0, factor)

    def _resolve_media(self, layout, paper: str, landscape: bool = True) -> Tuple[str, int]:
        """从当前绘图仪纸张表选择匹配图幅的规范纸张名，返回 (CanonicalMediaName, PlotRotation)。"""
        key = paper.strip().upper()
        if key.startswith("ISO_"):
            key = key[4:]
        names = [str(n) for n in self._call_attr(layout, "GetCanonicalMediaNames")]
        candidates = [n for n in names if ("_%s_(" % key) in n.upper()]
        if not candidates:
            raise RuntimeError(f"绘图仪纸张表中未找到图幅 {paper}（可用示例: {names[:5]}）")
        full_bleed = [n for n in candidates if "FULL_BLEED" in n.upper()]
        pool = full_bleed or candidates
        exact = [n for n in pool if n.upper().startswith("ISO_" + key + "_(")]
        name = (exact or pool)[0]
        dims = re.search(r"_\(([0-9.]+)_x_([0-9.]+)_mm\)", name, re.I)
        rotation = 0
        if dims:
            w_mm, h_mm = float(dims.group(1)), float(dims.group(2))
            need_rotate = (w_mm < h_mm) if landscape else (w_mm > h_mm)
            rotation = 1 if need_rotate else 0
        return name, rotation

    def plot_pdf(self, output_path: str, plot_device: Optional[str] = None,
                 paper: Optional[str] = None, scale=None,
                 window: Optional[Tuple[float, float, float, float]] = None,
                 landscape: bool = True) -> Dict[str, Any]:
        """把模型空间输出为 PDF（Plot.PlotToFile + DWG To PDF.pc3）。

        传入 paper（如 'A0'/'A1'…）时按标准图幅输出：设置绘图仪 ConfigName、
        选择匹配纸张（优先 ISO_full_bleed 满幅纸）、按 landscape 旋转；
        配合 window=(x1,y1,x2,y2) 以窗口方式按 scale（如 '1:5'）居中打印。
        不传 paper 时保持“范围居中、缩放适配”的旧行为。
        """
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        path = os.path.abspath(output_path)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        if os.path.exists(path):
            os.remove(path)
        device = plot_device or "DWG To PDF.pc3"
        self._call_attr(self.doc, "SetVariable", "FILEDIA", 0)
        self._call_attr(self.doc, "SetVariable", "CMDDIA", 0)
        self._call_attr(self.doc, "SetVariable", "BACKGROUNDPLOT", 0)
        layout = self._call(getattr, self.doc, "ActiveLayout")
        info: Dict[str, Any] = {"device": device}
        if not paper:
            self._call(setattr, layout, "PlotType", 1)  # acExtents
            self._call(setattr, layout, "CenterPlot", True)
            try:
                self._call(setattr, layout, "UseStandardScale", True)
                self._call(setattr, layout, "StandardScale", 0)  # acScaleToFit
            except Exception as exc:
                logger.warning("设置打印比例失败（继续按原设置）: %s", exc)
        else:
            if window is not None and len(window) != 4:
                raise ValueError("window 需为 (x1, y1, x2, y2)")
            try:
                self._call(setattr, layout, "ConfigName", device)
            except Exception as exc:
                logger.warning("设置绘图仪 ConfigName 失败（继续）: %s", exc)
            media_name, rotation = self._resolve_media(layout, paper, landscape)
            self._call(setattr, layout, "CanonicalMediaName", media_name)
            self._call(setattr, layout, "PlotRotation", rotation)
            if window is not None:
                x1, y1, x2, y2 = [float(v) for v in window]
                self._call_attr(
                    layout, "SetWindowToPlot",
                    win32com.client.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [x1, y1]),
                    win32com.client.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [x2, y2]),
                )
                self._call(setattr, layout, "PlotType", 4)  # acWindow（须在 SetWindowToPlot 之后）
            else:
                self._call(setattr, layout, "PlotType", 1)  # acExtents
            self._call(setattr, layout, "CenterPlot", True)
            if scale is not None:
                num, den = self._parse_plot_scale(scale)
                self._call(setattr, layout, "UseStandardScale", False)
                self._call_attr(layout, "SetCustomScale", num, den)
                info["scale"] = f"{num:g}:{den:g}"
            else:
                self._call(setattr, layout, "UseStandardScale", True)
                self._call(setattr, layout, "StandardScale", 0)
            try:
                self._call(setattr, layout, "PlotWithLineweights", True)
                self._call(setattr, layout, "ScaleLineweights", False)
                self._call(setattr, layout, "PlotWithPlotStyles", True)
            except Exception as exc:
                logger.warning("设置线宽/打印样式失败（继续）: %s", exc)
            info.update({"paper": paper, "media": media_name, "rotation": rotation, "window": list(window) if window else None})
        plot = self._call(getattr, self.doc, "Plot")
        try:
            self._call(setattr, plot, "QuietErrorMode", True)
        except Exception:
            pass
        try:
            self._call_attr(plot, "PlotToFile", path, device)
        except Exception as exc:
            self.last_error = f"PDF 导出失败（绘图仪 {device}）: {exc}"
            logger.error(self.last_error)
            raise RuntimeError(self.last_error) from exc
        deadline = time.time() + 30.0
        while time.time() < deadline:
            if os.path.exists(path) and os.path.getsize(path) > 100:
                size = os.path.getsize(path)
                logger.info("已导出 PDF: %s (%s bytes, device=%s, media=%s)", path, size, device, info.get("media"))
                info.update({"path": path, "size": size})
                return info
            time.sleep(0.5)
        raise RuntimeError(f"PlotToFile 已返回但未生成有效 PDF: {path}")

    def export_entities_json(self, output_path: str, include_bbox: bool = True, limit: int = 0) -> Dict[str, Any]:
        """导出模型空间实体（含 GetBoundingBox 真值）为 JSON，用于训练数据/排查"""
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        path = os.path.abspath(output_path)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        ms = self._ms()
        total = self._call(getattr, ms, "Count")
        max_items = total if limit <= 0 else min(total, limit)
        entities = []
        for i in range(max_items):
            entity = self._call_attr(ms, "Item", i)
            props = self._entity_properties(entity, str(self._safe_attr(entity, "Handle", "")))
            if not include_bbox:
                props.pop("bbox", None)
            entities.append(props)
        payload = {
            "generated_at": time.strftime("%Y-%m-%dT%H:%M:%S"),
            "document": self._call(getattr, self.doc, "Name"),
            "total": total,
            "exported": len(entities),
            "entities": entities,
        }
        with open(path, "w", encoding="utf-8") as f:
            json.dump(payload, f, ensure_ascii=False, indent=2)
        size = os.path.getsize(path)
        logger.info("实体 JSON 已导出: %s (%s 条, %s bytes)", path, len(entities), size)
        return {"path": path, "size": size, "count": len(entities), "total": total}

    def screenshot(self) -> bytes:
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        import win32con
        import win32gui
        from PIL import ImageGrab

        # 浩辰等 CAD 经 COM 批量绘图后画布可能不刷新，截图前强制重生成
        try:
            self._call_attr(self.doc, "Regen", 1)
        except Exception as exc:
            logger.warning("截图前重生成失败（仍尝试截图）: %s", exc)

        hwnd = self._call(getattr, self.app, "HWND")
        if win32gui.IsIconic(hwnd):
            win32gui.ShowWindow(hwnd, win32con.SW_RESTORE)
            time.sleep(0.3)
        img = None
        try:
            img = capture_window(hwnd)
        except Exception as exc:
            logger.warning("PrintWindow 截图失败，改用屏幕截取: %s", exc)
        if img is None:
            try:
                win32gui.SetForegroundWindow(hwnd)
                time.sleep(0.3)
            except Exception as exc:
                logger.warning("无法置前 CAD 窗口（仍尝试截图）: %s", exc)
            left, top, right, bottom = win32gui.GetWindowRect(hwnd)
            img = ImageGrab.grab(bbox=(left, top, right, bottom), all_screens=True)
        buf = io.BytesIO()
        img.save(buf, format="PNG")
        return buf.getvalue()

    # ==================== 命令直通 / 系统变量 ====================

    def send_command(self, command: str) -> bool:
        if not self.is_running():
            return False
        try:
            if not command.endswith(("\n", "\r", " ")):
                command += "\n"
            self._call_attr(self.doc, "SendCommand", command)
            time.sleep(self.command_delay)
            return True
        except Exception as exc:
            self.last_error = f"执行命令失败: {exc}"
            logger.error(self.last_error)
            return False

    def evaluate_lisp(self, code: str):
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        return self._call_attr(self.doc, "EvaluateLisp", code)

    def run_script_file(self, script_path: str, wait_seconds: float = 2.0) -> bool:
        if not self.is_running():
            return False
        path = os.path.abspath(script_path)
        if not os.path.exists(path):
            raise FileNotFoundError(f"脚本不存在: {path}")
        try:
            self._call_attr(self.doc, "SendScriptFile", path)
            time.sleep(wait_seconds)
            logger.info("已执行脚本: %s", path)
            return True
        except Exception as exc:
            self.last_error = f"执行脚本失败: {exc}"
            logger.error(self.last_error)
            return False

    def get_system_variable(self, name: str):
        if not self.is_running():
            raise RuntimeError("CAD 未运行")
        return self._call_attr(self.doc, "GetVariable", str(name).upper())

    def set_system_variable(self, name: str, value) -> bool:
        if not self.is_running():
            return False
        try:
            self._call_attr(self.doc, "SetVariable", str(name).upper(), value)
            logger.info("系统变量 %s = %s", str(name).upper(), value)
            return True
        except Exception as exc:
            self.last_error = f"设置系统变量失败: {exc}"
            logger.error(self.last_error)
            return False

    def refresh_view(self) -> None:
        """强制重生成（注意：Regen 会进入撤销栈，勿在绘图后自动调用）"""
        if self.is_running():
            try:
                self._call_attr(self.doc, "Regen", 1)
            except Exception as exc:
                logger.error("刷新视图失败: %s", exc)

    def close(self) -> None:
        try:
            if self.app is not None:
                del self.app
        except Exception:
            pass
        self.reset_connection()
