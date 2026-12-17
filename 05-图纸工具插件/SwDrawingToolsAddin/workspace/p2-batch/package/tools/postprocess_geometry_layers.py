# -*- coding: utf-8 -*-
"""
把 SolidWorks 导出的 DWG 中位于图层 0 的视图投影几何线归到国标 01粗实线层。

背景：SW2022 的 [Entities] 映射对其视图投影几何线不生效，导出后这些线落在图层 0。
      标注/文本/中心线已由插件导出前经 IAnnotation.Layer 分配到 GB/T 14665-2012 图层。
      图框层是模板边框，不属于几何投影线，保持不动。

规则（保守）：
  - 仅处理图层 "0" 上的 LINE / LWPOLYLINE / CIRCLE / ARC / POLYLINE / SPLINE / ELLIPSE；
  - 目标层 = 01粗实线层（GB/T 14665-2012 表 6 可见轮廓线）；
  - 其他图层（含图框层、各标注/文本/中心线层）一律不动；
  - 若线型不是 Continuous（如 Dashed/Center），按可选映射归到 03虚线层 / 05中心线层。

依赖：ezdxf + LibreDWG 的 dwg2dxf/dxf2dwg（自动查找）。
用法：python postprocess_geometry_layers.py <input.dwg> [output.dwg]
"""
import os
import sys
import shutil
import subprocess
import tempfile

TARGET_LAYER = "01粗实线层"
GEOM_TYPES = {"LINE", "LWPOLYLINE", "POLYLINE", "CIRCLE", "ARC", "SPLINE", "ELLIPSE", "POINT"}
LTYPE_LAYER = {"DASHED": "04细虚线层", "HIDDEN": "04细虚线层", "CENTER": "05中心线层", "CENTER2": "05中心线层"}


def find_tool(name):
    env = os.environ.get("LIBREDWG_DIR")
    names = [name] if name.endswith(".exe") else [name, name + ".exe"]
    candidates = []
    if env:
        for n in names:
            candidates.append(os.path.join(env, n))
    here = os.path.dirname(os.path.abspath(__file__))
    for n in names:
        candidates += [
            os.path.join(here, n),
            os.path.join(here, "libredwg", n),
            os.path.join(tempfile.gettempdir(), "libredwg", n),
            os.path.join(os.path.expanduser("~"), "AppData", "Local", "Temp", "libredwg", n),
        ]
    for c in candidates:
        if os.path.isfile(c):
            return c
    w = shutil.which(name)
    return w


def convert(in_path, out_path, tool):
    if not tool:
        raise RuntimeError("找不到 LibreDWG 工具 %s，请设置环境变量 LIBREDWG_DIR。" % os.path.basename(out_path))
    # LibreDWG 的 -o 遇到已存在的目标文件时拒绝覆盖，且旧文件仍在会让下方 isfile 检查
    # 误判成功（输出其实是上一次的残留）。转换前先删除目标，确保拿到本次的新结果。
    # 这也覆盖插件导出到同名 DWG 的场景。
    if os.path.isfile(out_path):
        try:
            os.remove(out_path)
        except Exception:
            pass
    # dwg2dxf/dxf2dwg 的命令行均为 -o <out> <in>
    proc = subprocess.run([tool, "-o", out_path, in_path],
                          stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if not os.path.isfile(out_path) or os.path.getsize(out_path) == 0:
        msg = proc.stderr.decode("utf-8", "replace") or proc.stdout.decode("utf-8", "replace")
        raise RuntimeError("转换失败（%s）：%s" % (os.path.basename(tool), msg[:400]))


def main():
    import ezdxf
    if len(sys.argv) < 2:
        print("用法: python postprocess_geometry_layers.py <input.dwg> [output.dwg]")
        return 2
    src = os.path.abspath(sys.argv[1])
    if not os.path.isfile(src):
        print("输入文件不存在:", src)
        return 2
    dst = os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else \
        os.path.join(os.path.dirname(src),
                     os.path.splitext(os.path.basename(src))[0] + "-gb.dwg")

    dwg2dxf = find_tool("dwg2dxf")
    dxf2dwg = find_tool("dxf2dwg")
    work = tempfile.mkdtemp(prefix="sw-geolayer-")
    mid_dxf = os.path.join(work, "mid.dxf")
    out_dxf = os.path.join(work, "out.dxf")
    try:
        convert(src, mid_dxf, dwg2dxf)
        doc = ezdxf.readfile(mid_dxf)
        if TARGET_LAYER not in doc.layers:
            doc.layers.new(TARGET_LAYER, dxfattribs={"color": 7, "linetype": "CONTINUOUS"})
        for name in set(LTYPE_LAYER.values()):
            if name not in doc.layers:
                doc.layers.new(name, dxfattribs={"color": 8, "linetype": "CONTINUOUS"})

        moved = 0
        by_type = {}
        for ent in doc.modelspace():
            if ent.dxf.layer != "0" or ent.dxftype() not in GEOM_TYPES:
                continue
            ltype = (ent.dxf.get("linetype", "CONTINUOUS") or "CONTINUOUS").upper()
            target = LTYPE_LAYER.get(ltype, TARGET_LAYER)
            if target not in doc.layers:
                target = TARGET_LAYER
            ent.dxf.layer = target
            moved += 1
            t = ent.dxftype()
            by_type[t] = by_type.get(t, 0) + 1

        # LibreDWG 按 UTF-8 解析 DXF；必须显式 UTF-8 落盘，否则中文二次编码成乱码。
        if doc.dxfversion != "AC1024":
            doc.dxfversion = "AC1024"
        doc.saveas(out_dxf, encoding="utf-8")
        convert(out_dxf, dst, dxf2dwg)
        print("几何线归层完成: %d 个实体 -> %s" % (moved, TARGET_LAYER))
        print("按类型: " + ", ".join("%s=%d" % (k, v) for k, v in sorted(by_type.items())))
        print("输出: " + dst)
        return 0
    except Exception as exc:
        print("后处理失败: %s" % exc)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
