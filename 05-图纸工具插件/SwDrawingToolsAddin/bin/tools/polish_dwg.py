# -*- coding: utf-8 -*-
"""
SW 导出 DWG 的统一样式后处理：字体、图层、线宽、标注样式。

背景
- SolidWorks 导出的 DWG 里，文字样式 SLDTEXTSTYLE* 使用 SHX 字体（TXT/GBCBIG），
  AutoCAD 缺少这些 SHX 时中文会显示异常。脚本支持两种模式：text.font_kind=ttf 时统一改写为
  TrueType 中文字体；=shx 时按配置写入本机 CAD 字形（默认 gbenor.shx）与大字体（默认 gbcbig.shx）。
- SW 的 SW990001 映射文件只能写图层颜色和线型，无法写线宽；本脚本写 LAYER 表 group 370
  （单位 1/100 mm），并把实体线宽改为 BYLAYER，使图层线宽真正生效。
- SW 导出的标注样式 SLDDIMSTYLE* 小数位/消零/文字颜色不符合国标，导致 170 显示成 170.00、
  文字白色；本脚本按配置修正小数位、尾随零抑制与标注颜色。
- SW 导出的 DWG 在图层 0 上带 LINETYPE 覆盖，投影隐藏线/中心线需要按线型归到 04细虚线层/05中心线层，
  并使遗留旧图层（粗实线层/虚线层/03虚线层等）并入 GB/T 14665-2012 标准层。

依赖：ezdxf + LibreDWG 的 dwg2dxf/dxf2dwg（自动查找，见 postprocess_geometry_layers.py）。
用法：python polish_dwg.py <input.dwg> <spec.json> <output.dwg>

spec.json 结构：
{
  "layers": {"01粗实线层": {"color": 7, "linetype": "Continuous", "lineweight": 0.5}, ...},
  "text":  {"font_kind": "ttf", "prefer_source_font": true,
            "compensate_text_height": true,
            "fallback_fonts": ["hyswlongfangsong.ttf", "simfang.ttf"],
            "font_file": "hyswlongfangsong.ttf",
            "shx_font": "gbenor.shx", "shx_bigfont": "gbcbig.shx",
            "style_prefix": "SLDTEXTSTYLE"},
  "dim":   {"decimals": 2, "zero_suppress": 10, "text_color": 3,
            "color_mode": "fixed", "text_height": 3.5, "fit_text_height": false,
            "style_prefix": "SLDDIMSTYLE"},
  "entity_lineweight_bylayer": true,
  "keep_layer_lineweight": ["图框层", "Defpoints"]
}
"""
import json
import math
import os
import re
import shutil
import struct
import sys
import tempfile
import time

# Windows 下 stdout 默认按活动代码页（中文系统 GBK）写字节，调用方按 UTF-8 读取会乱码。
# 显式把输出流固定为 UTF-8，手工命令行运行和插件调用保持一致。
try:
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
except Exception:
    pass

from postprocess_geometry_layers import find_tool, convert

BYLAYER = -1
TARGET_LAYER = "01粗实线层"
HATCH_LAYER = "10剖面线层"
LEADER_LAYER = "09参考引线层"
TEXT_LAYER = "11文本层"
DIM_LAYER = "08标注层"
HIDDEN_LAYER = "04细虚线层"
CENTER_LAYER = "05中心线层"
FRAME_LAYER = "图框层"
DEFPOINTS_LAYER = "Defpoints"

GEOM_TYPES = set(["LINE", "LWPOLYLINE", "POLYLINE", "CIRCLE", "ARC", "SPLINE", "ELLIPSE", "POINT"])
# SW 导出实体带显式 LINETYPE：HIDDEN→04细虚线层(不可见轮廓线)，CENTER/CENTERX2→05中心线层。
LTYPE_LAYER = {
    "DASHED": HIDDEN_LAYER,
    "HIDDEN": HIDDEN_LAYER,
    "CENTER": CENTER_LAYER,
    "CENTER2": CENTER_LAYER,
    "CENTERX2": CENTER_LAYER,
}

# GB/T 14665-2012 表 6：图层名 -> (ACI 颜色, 线型)。图层缺失时按此补建，避免出现无颜色/无有效线型的新层。
STANDARD_LAYERS = {
    "0": (7, "Continuous"),
    TARGET_LAYER: (7, "Continuous"),
    "02细实线层": (3, "Continuous"),
    "03粗虚线层": (7, "HIDDEN"),
    HIDDEN_LAYER: (2, "HIDDEN"),
    CENTER_LAYER: (1, "CENTER"),
    "06粗点画线层": (246, "CENTER"),
    "07细双点画线层": (211, "PHANTOM"),
    DIM_LAYER: (2, "Continuous"),  # 标注层黄色，与文本层一致，颜色随层
    LEADER_LAYER: (3, "Continuous"),
    HATCH_LAYER: (3, "Continuous"),
    TEXT_LAYER: (2, "Continuous"),
    "12文本粗线层": (1, "Continuous"),
    "内框层": (7, "Continuous"),
    "外框层": (3, "Continuous"),
}

# 旧版本插件/模板遗留的非标图层，合并到 GB/T 14665-2012 标准层后从图层表移除。
LEGACY_LAYER_MAP = {
    "粗实线层": TARGET_LAYER,
    "细实线层": "02细实线层",
    "中心线层": CENTER_LAYER,
    "虚线层": HIDDEN_LAYER,
    "03虚线层": HIDDEN_LAYER,
    "剖面线层": HATCH_LAYER,
    "文本层": TEXT_LAYER,
    "标注层": "08标注层",
    "双点划线层": "07细双点画线层",
}

# 图纸幅面（横向宽 x 高，mm）；模型空间图框按整数倍放大（本模板 A0 5 倍 = 5945x4205）。
PAPER_SIZES = {
    "A0": (1189.0, 841.0),
    "A1": (841.0, 594.0),
    "A2": (594.0, 420.0),
    "A3": (420.0, 297.0),
    "A4": (297.0, 210.0),
}
# 标注字高按 GB/T 14665-2012 表 3（纸面 mm）：A0/A1 字母数字 5，A2~A4 字母数字 3.5。
PAPER_TEXT_MM = {"A0": 5.0, "A1": 5.0, "A2": 3.5, "A3": 3.5, "A4": 3.5}

# SW 导出的剖面线/投影箭头是块引用，块名固定前缀；按 GB/T 14665-2012 表 6 归层。
HATCH_BLOCK_PREFIXES = ("SW_HATCH",)
LEADER_BLOCK_PREFIXES = ("SW_PROJECTIONARROW", "SW_BROKENVIEW", "SW_BROKEN_VIEW")
# 形位公差/粗糙度/基准等符号块：块内文字随标注字高调整。
ANNOTATION_BLOCK_PREFIXES = ("SW_SFSYMBOL", "SW_GTOL", "SW_DATUMTAG", "SW_PROJECTIONARROW", "SW_BROKENVIEW", "SW_BROKEN_VIEW")


def as_int(value, default):
    try:
        return int(value)
    except (TypeError, ValueError):
        return default


def read_spec(path):
    with open(path, "r", encoding="utf-8-sig") as fh:
        return json.load(fh)


def layout_spaces(doc):
    spaces = [doc.modelspace()]
    for layout in doc.layouts:
        if layout.name != "Model":
            spaces.append(layout)
    return spaces


def ensure_layer(doc, name):
    if name in doc.layers:
        return doc.layers.get(name)
    color, linetype = STANDARD_LAYERS.get(name, (7, "Continuous"))
    if linetype.upper() not in doc.linetypes:
        linetype = "Continuous"
    return doc.layers.new(name, dxfattribs={"color": color, "linetype": linetype})


# 标注数值在 DWG 里是固化文本（MTEXT），DIMSTYLE 的 dimzin/dimdec 对已生成的文字无效。
# 这里直接改写“纯数值”文字：逗号小数分隔符统一为点，去掉小数点后无意义的尾随 0。
# 只处理严格匹配的数字，绝不碰技术要求、公差 ±、尺寸链等混合文本。
_NUM_RE = re.compile(r"^(\d+)[.,](\d+)$")
_INT_RE = re.compile(r"^\d+$")


def normalize_number_text(text):
    """把 '187,50'→'187.5'、'170.00'→'170'；非纯数值原样返回。"""
    if text is None:
        return None
    s = text.strip()
    m = _NUM_RE.match(s)
    if not m:
        return s if _INT_RE.match(s) else text
    whole, frac = m.group(1), m.group(2).rstrip("0")
    return whole if not frac else whole + "." + frac


def fix_dimension_text(doc, decimals):
    """改写标注块内固化的纯数值 MTEXT，使尾随 0 不显示、小数分隔符统一为点。"""
    changed = 0
    for block in doc.blocks:
        for ent in block:
            if ent.dxftype() != "MTEXT":
                continue
            raw = ent.dxf.get("text", "")
            # 跳过含格式码/多行/中文/公差的前景文字，只处理单行纯数值。
            if "\\" in raw or "\n" in raw:
                continue
            if not (_NUM_RE.match(raw.strip()) or _INT_RE.match(raw.strip())):
                continue
            new = normalize_number_text(raw)
            if new != raw:
                ent.dxf.text = new
                try:
                    ent.text = new
                except Exception:
                    pass
                changed += 1
    # 同时处理模型空间里孤立的数值文字（非标注块的直接标注）。
    for layout in layout_spaces(doc):
        for ent in layout:
            if ent.dxftype() != "MTEXT":
                continue
            raw = ent.dxf.get("text", "")
            if "\\" in raw or "\n" in raw:
                continue
            if not (_NUM_RE.match(raw.strip()) or _INT_RE.match(raw.strip())):
                continue
            new = normalize_number_text(raw)
            if new != raw:
                ent.dxf.text = new
                try:
                    ent.text = new
                except Exception:
                    pass
                changed += 1
    return changed


def fix_entity_colors(doc):
    """SW 导出实体经常带显式白色 color=7，覆盖图层颜色（隐藏线本应黄、文本本应绿）。
    统一把显式颜色改回 ByLayer(256)；ByBlock(0) 保持不动。"""
    changed = 0
    for space in layout_spaces(doc):
        for ent in space:
            try:
                if int(ent.dxf.get("color", 256)) not in (0, 256):
                    ent.dxf.color = 256
                    changed += 1
            except Exception:
                pass
    return changed


def frame_bounds(doc):
    """读取图框层外包矩形；用于清理完全位于图框外的残留视图。"""
    xs, ys = [], []
    for ent in doc.modelspace():
        if ent.dxf.layer != FRAME_LAYER:
            continue
        etype = ent.dxftype()
        if etype == "LINE":
            xs += [ent.dxf.start.x, ent.dxf.end.x]
            ys += [ent.dxf.start.y, ent.dxf.end.y]
        elif etype == "LWPOLYLINE":
            for x, y in ent.get_points("xy"):
                xs.append(x)
                ys.append(y)
    if not xs or not ys:
        return None
    return (min(xs), min(ys), max(xs), max(ys))


def remove_off_sheet_entities(doc, stats, tol=0.5):
    """删除完全落在图框外的实体（SW 图纸外侧残留的重复视图/标注），
    与图框仍有交叠的实体（如超出边框的标题栏文字）保留。"""
    from ezdxf import bbox as bbox_tool
    bounds = frame_bounds(doc)
    if bounds is None:
        return 0
    xmin, ymin, xmax, ymax = bounds
    doomed = []
    for ent in doc.modelspace():
        try:
            ext = bbox_tool.extents([ent])
            if not ext.has_data:
                continue
            mn, mx = ext.extmin, ext.extmax
        except Exception:
            continue
        if mx.x < xmin - tol or mn.x > xmax + tol or mx.y < ymin - tol or mn.y > ymax + tol:
            doomed.append(ent)
    for ent in doomed:
        try:
            doc.modelspace().delete_entity(ent)
        except Exception:
            pass
    stats["off_sheet_removed"] = len(doomed)
    return len(doomed)


def fix_hatch_colors(doc):
    """剖面线块内 LINE 是 ByBlock(0)，靠 INSERT 的颜色上色；原 INSERT 是白色(7)，
    所以剖面线恒为白色。只把 INSERT 改为 ByLayer(256)，让它继承所在的 10剖面线层 颜色；
    块内几何必须保留 ByBlock，否则会错误地取图层 0 的白色。"""
    changed = 0
    for ent in doc.modelspace():
        etype = ent.dxftype()
        if etype != "INSERT":
            continue
        name = (ent.dxf.get("name", "") or "").upper()
        if name.startswith(HATCH_BLOCK_PREFIXES):
            try:
                ent.dxf.color = 256
                changed += 1
            except Exception:
                pass
    return changed


def merge_legacy_layers(doc, stats):
    """把遗留旧图层上的实体并入 GB 标准层，并删除图层表中的遗留层记录。"""
    moved = 0
    for space in layout_spaces(doc):
        for ent in space:
            old = ent.dxf.layer
            target = LEGACY_LAYER_MAP.get(old)
            if not target:
                continue
            ensure_layer(doc, target)
            ent.dxf.layer = target
            moved += 1
    stats["legacy_moved"] = moved
    purged = 0
    for old in LEGACY_LAYER_MAP:
        if old not in doc.layers:
            continue
        try:
            doc.layers.remove(old)
            purged += 1
        except Exception:
            pass
    stats["legacy_purged"] = purged


def regroup_layers(doc, spec, stats):
    """图层 0 几何归标准层；引线归 09；注释文本归 11；删除遗留层。"""
    # 先补建/校正标准层颜色与线型，保证后续归层目标存在且线型有效。
    for name in set(LTYPE_LAYER.values()) | set([TARGET_LAYER, HATCH_LAYER, LEADER_LAYER, TEXT_LAYER]):
        ensure_layer(doc, name)

    if spec.get("regroup_layer0_geometry", True):
        for ent in doc.modelspace():
            etype = ent.dxftype()
            layer = ent.dxf.layer
            # 引出线（含 SW 的多转折引线）统一归 09参考引线层。
            if etype in ("LEADER", "MLEADER"):
                if layer != LEADER_LAYER:
                    ensure_layer(doc, LEADER_LAYER)
                    ent.dxf.layer = LEADER_LAYER
                    stats["leader_layer"] += 1
                continue
            # 剖面线层只保留剖面符号，误入其中的文字归 11文本层。
            if etype in ("TEXT", "MTEXT") and layer == HATCH_LAYER:
                ensure_layer(doc, TEXT_LAYER)
                ent.dxf.layer = TEXT_LAYER
                stats["text_layer"] += 1
                continue
            # SW 导出的尺寸标注/公差实体常在 0 层，必须归到 08标注层，
            # 否则标注颜色随 0 层（白）而非黄色标注层，造成"标注层与文本层不一致"。
            if etype in ("DIMENSION", "TOLERANCE") and layer != DIM_LAYER:
                ensure_layer(doc, DIM_LAYER)
                ent.dxf.layer = DIM_LAYER
                stats["dim_layer"] = stats.get("dim_layer", 0) + 1
                continue
            if layer != "0":
                continue
            # 剖面线块 / 投影箭头块：按块名归到 10剖面线层、09参考引线层。
            if etype == "INSERT":
                bname = (ent.dxf.get("name", "") or "").upper()
                if bname.startswith(HATCH_BLOCK_PREFIXES):
                    ent.dxf.layer = HATCH_LAYER
                    stats["regroup_hatch"] += 1
                elif bname.startswith(LEADER_BLOCK_PREFIXES):
                    ent.dxf.layer = LEADER_LAYER
                    stats["regroup"] += 1
                else:
                    ensure_layer(doc, TARGET_LAYER)
                    ent.dxf.layer = TARGET_LAYER
                    stats["regroup"] += 1
                continue
            # SW 剖面线的剖切字母（A/B/C/H…）原在图层 0，属注释文本，归 11文本层。
            if etype in ("MTEXT", "TEXT"):
                ensure_layer(doc, TEXT_LAYER)
                ent.dxf.layer = TEXT_LAYER
                stats["text_layer"] += 1
                continue
            if etype not in GEOM_TYPES and etype != "SOLID":
                continue
            # 按实体自带线型归层：隐藏线→04细虚线层，中心线→05中心线层，其余→01粗实线层。
            ltype = (ent.dxf.get("linetype", "CONTINUOUS") or "CONTINUOUS").upper()
            target = LTYPE_LAYER.get(ltype, TARGET_LAYER)
            if target not in doc.layers:
                target = TARGET_LAYER
            ent.dxf.layer = target
            stats["regroup"] += 1

    merge_legacy_layers(doc, stats)


def detect_sheet(doc, expected_factor=None):
    """根据图框层外包矩形识别图幅(A0~A4)与模型空间放大倍数，失败返回 None。

    expected_factor 为 SolidWorks 图纸比例换算出的放大系数（如 1:5 -> 5），
    传入时以它为准识别图幅，避免浮点/非整数比例识别失败。
    """
    xs = []
    ys = []
    try:
        for ent in doc.modelspace():
            if ent.dxf.layer != FRAME_LAYER:
                continue
            etype = ent.dxftype()
            if etype == "LINE":
                xs += [ent.dxf.start.x, ent.dxf.end.x]
                ys += [ent.dxf.start.y, ent.dxf.end.y]
            elif etype == "LWPOLYLINE":
                for x, y in ent.get_points("xy"):
                    xs.append(x)
                    ys.append(y)
    except Exception:
        return None
    if not xs or not ys:
        return None
    width = max(xs) - min(xs)
    height = max(ys) - min(ys)
    if width <= 0 or height <= 0:
        return None
    try:
        expected = float(expected_factor) if expected_factor else 0.0
    except (TypeError, ValueError):
        expected = 0.0

    best = None
    if expected > 0:
        for name, (pw, ph) in PAPER_SIZES.items():
            for orientation, (a, b) in (("landscape", (pw, ph)), ("portrait", (ph, pw))):
                err = abs(width - a * expected) / a + abs(height - b * expected) / b
                if best is None or err < best[0]:
                    best = (err, name, orientation, expected)
        if best is not None and best[0] > 0.05:
            best = None
    if best is None:
        for name, (pw, ph) in PAPER_SIZES.items():
            for orientation, (a, b) in (("landscape", (pw, ph)), ("portrait", (ph, pw))):
                rw = width / a
                rh = height / b
                scale = (rw + rh) / 2.0
                if scale <= 0:
                    continue
                err = abs(width - a * scale) / a + abs(height - b * scale) / b
                if best is None or err < best[0]:
                    best = (err, name, orientation, scale)
        if best is None or best[0] > 0.02:
            return None
    _, name, orientation, scale = best
    # 整数倍放大保持整数显示，1:1 输出不含多余小数
    if abs(scale - round(scale)) < 1e-6:
        scale = int(round(scale))
    return {
        "paper": name,
        "orientation": orientation,
        "scale": scale,
        "letter_mm": PAPER_TEXT_MM[name],
        "letter_model": PAPER_TEXT_MM[name] * float(scale),
    }


def fit_annotation_text_heights(doc, sheet, stats):
    """按识别出的图幅放大倍数调整标注字高：尺寸块/符号块文字与标注样式统一到 GB 字高。"""
    if not sheet:
        return
    target = sheet["letter_model"]
    for block in doc.blocks:
        name = block.name or ""
        if name.startswith("_D"):
            # 尺寸块内主文字与堆叠公差保持原比例，整体缩放到目标字高。
            texts = [e for e in block if e.dxftype() in ("MTEXT", "TEXT")]
            heights = [float(e.dxf.char_height if e.dxftype() == "MTEXT" else e.dxf.height) for e in texts]
            if not heights:
                continue
            base = max(heights)
            if base <= 0:
                continue
            factor = target / base
            if abs(factor - 1.0) < 0.01:
                continue
            for ent, h in zip(texts, heights):
                new_h = round(h * factor, 3)
                if ent.dxftype() == "MTEXT":
                    ent.dxf.char_height = new_h
                else:
                    ent.dxf.height = new_h
                stats["dim_text_height"] += 1
        elif name.upper().startswith(ANNOTATION_BLOCK_PREFIXES):
            for ent in block:
                if ent.dxftype() != "MTEXT":
                    continue
                h = float(ent.dxf.char_height)
                if abs(h - target) < 0.01:
                    continue
                ent.dxf.char_height = target
                stats["symbol_text_height"] += 1


# SolidWorks 导出的 STYLE 字体通常是字体文件名（如 HYSWLONGFANGSONG.TTF），也可能残留
# 中文名（仿宋_GB2312 / 长仿宋体）。source-first 策略优先保留 SW 原字体；缺失或 AutoCAD
# 不支持（.ttc 集合字体）时按 fallback_fonts 回退到国标长仿宋/汉仪长仿宋。
FONT_NAME_ALIASES = {
    "汉仪长仿宋体": "hyswlongfangsong.ttf",
    "长仿宋体": "hyswlongfangsong.ttf",
    "hyswlongfangsong": "hyswlongfangsong.ttf",
    "hyswlongfangsong.ttf": "hyswlongfangsong.ttf",
    "仿宋": "simfang.ttf",
    "仿宋_gb2312": "simfang.ttf",
    "fangsong": "simfang.ttf",
    "simfang.ttf": "simfang.ttf",
    "华文仿宋": "stfangso.ttf",
    "stfangsong": "stfangso.ttf",
    "stfangso.ttf": "stfangso.ttf",
}


def _as_bool(value, fallback):
    if isinstance(value, bool):
        return value
    if isinstance(value, str):
        low = value.strip().lower()
        if low in ("true", "1", "yes", "on"):
            return True
        if low in ("false", "0", "no", "off"):
            return False
    return fallback


def installed_ttf_fonts(text_cfg):
    dirs = [
        os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts"),
        os.path.join(os.environ.get("LOCALAPPDATA", ""), "Microsoft", "Windows", "Fonts"),
    ]
    dirs.extend(text_cfg.get("font_search_dirs") or [])
    fonts = {}
    for folder in dirs:
        if not folder or not os.path.isdir(folder):
            continue
        try:
            for filename in os.listdir(folder):
                low = filename.lower()
                # AutoCAD 文字样式只能稳定加载单字库 .ttf/.otf，.ttc 集合字体走回退。
                if low.endswith((".ttf", ".otf")) and low not in fonts:
                    fonts[low] = filename
        except OSError:
            pass
    return fonts


def resolve_ttf_font(name, installed):
    key = os.path.basename((name or "").strip().strip('"').replace("\\", "/")).lower()
    if not key:
        return None
    if key in installed:
        return installed[key]
    stem = os.path.splitext(key)[0]
    if "." not in key:
        for ext in (".ttf", ".otf"):
            if key + ext in installed:
                return installed[key + ext]
    for probe in (key, stem):
        alias = FONT_NAME_ALIASES.get(probe)
        if alias and alias in installed:
            return installed[alias]
    return None


def style_xdata_font(style):
    try:
        for code, value in style.get_xdata("ACAD"):
            if code == 1000 and str(value).strip():
                return str(value).strip()
    except Exception:
        pass
    return ""


# SolidWorks 用字体 ascender 换算字高对应 em（如汉仪长仿宋 ascender≈0.80em，17.5 字高 -> em 21.9），
# AutoCAD 对 TrueType 用大写字母 cap height 换算（汉仪长仿宋 cap≈0.70em，17.5 字高 -> em 25）。
# 结果同一字高在 AutoCAD 中渲染偏大 ~14%，SW 已排好的多行/分段标注就会重叠。这里按源字体与
# 实际采用字体的度量比换算 char_height，使 AutoCAD 渲染的 em 与 SolidWorks 排版一致。
KNOWN_FONT_CAP_RATIOS = {
    "hyswlongfangsong.ttf": 718.0 / 1024.0,
    "stfangso.ttf": 628.0 / 1000.0,
}
# 源字体缺失/为 .ttc 时的代理度量：(unitsPerEm, ascender, capHeight)。
FONT_METRIC_PROXIES = {
    "simsun": (256, 220, 175),
    "simsun.ttc": (256, 220, 175),
    "宋体": (256, 220, 175),
    "仿宋_gb2312": (256, 220, 171),
    "长仿宋体": (1024, 819, 718),
    "汉仪长仿宋体": (1024, 819, 718),
    "hyswlongfangsong": (1024, 819, 718),
    "hyswlongfangsong.ttf": (1024, 819, 718),
    "仿宋": (256, 220, 171),
    "fangsong": (256, 220, 171),
    "simfang": (256, 220, 171),
    "simfang.ttf": (256, 220, 171),
    "华文仿宋": (1000, 800, 628),
    "stfangsong": (1000, 800, 628),
    "stfangso.ttf": (1000, 800, 628),
}
_FONT_METRICS_CACHE = {}


def font_file_path(filename, text_cfg):
    if not filename:
        return None
    name = os.path.basename(filename.replace("\\", "/"))
    dirs = [
        os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts"),
        os.path.join(os.environ.get("LOCALAPPDATA", ""), "Microsoft", "Windows", "Fonts"),
    ]
    dirs.extend(text_cfg.get("font_search_dirs") or [])
    for folder in dirs:
        if not folder or not os.path.isdir(folder):
            continue
        candidate = os.path.join(folder, name)
        if os.path.isfile(candidate):
            return candidate
    return None


def read_font_metrics(path):
    if not path or not os.path.isfile(path):
        return None
    key = os.path.abspath(path).lower()
    if key in _FONT_METRICS_CACHE:
        return _FONT_METRICS_CACHE[key]
    basename = os.path.basename(path).lower()
    metrics = None
    try:
        with open(path, "rb") as fh:
            data = fh.read()
        if data[:4] not in (b"\x00\x01\x00\x00", b"OTTO", b"true"):
            _FONT_METRICS_CACHE[key] = None
            return None
        num_tables = struct.unpack(">H", data[4:6])[0]
        tables = {}
        for i in range(num_tables):
            off = 12 + 16 * i
            tag = data[off:off + 4].decode("latin1")
            toff, tlen = struct.unpack(">II", data[off + 8:off + 16])
            tables[tag] = (toff, tlen)
        upm = 0
        asc = 0
        cap = 0
        if "head" in tables:
            upm = struct.unpack(">H", data[tables["head"][0] + 18:tables["head"][0] + 20])[0]
        if "hhea" in tables:
            asc = struct.unpack(">h", data[tables["hhea"][0] + 4:tables["hhea"][0] + 6])[0]
        if "OS/2" in tables:
            o, olen = tables["OS/2"]
            ver = struct.unpack(">H", data[o:o + 2])[0]
            typo_asc = struct.unpack(">h", data[o + 68:o + 70])[0]
            if typo_asc > 0:
                asc = typo_asc
            if ver >= 2 and olen >= 90:
                cap = struct.unpack(">h", data[o + 88:o + 90])[0]
        if upm > 0:
            asc_ratio = asc / float(upm) if asc > 0 else 0.8
            if cap > 0:
                cap_ratio = cap / float(upm)
            elif basename in KNOWN_FONT_CAP_RATIOS:
                cap_ratio = KNOWN_FONT_CAP_RATIOS[basename]
            else:
                cap_ratio = 0.70
            metrics = {"upm": upm, "asc_ratio": asc_ratio, "cap_ratio": cap_ratio}
    except Exception:
        metrics = None
    _FONT_METRICS_CACHE[key] = metrics
    return metrics


def font_metrics_from_name(name, installed, text_cfg):
    raw = (name or "").strip().strip('"')
    if not raw:
        return None
    resolved = resolve_ttf_font(raw, installed)
    if resolved:
        metrics = read_font_metrics(font_file_path(resolved, text_cfg))
        if metrics:
            return metrics
    key = os.path.basename(raw.replace("\\", "/")).lower()
    stem = os.path.splitext(key)[0]
    for probe in (key, stem):
        proxy = FONT_METRIC_PROXIES.get(probe)
        if proxy:
            upm, asc, cap = proxy
            return {"upm": upm, "asc_ratio": asc / float(upm), "cap_ratio": cap / float(upm)}
    return None


_FONT_ADV_CACHE = {}


def _ttf_tables(data):
    if len(data) < 12 or data[:4] == b"ttcf":
        return None
    num = struct.unpack(">H", data[4:6])[0]
    tables = {}
    for i in range(num):
        rec = data[12 + i * 16:12 + (i + 1) * 16]
        if len(rec) < 16:
            break
        tag, _chk, off, _length = struct.unpack(">4sIII", rec)
        tables[tag.decode("ascii", "ignore")] = (off, _length)
    return tables


def _ttf_advance_map(data, tables):
    """读取 TrueType/OpenType 的 cmap+hmtx，返回字符 -> 宽度(em) 映射（居中文字回退校正用）。"""
    if not tables or "head" not in tables or "hhea" not in tables or "hmtx" not in tables or "cmap" not in tables:
        return None
    try:
        head_off = tables["head"][0]
        upm = struct.unpack(">H", data[head_off + 18:head_off + 20])[0]
        if upm <= 0:
            upm = 1024
        hhea_off = tables["hhea"][0]
        num_metrics = struct.unpack(">H", data[hhea_off + 34:hhea_off + 36])[0]
        hmtx_off, _hmtx_len = tables["hmtx"]
        advances = []
        for i in range(num_metrics):
            o = hmtx_off + 4 * i
            if o + 2 > len(data):
                break
            advances.append(struct.unpack(">H", data[o:o + 2])[0])
        if not advances:
            return None
        last_adv = advances[-1]

        def adv_of(gid):
            return advances[gid] if gid < len(advances) else last_adv

        cmap_off, _cmap_len = tables["cmap"]
        n_rec = struct.unpack(">H", data[cmap_off + 2:cmap_off + 4])[0]
        best = None
        for i in range(n_rec):
            rec = data[cmap_off + 4 + i * 8:cmap_off + 12 + i * 8]
            if len(rec) < 8:
                break
            pid, eid, suboff = struct.unpack(">HHI", rec)
            sub = cmap_off + suboff
            if sub + 2 > len(data):
                continue
            fmt = struct.unpack(">H", data[sub:sub + 2])[0]
            pri = 0
            if fmt == 12 and pid == 3 and eid == 10:
                pri = 5
            elif fmt == 4 and pid == 3 and eid == 1:
                pri = 4
            elif fmt == 12 and pid == 0:
                pri = 3
            elif fmt == 4 and pid == 0:
                pri = 2
            elif fmt == 4 and pid == 3:
                pri = 1
            if pri and (best is None or pri > best[0]):
                best = (pri, sub, fmt)
        if best is None:
            return None
        _pri, sub, fmt = best
        adv_map = {}
        if fmt == 4:
            seg_count_x2 = struct.unpack(">H", data[sub + 6:sub + 8])[0]
            seg = seg_count_x2 // 2
            end_off = sub + 14
            start_off = end_off + seg_count_x2 + 2
            delta_off = start_off + seg_count_x2
            range_off = delta_off + seg_count_x2
            for i in range(seg):
                end = struct.unpack(">H", data[end_off + 2 * i:end_off + 2 * i + 2])[0]
                start = struct.unpack(">H", data[start_off + 2 * i:start_off + 2 * i + 2])[0]
                delta = struct.unpack(">h", data[delta_off + 2 * i:delta_off + 2 * i + 2])[0]
                ro_pos = range_off + 2 * i
                ro = struct.unpack(">H", data[ro_pos:ro_pos + 2])[0]
                if start == 0xFFFF or start > end:
                    continue
                for cp in range(start, min(end, 0xFFFE) + 1):
                    if ro == 0:
                        gid = (cp + delta) & 0xFFFF
                    else:
                        gpos = ro_pos + ro + 2 * (cp - start)
                        if gpos + 2 > len(data):
                            continue
                        gid = struct.unpack(">H", data[gpos:gpos + 2])[0]
                        if gid:
                            gid = (gid + delta) & 0xFFFF
                    if gid:
                        adv_map[cp] = adv_of(gid) / float(upm)
        elif fmt == 12:
            ngroups = struct.unpack(">I", data[sub + 12:sub + 16])[0]
            for i in range(ngroups):
                o = sub + 16 + i * 12
                if o + 12 > len(data):
                    break
                start, end, start_gid = struct.unpack(">III", data[o:o + 12])
                if end < start or end - start > 0x10FFFF:
                    continue
                for cp in range(start, end + 1):
                    gid = start_gid + (cp - start)
                    if gid:
                        adv_map[cp] = adv_of(gid) / float(upm)
        return adv_map or None
    except Exception:
        return None


def font_advance_em(text, font_path):
    if not text or not font_path or not os.path.isfile(font_path):
        return None
    key = os.path.abspath(font_path).lower()
    if key not in _FONT_ADV_CACHE:
        try:
            with open(font_path, "rb") as fh:
                data = fh.read()
            adv_map = _ttf_advance_map(data, _ttf_tables(data))
        except Exception:
            adv_map = None
        _FONT_ADV_CACHE[key] = adv_map
    adv_map = _FONT_ADV_CACHE.get(key)
    if not adv_map:
        return None
    default = adv_map.get(32, 0.35)
    total = 0.0
    for ch in text:
        adv = adv_map.get(ord(ch))
        if adv is None:
            adv = 0.7 if ord(ch) >= 0x2E80 else default
        total += adv
    return total


def load_note_positions(path):
    """读取插件导出的 SolidWorks 注记锚点（米，图纸坐标）。"""
    if not path or not os.path.isfile(path):
        return []
    try:
        with open(path, "r", encoding="utf-8-sig") as fh:
            data = json.load(fh)
        if isinstance(data, dict):
            data = data.get("note_positions_m") or data.get("notes") or data.get("positions") or []
        out = []
        if isinstance(data, list):
            for item in data:
                if not isinstance(item, dict):
                    continue
                text = item.get("text")
                x = item.get("x")
                y = item.get("y")
                if text is None or x is None or y is None:
                    continue
                try:
                    height = float(item.get("height") or 0.0)
                except (TypeError, ValueError):
                    height = 0.0
                parts = []
                raw_parts = item.get("parts")
                if isinstance(raw_parts, list):
                    for part in raw_parts:
                        if not isinstance(part, dict):
                            continue
                        try:
                            parts.append({"text": str(part.get("text") or ""),
                                          "height": float(part.get("height") or 0.0)})
                        except (TypeError, ValueError):
                            continue
                try:
                    out.append({"text": str(text), "x": float(x), "y": float(y),
                                "type": as_int(item.get("type"), 6),
                                "height": height,
                                "font": str(item.get("font") or ""),
                                "parts": parts})
                except (TypeError, ValueError):
                    continue
        return out
    except Exception:
        return []


def _is_horizontal_mtext(ent):
    try:
        td = ent.dxf.get("text_direction")
        if td is not None and len(td) >= 2 and abs(float(td[0])) < 0.9:
            return False
    except Exception:
        pass
    return True


def _note_anchors_model(note_positions, sheet):
    if not note_positions or not isinstance(sheet, dict):
        return []
    try:
        scale = float(sheet.get("scale") or 0.0)
    except (TypeError, ValueError):
        scale = 0.0
    if scale <= 0:
        return []
    k = 1000.0 * scale
    out = []
    for a in note_positions:
        out.append((a["text"], a["x"] * k, a["y"] * k))
    return out


def _fallback_center_delta(ent, style_meta):
    """无 SolidWorks 锚点侧车时的回退校正：居中 MTEXT 导出锚点偏右约 0.3 × 文本宽度。"""
    if not style_meta:
        return 0.0
    style = (ent.dxf.get("style") or "Standard").strip().lower()
    meta = style_meta.get(style)
    if not meta:
        return 0.0
    font_path = meta.get("font_path")
    asc_ratio = meta.get("asc_ratio")
    factor = meta.get("factor") or 1.0
    if not font_path or not asc_ratio or asc_ratio <= 0:
        return 0.0
    try:
        height = float(ent.dxf.char_height or 0.0)
    except (TypeError, ValueError):
        return 0.0
    if height <= 0:
        return 0.0
    h_src = height / float(factor) if factor else height
    adv = font_advance_em(ent.dxf.get("text", "") or "", font_path)
    if not adv:
        return 0.0
    delta = adv * h_src * (2.0 - 1.0 / float(asc_ratio)) / 2.0
    if delta <= 0 or delta > h_src * 10.0:
        return 0.0
    return delta


def recenter_centered_mtext(doc, style_meta, sheet, note_positions, stats):
    """修正 SW 导出居中 MTEXT 的锚点偏移：优先用 SW 原生注记位置精确对齐，否则按字宽回退。"""
    anchors = _note_anchors_model(note_positions, sheet)
    text_anchors = [a for a in anchors if "<VLLABEL>" not in a[0]]
    label_anchors = [a for a in anchors if "<VLLABEL>" in a[0]]
    for space in layout_spaces(doc):
        for ent in space:
            if ent.dxftype() != "MTEXT":
                continue
            if ent.dxf.get("attachment_point", 1) not in (2, 5, 8):
                continue
            if not _is_horizontal_mtext(ent):
                continue
            txt = ent.dxf.get("text", "") or ""
            cands = [a for a in text_anchors if a[0] == txt]
            if not cands:
                stripped = txt.strip()
                if stripped:
                    cands = [a for a in text_anchors if a[0].strip() == stripped]
            ins = ent.dxf.insert
            if cands:
                best = min(cands, key=lambda a: abs(a[2] - ins.y) + 0.02 * abs(a[1] - ins.x))
                if abs(best[1] - ins.x) > 1e-4:
                    ent.dxf.insert = (round(best[1], 4), ins.y, ins.z)
                stats["recenter_note"] = stats.get("recenter_note", 0) + 1
            else:
                delta = _fallback_center_delta(ent, style_meta)
                if delta > 1e-4:
                    ent.dxf.insert = (round(ins.x - delta, 4), ins.y, ins.z)
                    stats["recenter_formula"] = stats.get("recenter_formula", 0) + 1

    if not label_anchors:
        return
    msp = doc.modelspace()
    inserts_by_block = {}
    for ins in msp:
        if ins.dxftype() != "INSERT":
            continue
        name = ins.dxf.get("name") or ""
        inserts_by_block.setdefault(name, []).append(ins)
    for block in doc.blocks:
        if block.name.startswith("*"):
            continue
        centered = [e for e in block
                    if e.dxftype() == "MTEXT"
                    and e.dxf.get("attachment_point", 1) in (2, 5, 8)
                    and _is_horizontal_mtext(e)]
        if not centered:
            continue
        for ins in inserts_by_block.get(block.name, [])[:1]:
            ix, iy = ins.dxf.insert.x, ins.dxf.insert.y
            best = min(label_anchors, key=lambda a: (a[1] - ix) ** 2 + (a[2] - iy) ** 2)
            if (best[1] - ix) ** 2 + (best[2] - iy) ** 2 > 150.0 ** 2:
                continue
            try:
                rot = math.radians(float(ins.dxf.get("rotation", 0.0) or 0.0))
                sx = float(ins.dxf.get("xscale", 1.0) or 0.0)
                sy = float(ins.dxf.get("yscale", 1.0) or 0.0)
                cos_r, sin_r = math.cos(rot), math.sin(rot)
                base = block.block.dxf.get("base_point", (0.0, 0.0, 0.0))
                bx, by = float(base[0]), float(base[1])
            except Exception:
                continue
            ax = sx * cos_r
            ay = -sy * sin_r
            for ent in centered:
                try:
                    lx, ly = ent.dxf.insert.x, ent.dxf.insert.y
                    world_x = ix + ax * (lx - bx) + ay * (ly - by)
                    dx_world = best[1] - world_x
                    if abs(ax) >= abs(ay) and abs(ax) > 1e-9:
                        ent.dxf.insert = (lx + dx_world / ax, ly, ent.dxf.insert.z)
                    elif abs(ay) > 1e-9:
                        ent.dxf.insert = (lx, ly + dx_world / ay, ent.dxf.insert.z)
                    else:
                        continue
                    stats["recenter_label"] = stats.get("recenter_label", 0) + 1
                except Exception:
                    continue


def compensate_text_heights(doc, style_factors, stats):
    """按样式换算 MTEXT/TEXT/ATTDEF/ATTRIB 字高，使 AutoCAD 渲染字号与 SolidWorks 排版一致。"""
    changed = 0

    def adjust(space):
        nonlocal changed
        for ent in space:
            etype = ent.dxftype()
            if etype not in ("TEXT", "MTEXT", "ATTDEF", "ATTRIB"):
                continue
            style = (ent.dxf.get("style") or "Standard").strip().lower()
            factor = style_factors.get(style)
            if not factor or abs(factor - 1.0) < 1e-4:
                continue
            attr = "char_height" if etype == "MTEXT" else "height"
            try:
                height = float(ent.dxf.get(attr) or 0.0)
            except (TypeError, ValueError):
                continue
            if height <= 0:
                continue
            ent.dxf.set(attr, round(height * factor, 4))
            changed += 1

    for space in layout_spaces(doc):
        adjust(space)
    for block in doc.blocks:
        if block.name.startswith("*"):
            continue
        adjust(block)
    stats["metric_adjusted"] = changed


_STYLE_ATTR_KEYS = ("flags", "height", "width", "oblique", "generation_flags", "last_height", "font", "bigfont")


def _find_symbol_by_name(collection, name):
    """按名称查找符号表记录；先精确，再大小写不敏感，避免 SW 大写 STANDARD 重复建表。"""
    if not name:
        return None
    try:
        ent = collection.get(name)
        if ent is not None:
            return ent
    except Exception:
        pass
    low = str(name).strip().lower()
    try:
        for ent in collection:
            try:
                if str(ent.dxf.name).strip().lower() == low:
                    return ent
            except Exception:
                pass
    except Exception:
        pass
    return None


_FMT_CODE_RE = re.compile(r"\\F[^;]*;")
_LINE_BREAK_RE = re.compile(r"\\P|\\n|\^J|\r\n|\r|\n", re.I)


def _normalize_annotation_text(text):
    """去掉 MTEXT 格式码并统一换行，便于与 SW Note 文本逐行匹配。"""
    s = _FMT_CODE_RE.sub("", text or "")
    return _LINE_BREAK_RE.sub("\n", s).strip()


def _annotation_anchors_model(note_positions, sheet, types=None):
    """SW 侧车锚点（米）换算到模型坐标，并带上实际字高（模型单位）。"""
    if not note_positions or not isinstance(sheet, dict):
        return []
    try:
        scale = float(sheet.get("scale") or 0.0)
    except (TypeError, ValueError):
        scale = 0.0
    if scale <= 0:
        return []
    k = 1000.0 * scale
    out = []
    for a in note_positions:
        if types is not None and a.get("type", 6) not in types:
            continue
        try:
            h = float(a.get("height") or 0.0)
        except (TypeError, ValueError):
            h = 0.0
        try:
            x = float(a["x"]) * k
            y = float(a["y"]) * k
        except (KeyError, TypeError, ValueError):
            continue
        parts = []
        for part in a.get("parts") or []:
            try:
                ph = float(part.get("height") or 0.0) * k
            except (TypeError, ValueError):
                ph = 0.0
            if ph > 0:
                parts.append({"text": part.get("text") or "", "h": ph})
        out.append({"text": a.get("text") or "", "x": x, "y": y, "h": h * k,
                    "font": a.get("font") or "", "type": a.get("type", 6),
                    "parts": parts})
    return out


def _clone_dimstyle(doc, base, name):
    """复制标注样式用于单个公差框，避免改动共用样式的其他几何参数。"""
    style = base.copy()
    style.dxf.name = name
    doc.dimstyles.add_entry(style)
    return doc.dimstyles.get(name) or style


def calibrate_tolerance_frames(doc, note_positions, sheet, style_factors, stats):
    """按 SW GTol 真实锚点/字高校正 TOLERANCE；框格子几何由 staticize_tolerance_frames 固定。"""
    anchors = [a for a in _annotation_anchors_model(note_positions, sheet, (5,)) if a["h"] > 0]
    if not anchors:
        return
    tols = [e for e in doc.modelspace() if e.dxftype() == "TOLERANCE"]
    if not tols:
        return
    used = set()
    for ent in tols:
        ins = ent.dxf.insert
        cands = [(i, a) for i, a in enumerate(anchors) if i not in used] or list(enumerate(anchors))
        idx, best = min(cands, key=lambda pair: abs(pair[1]["x"] - ins.x) +
                        0.02 * abs(pair[1]["y"] - ins.y))
        if abs(best["x"] - ins.x) > 5.0 or abs(best["y"] - ins.y) > 80.0:
            continue
        used.add(idx)
        # SW 的 GetTextPoint 是框左上角；SW 导出时把 TOLERANCE 插入点整体下移了一个字高。
        # 只平移插入点，框线/格子尺寸由 AutoCAD 按 dimstyle 渲染，不做任何缩放。
        if abs(best["x"] - ins.x) > 1e-4 or abs(best["y"] - ins.y) > 1e-4:
            ent.dxf.insert = (round(best["x"], 4), round(best["y"], 4), ins.z)
            stats["tolerance_reposition"] += 1
        base_name = (ent.dxf.get("dimstyle") or "Standard").strip()
        base = _find_symbol_by_name(doc.dimstyles, base_name)
        if base is None:
            continue
        txsty = (base.dxf.get("dimtxsty") or "").strip().lower()
        factor = style_factors.get(txsty, 1.0)
        target = round(best["h"] * factor, 4)
        if target <= 0:
            continue
        name = "SW_GTOL_H%05d" % int(round(target * 100.0))
        style = _find_symbol_by_name(doc.dimstyles, name)
        if style is None:
            try:
                style = _clone_dimstyle(doc, base, name)
            except Exception:
                style = None
        if style is None:
            continue
        try:
            style.dxf.dimtxt = target
            ent.dxf.dimstyle = style.dxf.name
            stats["tolerance_height"] += 1
        except Exception:
            pass


def staticize_tolerance_frames(doc, stats):
    """把原生 TOLERANCE 换成固定格子尺寸的静态块框。

    AutoCAD 会按文字内容自动伸缩 TOLERANCE 的符号格/基准格，导致与 SW 固定格子的
    公差框不一致。这里按 SW 静态块量出的固定尺寸重建框线：符号格 35、公差值格
    55.863、基准格 35、行高 35（模型单位）；只替换渲染，不改锚点/字高。
    """
    tols = [e for e in list(doc.modelspace()) if e.dxftype() == "TOLERANCE"]
    if not tols:
        return

    symbol_width = 35.0
    value_width = 55.863
    datum_width = 35.0
    row_height = 35.0
    symbol_scale = 0.004593768615219528
    symbol_offset_x = 3.0625
    symbol_offset_y = -8.3622
    text_offset_x = 43.742
    datum_text_offset_x = 13.672
    text_offset_y = -5.7692
    symbol_blocks = {
        "b": "SW_SYMBOL_IGTOL_PERP",
        "c": "SW_SYMBOL_IGTOL_FLAT",
        "f": "SW_SYMBOL_IGTOL_STRAIGHT",
    }
    dim_line_attribs = {"layer": "08标注层", "color": 0, "lineweight": BYLAYER}
    text_attribs_base = {"layer": "08标注层", "color": 0}

    def parse_rows(content):
        rows = []
        for raw in re.split(r"\^J|\\P|\r\n|\r|\n", content or ""):
            raw = raw.strip()
            if not raw:
                continue
            m = re.search(r"\{\\Fgdt;([A-Za-z0-9]+)\}", raw, re.I)
            code = (m.group(1) if m else "").lower()
            rest = raw[m.end():] if m else raw
            fields = [f.strip() for f in rest.split("%%v")]
            value = fields[1] if len(fields) > 1 else ""
            # fields[0] 是符号后的空段，fields[2] 是实体状态（M/L），基准从 fields[3] 开始。
            datums = [f for f in fields[3:] if f and f != "^J"][:3]
            rows.append((code, value, datums))
        return rows

    for ent in tols:
        rows = parse_rows(ent.dxf.get("content", ""))
        if not rows:
            continue
        ins = ent.dxf.insert
        layer = DIM_LAYER  # 公差框固定落在 08标注层，颜色随层（黄），与文本层一致
        old_handle = ent.dxf.handle
        dimstyle = _find_symbol_by_name(doc.dimstyles, ent.dxf.get("dimstyle") or "Standard")
        try:
            text_height = float(dimstyle.dxf.get("dimtxt") or 0.0) if dimstyle else 0.0
        except (TypeError, ValueError):
            text_height = 0.0
        if text_height <= 0:
            text_height = 15.34
        text_style = (dimstyle.dxf.get("dimtxsty") or "").strip() if dimstyle else ""
        if text_style and _find_symbol_by_name(doc.styles, text_style) is None:
            text_style = "Standard"

        block_name = "SW_GTOL_FIX_%s" % re.sub(r"[^0-9A-Fa-f]", "", old_handle)
        if _find_block_case_insensitive(doc, block_name) is not None:
            continue
        try:
            block = doc.blocks.new(name=block_name)
        except Exception:
            continue

        for i, (code, value, datums) in enumerate(rows):
            y_top = -row_height * i
            y_bottom = y_top - row_height
            width = symbol_width + value_width + datum_width * len(datums)
            xs = [0.0, symbol_width, symbol_width + value_width]
            xs.extend(symbol_width + value_width + datum_width * j
                      for j in range(1, len(datums) + 1))
            for x in xs:
                block.add_line((x, y_top), (x, y_bottom), dxfattribs=dim_line_attribs)
            block.add_line((0.0, y_top), (width, y_top), dxfattribs=dim_line_attribs)
            block.add_line((0.0, y_bottom), (width, y_bottom), dxfattribs=dim_line_attribs)

            sym_name = symbol_blocks.get(code)
            if sym_name and _find_block_case_insensitive(doc, sym_name) is not None:
                try:
                    block.add_blockref(
                        sym_name,
                        (symbol_offset_x, symbol_offset_y + y_top),
                        dxfattribs={
                            "layer": "08标注层", "color": 0,
                            "xscale": symbol_scale, "yscale": symbol_scale,
                            "zscale": symbol_scale,
                        },
                    )
                except Exception:
                    pass
            # 关键：TEXT 一旦设置 halign/valign，DXF 以 align_point(组码11) 定位，
            # 而这里只写 insert(组码10)，经 LibreDWG 往返后 align_point 丢失归零，
            # 导致所有行的文字重叠到原点（"B0.001" 叠字）。改为纯 insert 定位，
            # 手动按格子中心计算基线坐标，保证每行每格文字互不重叠。
            def _centered_text(cell_x0, cell_w, s, halign_center):
                txt_w = len(s) * text_height * 0.6
                x = cell_x0 + (cell_w - txt_w) / 2.0 if halign_center else cell_x0 + 2.0
                # TEXT 默认左下基线：把基线放到格子垂直中心偏下 text_height*0.35 处
                y = y_top - row_height * 0.5 - text_height * 0.35
                return x, y

            if value:
                x, y = _centered_text(symbol_width, value_width, value, True)
                block.add_text(value, dxfattribs=dict(
                    text_attribs_base,
                    height=text_height, style=text_style or "Standard",
                    insert=(x, y, 0.0)))
            for j, datum in enumerate(datums):
                cell_x0 = symbol_width + value_width + datum_width * j
                x, y = _centered_text(cell_x0, datum_width, datum, True)
                block.add_text(datum, dxfattribs=dict(
                    text_attribs_base,
                    height=text_height, style=text_style or "Standard",
                    insert=(x, y, 0.0)))

        msp = doc.modelspace()
        try:
            msp.delete_entity(ent)
        except Exception:
            continue
        new_ent = msp.add_blockref(
            block_name, (ins.x, ins.y, ins.z),
            dxfattribs={"layer": layer, "color": 256, "lineweight": BYLAYER})
        for leader in msp.query("LEADER"):
            if leader.dxf.get("annotation_handle") == old_handle:
                leader.dxf.annotation_handle = new_ent.dxf.handle
        stats["tolerance_static"] += 1


def calibrate_note_text_heights(doc, note_positions, sheet, style_factors, stats):
    """用 SW Note 实际文字格式高度校准 DWG 文字（含块内技术说明）。"""
    anchors = [a for a in _annotation_anchors_model(note_positions, sheet, (6,)) if a["h"] > 0]
    if not anchors:
        return
    targets = {}
    for a in anchors:
        # 优先用 SW 逐段文字高度：GetTextFormat(0) 对复合注记会返回整段默认值，不能直接当行高。
        pieces = a.get("parts") or []
        if pieces:
            for part in pieces:
                for line in _normalize_annotation_text(part.get("text", "")).split("\n"):
                    key = line.strip()
                    if len(key) >= 2:
                        targets.setdefault(key, set()).add(round(part["h"], 3))
        else:
            for line in _normalize_annotation_text(a["text"]).split("\n"):
                key = line.strip()
                if len(key) >= 2:
                    targets.setdefault(key, set()).add(round(a["h"], 3))
    if not targets:
        return

    def adjust(space, block_name=""):
        for ent in space:
            etype = ent.dxftype()
            if etype not in ("MTEXT", "TEXT"):
                continue
            layer = (ent.dxf.get("layer") or "").strip()
            if layer != TEXT_LAYER and not block_name.startswith("SW_NOTE"):
                continue
            key = _normalize_annotation_text(ent.dxf.get("text", "")).strip()
            values = targets.get(key)
            if not values or len(values) != 1:
                continue
            attr = "char_height" if etype == "MTEXT" else "height"
            style = (ent.dxf.get("style") or "Standard").strip().lower()
            target = next(iter(values)) * style_factors.get(style, 1.0)
            try:
                cur = float(ent.dxf.get(attr) or 0.0)
            except (TypeError, ValueError):
                cur = 0.0
            if cur <= 0 or abs(cur - target) / cur < 0.01:
                continue
            try:
                ent.dxf.set(attr, round(target, 4))
                stats["note_height_calibrated"] += 1
            except Exception:
                pass

    for space in layout_spaces(doc):
        adjust(space)
    for block in doc.blocks:
        if block.name.startswith("*"):
            continue
        adjust(block, block.name)


def _find_block_case_insensitive(doc, name):
    if not name:
        return None
    try:
        if name in doc.blocks:
            return doc.blocks.get(name)
    except Exception:
        pass
    low = str(name).strip().lower()
    for blk in doc.blocks:
        if str(blk.name).strip().lower() == low:
            return blk
    return None


def _create_arrow_block(doc, blk_def):
    name = blk_def.get("name")
    if not name or _find_block_case_insensitive(doc, name) is not None:
        return False
    base = blk_def.get("base") or [0.0, 0.0, 0.0]
    try:
        block = doc.blocks.new(name=name, base_point=tuple(base[:3]))
    except Exception:
        return False
    for ent in blk_def.get("entities") or []:
        etype = ent.get("type")
        attribs = {
            "layer": ent.get("layer", "0"),
            "color": ent.get("color", 256),
            "linetype": ent.get("linetype", "BYLAYER"),
            "lineweight": ent.get("lineweight", -1),
        }
        try:
            if etype == "LINE":
                block.add_line(ent.get("start"), ent.get("end"), dxfattribs=attribs)
            elif etype == "LWPOLYLINE":
                attribs["const_width"] = ent.get("const_width", 0.0)
                block.add_lwpolyline(ent.get("points") or [], close=bool(ent.get("closed", False)),
                                     dxfattribs=attribs)
            elif etype == "SOLID":
                block.add_solid([ent.get("vtx0"), ent.get("vtx1"), ent.get("vtx2"), ent.get("vtx3")],
                                dxfattribs=attribs)
        except Exception:
            pass
    return True


def apply_template_styles(doc, spec, scale_factor, stats):
    """把标准模板解析出的文字/标注/引线/表格样式写入当前 DWG。

    文字样式、标注样式、引线样式通过 ezdxf 符号表/对象直接写；表格样式对象不由
    ezdxf 解析，保存 DXF 后由 patch_table_style_file 按原始标签替换。
    """
    template = spec.get("template_styles") or {}
    counts = {"text": 0, "dim": 0, "leader": 0, "table": 0, "arrow_block": 0}
    if not isinstance(template, dict) or not template:
        stats["template_styles"] = counts
        return counts

    # 1) 标注样式引用的自定义箭头块（_Open30/_Oblique 等）缺失时补建
    for blk in template.get("arrow_blocks") or []:
        if _create_arrow_block(doc, blk):
            counts["arrow_block"] += 1

    # 2) 文字样式：同名的（大小写不敏感）更新，不重复建表
    for st in template.get("text_styles") or []:
        name = str(st.get("name") or "").strip()
        if not name:
            continue
        attrs = {k: st[k] for k in _STYLE_ATTR_KEYS if k in st}
        style = _find_symbol_by_name(doc.styles, name)
        try:
            if style is None:
                doc.styles.new(name, dxfattribs=attrs)
            else:
                for key, value in attrs.items():
                    try:
                        style.dxf.set(key, value)
                    except Exception:
                        pass
                try:
                    style.discard_xdata("ACAD")
                except Exception:
                    pass
            counts["text"] += 1
        except Exception:
            pass

    # 当前文字样式必须指向 TrueType 长仿宋，否则手工标注沿用模板 SHX 会出现方块字/字号不一致。
    text_cfg = spec.get("text") or {}
    if str(text_cfg.get("font_kind") or "ttf").strip().lower() == "ttf":
        font_file = str(text_cfg.get("font_file") or "simfang.ttf").strip()
        for name in ("Standard", "仿宋", "TemplText"):
            st = _find_symbol_by_name(doc.styles, name)
            if st is None or not font_file:
                continue
            try:
                st.dxf.font = font_file
                st.dxf.bigfont = ""
            except Exception:
                pass

    # 3) 标注样式：保留模板纸面参数；dimscale 默认同步为 SW 图纸比例系数。
    # 手工标注用当前样式直接生成，必须让 dimtxt 保持纸面字高，不能再乘一次比例。
    sync_dimscale = _as_bool(template.get("sync_dimscale_to_sheet"), True)
    try:
        factor = float(scale_factor) if scale_factor else 0.0
    except (TypeError, ValueError):
        factor = 0.0
    dim_cfg = spec.get("dim") or {}
    sheet_cfg = stats.get("sheet") or {}
    try:
        # 手工标注跟随配置中的纸面字高（默认 3.5），与当前文本层实际字号一致；
        # 图幅字母高表（A0=5）会让手工标注明显大于 SW 已有标注，不再优先。
        paper_letter = float(dim_cfg.get("text_height") or 3.5)
    except (TypeError, ValueError):
        paper_letter = 3.5
    text_color = as_int(dim_cfg.get("text_color", 2), 2)
    fixed_dim_color = str(dim_cfg.get("color_mode") or "fixed").lower() == "fixed"
    for ds in template.get("dim_styles") or []:
        name = str(ds.get("name") or "").strip()
        if not name:
            continue
        attrs = {k: v for k, v in ds.items() if k != "name"}
        if sync_dimscale and factor > 0:
            attrs["dimscale"] = factor
            attrs["dimtxt"] = paper_letter
        attrs["dimdsep"] = as_int(dim_cfg.get("decimal_separator", 46), 46)
        if fixed_dim_color:
            attrs["dimclrt"] = text_color
            attrs["dimclrd"] = text_color
            attrs["dimclre"] = text_color
        else:
            # ByLayer：模板样式里残留的显式颜色（如 dimclrt=黄2）也要清成随层，
            # 保证手工标注文字与实体颜色一致、由所在图层决定。
            attrs["dimclrt"] = 256
            attrs["dimclrd"] = 256
            attrs["dimclre"] = 256
        txsty = attrs.get("dimtxsty")
        if txsty:
            target_style = _find_symbol_by_name(doc.styles, txsty)
            if target_style is None:
                attrs.pop("dimtxsty", None)
            else:
                attrs["dimtxsty"] = target_style.dxf.name
        for blk_key in ("dimblk", "dimblk1", "dimblk2", "dimldrblk"):
            blk_name = attrs.get(blk_key)
            if isinstance(blk_name, str) and blk_name:
                target_block = _find_block_case_insensitive(doc, blk_name)
                if target_block is None:
                    # 未提供的自定义箭头块回退默认实心箭头，避免 AutoCAD 引用缺失块
                    attrs[blk_key] = ""
        style = _find_symbol_by_name(doc.dimstyles, name)
        try:
            # 重建同名样式，清掉 SW 导出时遗留的未在模板中出现的旧属性
            # （例如 SW 的 Standard 带 dimtxt=25/dimtxsty=SLDTEXTSTYLE0）。
            if style is not None:
                try:
                    doc.dimstyles.remove(style.dxf.name)
                except Exception:
                    pass
            style = doc.dimstyles.new(name)
            for key, value in attrs.items():
                try:
                    style.dxf.set(key, value)
                except Exception:
                    pass
            counts["dim"] += 1
        except Exception:
            pass

    # 4) 引线样式（MLEADERSTYLE）：写回 ezdxf 对象集合
    for ls in template.get("leader_styles") or []:
        name = str(ls.get("name") or "").strip()
        if not name:
            continue
        try:
            existing = doc.mleader_styles.get(name)
        except Exception:
            existing = None
        if existing is None:
            try:
                if name in doc.mleader_styles:
                    doc.mleader_styles.delete(name)
            except Exception:
                pass
            try:
                mls = doc.mleader_styles.new(name)
            except Exception:
                continue
        else:
            mls = existing
        for key, value in ls.items():
            if key in ("name", "text_style", "leader_linetype", "arrow_block", "block_record",
                       "text_style_handle", "leader_linetype_handle", "arrow_head_handle",
                       "block_record_handle", "handle", "owner"):
                continue
            try:
                mls.dxf.set(key, value)
            except Exception:
                pass
        ts_name = ls.get("text_style") or "Standard"
        target_style = _find_symbol_by_name(doc.styles, ts_name)
        if target_style is not None:
            try:
                mls.dxf.text_style_handle = target_style.dxf.handle
            except Exception:
                pass
        lt_name = ls.get("leader_linetype")
        if lt_name:
            target_lt = _find_symbol_by_name(doc.linetypes, lt_name)
            if target_lt is not None:
                try:
                    mls.dxf.leader_linetype_handle = target_lt.dxf.handle
                except Exception:
                    pass
        try:
            if not ls.get("arrow_block"):
                mls.dxf.arrow_head_handle = "0"
            else:
                blk = _find_block_case_insensitive(doc, ls.get("arrow_block"))
                if blk is not None:
                    mls.dxf.arrow_head_handle = blk.block_record_handle
        except Exception:
            pass
        counts["leader"] += 1

    counts["table"] = len(template.get("table_styles") or [])
    stats["template_styles"] = counts
    return counts


def _table_style_raw_tags(ts_def):
    """将配置里的表格样式原始标签应用 UI 覆盖字段（名称/方向/单元格边距）。"""
    raw = []
    for pair in ts_def.get("raw") or []:
        try:
            raw.append([int(pair[0]), str(pair[1])])
        except Exception:
            continue
    if not raw:
        return []
    name = str(ts_def.get("name") or "").strip()
    direction = ts_def.get("direction")
    margins = ts_def.get("margins") or []
    out = []
    name_seen = False
    name_done = False
    dir_done = False
    seen_40 = False
    seen_41 = False
    for code, value in raw:
        if code == 3 and not name_done and name:
            value = name
            name_seen = True
            name_done = True
        elif code == 3:
            name_seen = True
        elif code == 70 and not dir_done and direction is not None:
            try:
                value = str(int(float(direction)))
                dir_done = True
            except Exception:
                pass
        elif name_seen and code == 40 and not seen_40 and len(margins) >= 1:
            try:
                value = "%g" % float(margins[0])
                seen_40 = True
            except Exception:
                pass
        elif name_seen and code == 41 and not seen_41 and len(margins) >= 2:
            try:
                value = "%g" % float(margins[1])
                seen_41 = True
            except Exception:
                pass
        out.append([code, value])
    return out


def patch_table_style_file(dxf_path, spec, stats):
    """按原始标签替换 DXF 中 TABLESTYLE 对象的 AcDbTableStyle 段。

    ezdxf 不解析 TABLESTYLE（以 DXFTagStorage 透传），无法通过对象模型改内部字段；
    在 DXF 保存后直接替换原始标签，保留原 handle/owner/字典引用，DXF 结构保持合法。
    """
    template = spec.get("template_styles") or {}
    defs = template.get("table_styles") or []
    if not defs:
        stats["template_tables"] = 0
        return 0
    try:
        with open(dxf_path, "r", encoding="utf-8", errors="surrogateescape") as fh:
            text = fh.read()
    except Exception:
        stats["template_tables"] = 0
        return 0
    lines = text.splitlines()
    pairs = [[lines[i], lines[i + 1]] for i in range(0, len(lines) - 1, 2)]
    changed = 0
    for ts_def in defs:
        target_tags = _table_style_raw_tags(ts_def)
        if not target_tags:
            continue
        target_name = str(ts_def.get("name") or "").strip().lower()
        ranges = []
        i = 0
        while i < len(pairs):
            if pairs[i][0].strip() == "0" and pairs[i][1].strip() == "TABLESTYLE":
                start = i + 1
                j = start
                while j < len(pairs) and pairs[j][0].strip() != "0":
                    j += 1
                ranges.append((start, j))
                i = j
            else:
                i += 1
        chosen = None
        for start, end in ranges:
            obj_name = ""
            seen_sub = False
            for k in range(start, end):
                code = pairs[k][0].strip()
                if code == "100" and pairs[k][1].strip() == "AcDbTableStyle":
                    seen_sub = True
                    continue
                if seen_sub and code == "3":
                    obj_name = pairs[k][1].strip().lower()
                    break
            if target_name and obj_name == target_name:
                chosen = (start, end)
                break
        if chosen is None and ranges and not target_name:
            chosen = ranges[0]
        if chosen is None and ranges and target_name:
            # 导出 DWG 通常自带 Standard 表格样式，模板名称未命中时仍替换默认表样式
            chosen = ranges[0]
        if chosen is None:
            continue
        start, end = chosen
        sub = start
        while sub < end and not (pairs[sub][0].strip() == "100" and
                                 pairs[sub][1].strip() == "AcDbTableStyle"):
            sub += 1
        if sub >= end:
            continue
        new_body = [[str(code), str(value)] for code, value in target_tags]
        pairs = pairs[:sub] + new_body + pairs[end:]
        changed += 1
    if changed:
        out_lines = []
        for pair in pairs:
            out_lines.append(pair[0])
            out_lines.append(pair[1])
        with open(dxf_path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("\n".join(out_lines) + "\n")
    stats["template_tables"] = changed
    return changed


def resolve_drawing_scale(spec, sheet):
    """返回 (比例系数, 来源)：优先使用 C# 从 SolidWorks 读到的图纸比例，其次图框识别。"""
    info = spec.get("drawing_scale") or {}
    if isinstance(info, dict):
        try:
            factor = float(info.get("factor") or 0.0)
        except (TypeError, ValueError):
            factor = 0.0
        if factor > 0:
            return factor, "SW"
    if sheet:
        try:
            factor = float(sheet.get("scale") or 0.0)
            if factor > 0:
                return factor, "图框"
        except (TypeError, ValueError):
            pass
    return 1.0, "默认"


def sync_dimstyles_to_sheet_scale(doc, spec, factor, stats):
    """统一所有标注样式到"纸面字高 × dimscale"机制，使标注随图纸比例联动。

    SW 导出的 SLDDIMSTYLE* 系列把文字高度直接写成模型高度（如 15.34），
    dimscale 留空。这类标注被复制到不同比例的图纸后仍是写死高度，不会随
    新图纸比例缩放（用户反馈的"缩放比例没应用"）。这里把 dimtxt 换算回纸面
    字高（原模型高度 / factor），dimscale 显式设为图纸比例系数 factor，
    视觉高度不变（纸面字高 × factor = 原模型高度），但此后修改图纸比例或
    复制到同比例体系图纸时，标注能随 dimscale 正确联动。
    """
    if not factor or factor <= 0:
        return
    dim = spec.get("dim", {}) or {}
    prefix = dim.get("style_prefix") or "SLDDIMSTYLE"
    # 模板样式（线性标注/Standard 等）已由 apply_template_styles 设好 dimscale，
    # 这里只处理 SW 原生、dimscale 为空的 SLDDIMSTYLE* 系列。
    converted = 0
    for style in doc.dimstyles:
        name = style.dxf.name
        if not name.startswith(prefix):
            continue
        raw_scale = style.dxf.get("dimscale")
        try:
            cur_scale = float(raw_scale) if raw_scale else 0.0
        except (TypeError, ValueError):
            cur_scale = 0.0
        if cur_scale > 0:
            # 已有有效 dimscale，只校准到图纸比例，不动 dimtxt。
            if abs(cur_scale - factor) >= 1e-4:
                style.dxf.dimscale = factor
                converted += 1
            continue
        try:
            model_txt = float(style.dxf.get("dimtxt") or 0.0)
        except (TypeError, ValueError):
            model_txt = 0.0
        if model_txt > 0:
            # 模型高度 -> 纸面高度，dimscale 承担比例放大。
            style.dxf.dimtxt = round(model_txt / factor, 4)
        style.dxf.dimscale = factor
        converted += 1
    stats["dimscale_synced"] = converted


def apply_drawing_scale_vars(doc, spec, factor, stats):
    """把图纸比例和当前标注变量写入 DXF 头，保证 AutoCAD 里手工标注与 SW 一致。"""
    dim_cfg = spec.get("dim") or {}
    sheet_cfg = stats.get("sheet") or {}
    try:
        paper_letter = float(dim_cfg.get("text_height") or 3.5)
    except (TypeError, ValueError):
        paper_letter = 3.5
    model_letter = paper_letter * factor
    try:
        doc.header["$DIMSCALE"] = float(factor)
        doc.header["$LTSCALE"] = float(factor)
        doc.header["$CELTSCALE"] = 1.0
        doc.header["$PSLTSCALE"] = 1
        doc.header["$INSUNITS"] = 4     # 毫米
        doc.header["$MEASUREMENT"] = 1  # 公制
        # 关键：DIMTXT 是纸面字高，DIMSCALE 会再乘一次；原值 17.5×5 导致手工标注巨大。
        doc.header["$DIMTXT"] = paper_letter
        doc.header["$TEXTSIZE"] = model_letter
        doc.header["$DIMASZ"] = 3.0
        doc.header["$DIMDSEP"] = as_int(dim_cfg.get("decimal_separator", 46), 46)
        doc.header["$DIMDEC"] = as_int(dim_cfg.get("decimals", 2), 2)
        doc.header["$DIMZIN"] = as_int(dim_cfg.get("zero_suppress", 10), 10)
        doc.header["$DIMLUNIT"] = as_int(dim_cfg.get("linear_unit", 2), 2)
        if str(dim_cfg.get("color_mode") or "fixed").lower() == "fixed":
            doc.header["$DIMCLRT"] = as_int(dim_cfg.get("text_color", 2), 2)
        else:
            doc.header["$DIMCLRT"] = 256  # ByLayer
    except Exception:
        pass
    template = spec.get("template_styles") or {}
    if isinstance(template, dict):
        active_dim = template.get("default_dim_style")
        if active_dim:
            style = _find_symbol_by_name(doc.dimstyles, active_dim)
            if style is not None:
                try:
                    doc.header["$DIMSTYLE"] = style.dxf.name
                except Exception:
                    pass
        active_text = template.get("default_text_style")
        if active_text:
            style = _find_symbol_by_name(doc.styles, active_text)
            if style is not None:
                try:
                    doc.header["$TEXTSTYLE"] = style.dxf.name
                except Exception:
                    pass
    stats["scale_factor"] = float(factor)


def polish(doc, spec, note_positions=None):
    stats = {"font": 0, "layer_lw": 0, "layer_color": 0, "layer_linetype": 0, "layer_created": 0,
             "entity_lw": 0, "dimstyle": 0, "dimcolor": 0, "dimcolor_bylayer": 0,
             "dimscale_synced": 0,
             "regroup": 0, "regroup_hatch": 0, "font_mode": "TrueType",
             "font_preserved": 0, "font_fallback": 0, "font_used": {},
             "dimtext": 0, "hatch_color": 0, "legacy_moved": 0, "legacy_purged": 0,
             "leader_layer": 0, "text_layer": 0, "linetype_bylayer": 0,
             "dim_text_height": 0, "symbol_text_height": 0, "extra_lw": 0,
             "metric_adjusted": 0, "metric_factors": {}, "dim_txt_scaled": 0,
             "recenter_note": 0, "recenter_formula": 0, "recenter_label": 0,
             "tolerance_reposition": 0, "tolerance_height": 0, "tolerance_static": 0,
             "note_height_calibrated": 0,
             "entity_color": 0, "off_sheet_removed": 0,
             "sheet": None, "dim_height": None, "scale": 1.0, "scale_source": "默认",
             "scale_factor": 1.0, "template_styles": {}, "template_tables": 0}

    layers = spec.get("layers", {}) or {}
    keep_lw = set(spec.get("keep_layer_lineweight", []) or [])
    expected_scale = None
    scale_info = spec.get("drawing_scale") or {}
    if isinstance(scale_info, dict):
        try:
            expected_scale = float(scale_info.get("factor") or 0.0) or None
        except (TypeError, ValueError):
            expected_scale = None
    sheet = detect_sheet(doc, expected_scale)
    if sheet is None and expected_scale:
        # 图框层无法识别时仍以 SW 比例继续处理
        sheet = {"paper": "?", "orientation": "?", "scale": expected_scale,
                 "letter_mm": 3.5, "letter_model": 3.5 * expected_scale}
    stats["sheet"] = sheet
    # 图框层/Defpoints 也归入统一线宽组，不再豁免实体 BYLAYER，避免残留 0.18/Default 等非标线宽。
    keep_lw -= set([FRAME_LAYER, DEFPOINTS_LAYER])

    # 0) 归层：图层 0 几何按线型分到 01/04/05；引线→09；文本→11；遗留层合并并清理。
    regroup_layers(doc, spec, stats)

    # 0.2) 清理完全位于图框外的残留视图，避免导出图面越框。
    if spec.get("remove_off_sheet_entities", True):
        remove_off_sheet_entities(doc, stats)

    # 0.3) 实体显式颜色（SW 常见白色 7）改回 ByLayer，让图层国标颜色生效。
    if spec.get("entity_color_bylayer", True):
        stats["entity_color"] = fix_entity_colors(doc)

    # 0.5) 实体线型若与所在层线型一致则改 BYLAYER，避免实体级线型覆盖造成的不一致。
    if spec.get("entity_linetype_bylayer", True):
        for space in layout_spaces(doc):
            for ent in space:
                lt = (ent.dxf.get("linetype") or "").upper()
                if not lt or lt in ("BYLAYER", "BYBLOCK"):
                    continue
                if ent.dxf.layer not in doc.layers:
                    continue
                layer_lt = (doc.layers.get(ent.dxf.layer).dxf.get("linetype") or "CONTINUOUS").upper()
                if lt == layer_lt:
                    ent.dxf.linetype = "BYLAYER"
                    stats["linetype_bylayer"] += 1

    # 1) 文字样式：优先沿用 SolidWorks 原标注字体，缺失/不可用时回退到配置的长仿宋字体
    text = spec.get("text", {}) or {}
    font_kind = (text.get("font_kind") or "ttf").strip().lower()
    font = (text.get("font_file") or text.get("font") or "").strip()
    shx_font = (text.get("shx_font") or "gbenor.shx").strip() or "gbenor.shx"
    shx_bigfont = (text.get("shx_bigfont") or "gbcbig.shx").strip()
    use_shx = font_kind in ("shx", "bigfont", "shape")
    prefer_source = _as_bool(text.get("prefer_source_font"), True)
    compensate_metrics = _as_bool(text.get("compensate_text_height"), True) and not use_shx
    fallback_candidates = text.get("fallback_fonts") or []
    if isinstance(fallback_candidates, str):
        fallback_candidates = [fallback_candidates]
    fallback_candidates = [str(x).strip() for x in fallback_candidates if str(x).strip()]
    if font and all(x.lower() != font.lower() for x in fallback_candidates):
        fallback_candidates.append(font)
    installed_fonts = installed_ttf_fonts(text)
    fallback_font = None
    for cand in fallback_candidates:
        fallback_font = resolve_ttf_font(cand, installed_fonts)
        if fallback_font:
            break
    forced_font = resolve_ttf_font(font, installed_fonts) if font else None
    stats["font_mode"] = "SHX" if use_shx else ("TrueType(SW优先)" if prefer_source else "TrueType")
    prefix = text.get("style_prefix") or "SLDTEXTSTYLE"
    style_factors = {}
    style_meta = {}
    for style in doc.styles:
        name = style.dxf.name
        # 大小写不敏感：部分 DWG 的样式名为大写 STANDARD，需一并写入字体，
        # 避免 AutoCAD 回退到空字体导致标注/文字不显示。
        if not (name.startswith(prefix) or name.upper() == "STANDARD"):
            continue
        src_font = style.dxf.get("font") or ""
        src_xdata_font = style_xdata_font(style)
        via = "shx"
        if use_shx:
            # SHX 模式中 font 是主字形（默认 gbenor.shx），bigfont 负责中文（默认 gbcbig.shx）。
            style.dxf.font = shx_font
            try:
                style.dxf.bigfont = shx_bigfont
            except Exception:
                pass
        else:
            resolved = None
            if prefer_source:
                via = "source"
                resolved = resolve_ttf_font(src_font, installed_fonts)
                if not resolved:
                    resolved = resolve_ttf_font(src_xdata_font, installed_fonts)
                if not resolved:
                    resolved = fallback_font
                    via = "fallback"
            else:
                via = "forced"
                resolved = forced_font or fallback_font
            if not resolved:
                continue
            style.dxf.font = resolved
            try:
                style.dxf.bigfont = ""
            except Exception:
                pass
            if compensate_metrics:
                res_metrics = read_font_metrics(font_file_path(resolved, text))
                if not res_metrics:
                    res_metrics = font_metrics_from_name(resolved, installed_fonts, text)
                src_metrics = font_metrics_from_name(src_font, installed_fonts, text)
                if not src_metrics:
                    src_metrics = font_metrics_from_name(src_xdata_font, installed_fonts, text)
                if not src_metrics:
                    src_metrics = res_metrics
                factor = 1.0
                if res_metrics and src_metrics and res_metrics.get("cap_ratio") and src_metrics.get("asc_ratio"):
                    factor = res_metrics["cap_ratio"] / src_metrics["asc_ratio"]
                if 0.5 <= factor <= 1.15:
                    style_factors[name.lower()] = factor
                    stats["metric_factors"][name.lower()] = round(factor, 4)
                elif factor != 1.0:
                    stats["metric_factors"][name.lower()] = "skip(%.3f)" % factor
                style_meta[name.lower()] = {
                    "font_path": font_file_path(resolved, text),
                    "asc_ratio": (src_metrics or {}).get("asc_ratio"),
                    "factor": style_factors.get(name.lower(), 1.0),
                }
        # SW 在样式 XDATA 里缓存了旧字体中文名；不清理会导致 AutoCAD 另存 DWG 时
        # 按旧字体名解析失败并把字体清空（保留原字体时同样清掉旧缓存）。
        try:
            style.discard_xdata("ACAD")
        except Exception:
            pass
        stats["font"] += 1
        if not use_shx:
            if via == "source":
                stats["font_preserved"] += 1
            elif via == "fallback":
                stats["font_fallback"] += 1
            key = resolved.lower()
            stats["font_used"][key] = stats["font_used"].get(key, 0) + 1

    # 2) 图层颜色/线型/线宽：国标 01-12 + 内/外框层按配置表覆盖。
    # 兼容旧版 {name: lineweight}；新版 {name: {color, linetype, lineweight}}。
    for name, cfg in layers.items():
        color = None
        ltype = ""
        mm = cfg
        if isinstance(cfg, dict):
            try:
                color = int(cfg.get("color"))
            except (TypeError, ValueError):
                color = None
            ltype = str(cfg.get("linetype") or "").strip()
            mm = cfg.get("lineweight")
        layer = _find_symbol_by_name(doc.layers, name)
        if layer is None:
            layer = ensure_layer(doc, name)
            stats["layer_created"] += 1
        if color is not None and 0 <= color <= 255:
            layer.dxf.color = color
            stats["layer_color"] += 1
        if ltype:
            lt = _find_symbol_by_name(doc.linetypes, ltype)
            if lt is not None:
                layer.dxf.linetype = lt.dxf.name
                stats["layer_linetype"] += 1
        try:
            value = int(round(float(mm) * 100))
        except (TypeError, ValueError):
            continue
        if value < 0 or value > 21100:
            continue
        layer.dxf.lineweight = value
        stats["layer_lw"] += 1
    for layer in doc.layers:
        lw = layer.dxf.get("lineweight", -3)
        if lw is None or lw < 0:
            layer.dxf.lineweight = 25
            stats["extra_lw"] += 1

    # 3) 实体线宽统一 BYLAYER，让图层线宽生效
    if spec.get("entity_lineweight_bylayer", True):
        for space in layout_spaces(doc):
            for ent in space:
                if ent.dxf.layer in keep_lw:
                    continue
                if ent.dxf.get("lineweight", BYLAYER) >= 0:
                    ent.dxf.lineweight = BYLAYER
                    stats["entity_lw"] += 1

    # 4) 标注样式：小数位、尾随零抑制、文字颜色、文字样式、字高
    dim = spec.get("dim", {}) or {}
    dim_prefix = dim.get("style_prefix") or "SLDDIMSTYLE"
    decimals = as_int(dim.get("decimals", 2), 2)
    zero_suppress = as_int(dim.get("zero_suppress", 10), 10)
    decimal_sep = as_int(dim.get("decimal_separator", 46), 46)  # 46='.'；阻止 170,00
    linear_unit = as_int(dim.get("linear_unit", 2), 2)           # 2=Decimal 十进制
    color_mode = dim.get("color_mode") or "bylayer"
    text_color = as_int(dim.get("text_color", 3), 3)
    text_height = sheet["letter_model"] if sheet else dim.get("text_height")
    preserve_dim_height = prefer_source and not use_shx and compensate_metrics
    if not preserve_dim_height:
        stats["dim_height"] = text_height
    style_target = text.get("style_prefix") or "SLDTEXTSTYLE"
    want_font_style = (dim.get("text_style") or "").strip()

    for style in doc.dimstyles:
        name = style.dxf.name
        if name.startswith(dim_prefix) or name in ("ISO-25", "Standard"):
            style.dxf.dimdec = decimals
            style.dxf.dimzin = zero_suppress
            try:
                style.dxf.dimlunit = linear_unit
                style.dxf.dimdsep = decimal_sep
            except Exception:
                pass
            if prefer_source and not use_shx:
                # 标注样式沿用 SW 自带的文字样式（其字体由上面的 source-first 解析保留）；
                # 仅当源样式缺失时才用配置项兜底。
                cur_txsty = (style.dxf.get("dimtxsty") or "").strip()
                has_txsty = False
                if cur_txsty:
                    try:
                        doc.styles.get(cur_txsty)
                        has_txsty = True
                    except Exception:
                        has_txsty = False
                if not has_txsty:
                    style.dxf.dimtxsty = want_font_style or ((style_target + "0") if style_target else "Standard")
            elif want_font_style:
                style.dxf.dimtxsty = want_font_style
            elif font:
                style.dxf.dimtxsty = style_target + "0" if style_target else "Standard"
            if preserve_dim_height:
                # 保真模式：沿用 SW 原始 dimtxt，并按该标注样式所用文字样式的度量系数换算，
                # 使 TOLERANCE 等动态渲染实体以及后续编辑/重生成标注的字号与块内文字一致。
                try:
                    cur_dim_txt = float(style.dxf.get("dimtxt") or 0.0)
                except (TypeError, ValueError):
                    cur_dim_txt = 0.0
                txsty_name = (style.dxf.get("dimtxsty") or "").strip().lower()
                tx_factor = style_factors.get(txsty_name, 1.0)
                if cur_dim_txt > 0:
                    if abs(tx_factor - 1.0) >= 1e-4:
                        style.dxf.dimtxt = round(cur_dim_txt * tx_factor, 4)
                        stats["dim_txt_scaled"] += 1
                elif text_height is not None:
                    style.dxf.dimtxt = float(text_height)
            elif text_height is not None:
                try:
                    style.dxf.dimtxt = float(text_height)
                except (TypeError, ValueError):
                    pass
            if color_mode == "fixed":
                style.dxf.dimclrt = text_color
                style.dxf.dimclrd = text_color
                style.dxf.dimclre = text_color
                stats["dimcolor"] += 1
            else:
                # ByLayer：显式清掉 SW 导出遗留的写死颜色（如 dimclrt=黄2），
                # 让标注文字/线随所在图层颜色，符合 Autodesk "颜色随层" 规范。
                style.dxf.dimclrt = 256
                style.dxf.dimclrd = 256
                style.dxf.dimclre = 256
                stats["dimcolor_bylayer"] += 1
            stats["dimstyle"] += 1

    # 4.5) 尺寸块/符号块内已固化文字的字高按图幅同步（关闭时保持 SW 原始字高与排版）。
    # 注意：仅改块内 MTEXT 字高而不重排引线/块几何会造成文字重叠，默认关闭。
    if sheet and dim.get("fit_text_height", False):
        fit_annotation_text_heights(doc, sheet, stats)

    # 4.6) 字体度量换算：把 SW 字高换算为 AutoCAD 同 em 的 char_height，还原 SW 排版尺寸。
    if compensate_metrics and style_factors:
        compensate_text_heights(doc, style_factors, stats)

    # 4.7) 居中文字锚点校正：SW 导出的居中 MTEXT 锚点整体偏右，会导致标题栏/标签文字压框。
    recenter_centered_mtext(doc, style_meta if compensate_metrics else {}, sheet, note_positions, stats)

    # 4.8) SW 侧车字高校准：公差框按 GTol 实际字高/锚点对齐，块内技术说明按 Note 字高校准。
    # 只改文字高度与插入点，不改动公差框格子/图线几何（格子尺寸固定）。
    if sheet and note_positions:
        calibrate_tolerance_frames(doc, note_positions, sheet, style_factors, stats)
        calibrate_note_text_heights(doc, note_positions, sheet, style_factors, stats)
    # 公差框固定格子尺寸：必须替换 AutoCAD 动态 TOLERANCE，否则符号格/基准格随内容自动伸缩。
    staticize_tolerance_frames(doc, stats)

    # 5) 固化标注数值去尾随 0（DIMSTYLE 的 dimzin 对已生成文字无效）。
    if spec.get("normalize_dimension_text", True):
        stats["dimtext"] = fix_dimension_text(doc, decimals)

    # 6) 剖面线 ByBlock 改 ByLayer，跟随图层国标颜色。
    if spec.get("hatch_color_bylayer", True):
        stats["hatch_color"] = fix_hatch_colors(doc)

    # 7) 写入标准模板样式（文字/标注/引线/表格）并同步 SW 图纸比例。
    # 放在所有 SW 样式修正之后，避免模板样式（如 Standard 的 SHX 字形）被 SW 字体回退覆盖。
    scale_factor, scale_source = resolve_drawing_scale(spec, sheet)
    stats["scale"] = scale_factor
    stats["scale_source"] = scale_source
    apply_template_styles(doc, spec, scale_factor, stats)
    apply_drawing_scale_vars(doc, spec, scale_factor, stats)
    # 统一 SW 原生标注样式到 dimscale 机制，使标注随图纸比例联动。
    sync_dimstyles_to_sheet_scale(doc, spec, scale_factor, stats)

    return stats


def convert_dxf_to_dwg_autocad(in_dxf, out_dwg):
    """用 AutoCAD COM 打开 DXF 并另存 DWG。

    LibreDWG 的 dxf2dwg 回转后 DIMENSION 缓存块不会重新生成，AutoCAD 打开时所有尺寸
    标注不可见（需逐实体 Update 才出现）；改用 AutoCAD 自身另存可保留全部尺寸与样式。
    """
    import pythoncom
    import win32com.client
    from win32com.client import dynamic

    if os.path.isfile(out_dwg):
        os.remove(out_dwg)
    pythoncom.CoInitialize()
    doc = None
    try:
        try:
            app = win32com.client.GetActiveObject("AutoCAD.Application.24")
        except Exception:
            try:
                app = win32com.client.GetActiveObject("AutoCAD.Application")
            except Exception:
                try:
                    app = win32com.client.Dispatch("AutoCAD.Application.24")
                except Exception:
                    app = win32com.client.Dispatch("AutoCAD.Application")
        doc = app.Documents.Open(os.path.abspath(in_dxf), False)
        time.sleep(0.3)
        doc.SaveAs(os.path.abspath(out_dwg))
        try:
            doc.Close(False)
            doc = None
        except Exception:
            pass
    finally:
        if doc is not None:
            try:
                doc.Close(False)
            except Exception:
                pass
        pythoncom.CoUninitialize()
    if not os.path.isfile(out_dwg) or os.path.getsize(out_dwg) == 0:
        raise RuntimeError("AutoCAD SaveAs 未生成有效 DWG")


def convert_dxf_to_dwg(in_dxf, out_dwg):
    """优先 AutoCAD COM；显式要求或 AutoCAD 不可用时回退 LibreDWG dxf2dwg。"""
    mode = (os.environ.get("SW_POLISH_DWG_CONVERTER") or "autocad").strip().lower()
    if mode != "libredwg":
        try:
            convert_dxf_to_dwg_autocad(in_dxf, out_dwg)
            return "autocad"
        except Exception as exc:
            print("AutoCAD 转 DWG 失败，回退 LibreDWG（尺寸标注可能需 AutoCAD 重新生成）: %s" % exc)
    convert(in_dxf, out_dwg, find_tool("dxf2dwg"))
    return "libredwg"


def main():
    import ezdxf
    if len(sys.argv) < 4:
        print("用法: python polish_dwg.py <input.dwg> <spec.json> <output.dwg> [note_positions.json]")
        return 2
    src = os.path.abspath(sys.argv[1])
    spec_path = os.path.abspath(sys.argv[2])
    dst = os.path.abspath(sys.argv[3])
    if not os.path.isfile(src):
        print("输入文件不存在:", src)
        return 2
    if not os.path.isfile(spec_path):
        print("样式配置不存在:", spec_path)
        return 2

    spec = read_spec(spec_path)
    note_positions = []
    if len(sys.argv) >= 5 and os.path.isfile(sys.argv[4]):
        note_positions = load_note_positions(sys.argv[4])
    work = tempfile.mkdtemp(prefix="sw-polish-")
    mid_dxf = os.path.join(work, "mid.dxf")
    out_dxf = os.path.join(work, "out.dxf")
    try:
        convert(src, mid_dxf, find_tool("dwg2dxf"))
        doc = ezdxf.readfile(mid_dxf)
        stats = polish(doc, spec, note_positions)
        # LibreDWG 的 dwg2dxf 输出 UTF-8 DXF（SW 导出的 R2010 版本即 AC1024），dxf2dwg 也按 UTF-8 解析。
        # 两个关键点：
        # 1) saveas 必须显式 encoding="utf-8"：ezdxf 默认按 $DWGCODEPAGE(ANSI_936) 用 GBK 落盘，
        #    dxf2dwg 再按 UTF-8 读取/转码，导致中文全部二次编码成乱码（同时候选 DXF 与 DWG 编码错配）；
        # 2) 不要降级成 AC1018：AC1018 经 dxf2dwg 生成的 DWG 中图层引用的 LTYPE 句柄失效
        #    （AutoCAD 读回“对象已被永久删除”），中心线/图框等 ByLayer 实体不显示；保留 AC1024 则
        #    中文、图层线型、图层线宽均可在 AutoCAD 中正常读回。
        target_version = "AC1024"
        try:
            if doc.dxfversion != target_version:
                doc.dxfversion = target_version
        except Exception:
            pass
        doc.saveas(out_dxf, encoding="utf-8")
        patch_table_style_file(out_dxf, spec, stats)
        out_dwg = os.path.join(work, "out.dwg")
        try:
            converter = convert_dxf_to_dwg(out_dxf, out_dwg)
        except Exception as exc:
            # 本机 LibreDWG dxf2dwg 对 AC1024 会崩溃；AutoCAD 不可用时降级 AC1018 保底出图。
            print("AC1024 转 DWG 失败，降级 AC1018 重试: %s" % exc)
            doc.dxfversion = "AC1018"
            doc.saveas(out_dxf, encoding="utf-8")
            patch_table_style_file(out_dxf, spec, stats)
            converter = convert_dxf_to_dwg(out_dxf, out_dwg) + "/AC1018"
        shutil.copyfile(out_dwg, dst)
        sheet = stats.get("sheet") or {}
        ts_counts = stats.get("template_styles") or {}
        print("样式后处理完成: 几何/符号归层 %d(剖面符号 %d, 引线→09 %d, 文本→11 %d), 遗留层合并 %d/清除 %d, "
              "图框外清理 %d, 实体颜色BYLAYER %d, "
              "字体样式 %d(%s, 保留SW %d, 回退 %d, 采用 %s), 图层线宽/颜色/线型 %d/%d/%d(+%d 新建), 实体线宽BYLAYER %d, 实体线型BYLAYER %d, "
              "标注样式 %d(字高 %s), 标注着色 %d, 数值去尾0 %d, 剖面线BYLAYER %d, 标注块字高 %d, 符号块字高 %d, "
              "字高度量换算 %d(%s), 居中文字校正 %d(锚点 %d, 回退 %d, 标签块 %d), "
              "模板样式(文字 %d/标注 %d/引线 %d/表格 %d/箭头块 %d), 比例系数(%s)=%s DIMSCALE=%g LTSCALE=%g"
              % (stats["regroup"], stats["regroup_hatch"], stats["leader_layer"], stats["text_layer"],
                 stats["legacy_moved"], stats["legacy_purged"],
                 stats["off_sheet_removed"], stats["entity_color"],
                 stats["font"], stats["font_mode"], stats["font_preserved"], stats["font_fallback"],
                 "/".join("%s×%d" % kv for kv in sorted(stats["font_used"].items())),
                 stats["layer_lw"], stats["layer_color"], stats["layer_linetype"], stats["layer_created"],
                 stats["entity_lw"], stats["linetype_bylayer"],
                 stats["dimstyle"], stats["dim_height"] if stats["dim_height"] is not None else "SW保留/%d缩放" % stats["dim_txt_scaled"], stats["dimcolor"],
                 stats["dimtext"], stats["hatch_color"],
                 stats["dim_text_height"], stats["symbol_text_height"],
                 stats["metric_adjusted"],
                 "/".join("%s×%s" % kv for kv in sorted(stats["metric_factors"].items())),
                 stats["recenter_note"] + stats["recenter_formula"] + stats["recenter_label"],
                 stats["recenter_note"], stats["recenter_formula"], stats["recenter_label"],
                 ts_counts.get("text", 0), ts_counts.get("dim", 0), ts_counts.get("leader", 0),
                 stats.get("template_tables", 0), ts_counts.get("arrow_block", 0),
                 stats.get("scale_source", "?"), ("%g" % stats.get("scale", 1.0)),
                 stats.get("scale", 1.0), stats.get("scale", 1.0)))
        print("公差框校准: 定位 %d, 字高 %d, 固定格子静态化 %d; 注释字高校准 %d" % (
            stats.get("tolerance_reposition", 0), stats.get("tolerance_height", 0),
            stats.get("tolerance_static", 0), stats.get("note_height_calibrated", 0)))
        if sheet:
            print("图幅识别: %s %s x%g -> 字母数字字高 %.2f 模型单位" % (
                sheet["paper"], sheet["orientation"], sheet["scale"], sheet["letter_model"]))
        print("DWG 转换器:", converter)
        print("输出:", dst)
        return 0
    except Exception as exc:
        print("样式后处理失败: %s" % exc)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
