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


def _block_geometry_bbox(block):
    """返回块内几何的包围盒 (minx, miny, maxx, maxy)，无法取得时返回 None。"""
    try:
        from ezdxf import bbox as _ez_bbox
        ext = _ez_bbox.extents(block)
        if ext.has_data:
            return (ext.extmin.x, ext.extmin.y, ext.extmax.x, ext.extmax.y)
    except Exception:
        pass
    xs, ys = [], []
    for ent in block:
        t = ent.dxftype()
        if t == "LINE":
            xs += [ent.dxf.start.x, ent.dxf.end.x]
            ys += [ent.dxf.start.y, ent.dxf.end.y]
        elif t == "LWPOLYLINE":
            for p in ent.get_points():
                xs.append(p[0]); ys.append(p[1])
        elif t == "POLYLINE":
            for v in ent.vertices:
                xs.append(v.dxf.location.x); ys.append(v.dxf.location.y)
        elif t in ("CIRCLE", "ARC"):
            c = ent.dxf.center
            r = ent.dxf.radius
            xs += [c.x - r, c.x + r]; ys += [c.y - r, c.y + r]
    if xs and ys:
        return (min(xs), min(ys), max(xs), max(ys))
    return None


def _symbol_center_offset(block, scale):
    """返回把符号块几何包围盒中心平移到插入点的偏移量（已乘以缩放）。"""
    bb = _block_geometry_bbox(block)
    if bb is None:
        cx = cy = 0.0
    else:
        cx = (bb[0] + bb[2]) / 2.0
        cy = (bb[1] + bb[3]) / 2.0
    return (-cx * scale, -cy * scale)


def _symbol_fit_scale(block, target_height):
    """按 GB/T 1182 符号与字同高：把符号块放进字高为 target_height 的方框。"""
    bb = _block_geometry_bbox(block)
    if bb is None:
        return 1.0
    w = bb[2] - bb[0]
    h = bb[3] - bb[1]
    if h > 1e-6:
        return target_height / h
    if w > 1e-6:
        return target_height / w
    return 1.0


# GB/T 131 长仿宋工程字（hyswlongfangsong.ttf）ASCII 字符推进宽/字高：
# 350/1000 em ÷ 0.699 cap × 0.8767 字体度量系数 ≈ 0.439 h（与 CAD 实际渲染一致）。
_ASCII_TEXT_ADVANCE = 0.4384


def _estimate_text_width(text, height):
    """估算 GB 工程字在给定字高下的文本宽度（模型单位），用于框格自适应宽度。"""
    if not text:
        return 0.0
    w = 0.0
    for ch in text:
        o = ord(ch)
        if ch == " ":
            w += 0.25 * height
        elif o < 128:
            w += _ASCII_TEXT_ADVANCE * height
        elif ch in "±×÷°φΦ":
            w += 0.6 * height
        else:
            w += 1.0 * height
    return w


def _build_gb_tolerance_block(doc, block_name, rows, text_height, text_style, top_y=0.0):
    """按 GB/T 1182 创建固定框格公差块（独立块、逐实例填充文字/符号）。"""
    symbol_blocks = {
        "b": "SW_SYMBOL_IGTOL_PERP",
        "c": "SW_SYMBOL_IGTOL_FLAT",
        "f": "SW_SYMBOL_IGTOL_STRAIGHT",
    }
    dim_line_attribs = {"layer": DIM_LAYER, "color": 0, "lineweight": BYLAYER}
    text_attribs_base = {"layer": DIM_LAYER, "color": 0}
    # GB/T 1182：框内文字左右留白取 0.5h（与上下各 0.5h 留白对称），
    # 满足“第二格/基准格宽度与内容相适应”且不显臃肿。
    cell_pad = 0.5
    try:
        block = doc.blocks.new(name=block_name)
    except Exception:
        return None

    # GB/T 1182：框格高 H=2h；第一格为 H×H 正方形；文字/字母/符号与字同高 h。
    row_height = 2.0 * text_height
    symbol_width = row_height
    pad = cell_pad * text_height

    for i, (code, value, datums) in enumerate(rows):
        y_top = top_y - row_height * i
        y_bottom = y_top - row_height
        value_txt_w = _estimate_text_width(value, text_height)
        value_width = max(row_height, value_txt_w + 2.0 * pad) if value else row_height
        datum_widths = [max(text_height * 0.9, _estimate_text_width(d, text_height) + 2.0 * pad)
                        for d in datums]
        width = symbol_width + value_width + sum(datum_widths)
        xs = [0.0, symbol_width, symbol_width + value_width]
        acc = symbol_width + value_width
        for dw in datum_widths:
            acc += dw
            xs.append(acc)
        for x in xs:
            block.add_line((x, y_top), (x, y_bottom), dxfattribs=dim_line_attribs)
        block.add_line((0.0, y_top), (width, y_top), dxfattribs=dim_line_attribs)
        block.add_line((0.0, y_bottom), (width, y_bottom), dxfattribs=dim_line_attribs)
        cell_cy = y_top - row_height * 0.5

        sym_name = symbol_blocks.get(code)
        sym_block = _find_block_case_insensitive(doc, sym_name) if sym_name else None
        if sym_block is not None:
            try:
                # GB/T 1182：符号高度与框内字高 h 相同（符号块按几何包围盒高度缩放到 h），
                # 再按包围盒中心对齐 2h×2h 正方形符号格中心。
                symbol_scale = _symbol_fit_scale(sym_block, text_height)
                symbol_offset_x, symbol_offset_y = _symbol_center_offset(sym_block, symbol_scale)
                block.add_blockref(
                    sym_block.name,
                    (symbol_width * 0.5 + symbol_offset_x,
                     cell_cy + symbol_offset_y),
                    dxfattribs={
                        "layer": DIM_LAYER, "color": 0,
                        "xscale": symbol_scale, "yscale": symbol_scale,
                        "zscale": symbol_scale,
                    },
                )
            except Exception:
                pass
        # 关键：TEXT 一旦设置 halign/valign，DXF 以 align_point(组码11) 定位，
        # 而这里只写 insert(组码10)，经 LibreDWG 往返后 align_point 丢失归零，
        # 导致所有行的文字重叠到原点（"B0.001" 叠字）。改为纯 insert 定位，
        # 手动按格子中心计算基线坐标，保证每行每格文字互不重叠且上下居中。
        def _centered_text(cell_x0, cell_w, s, txt_w):
            x = cell_x0 + (cell_w - txt_w) / 2.0
            # TEXT 默认左下基线：字高 h 的字形从基线向上 h，居中时基线=格中心-h/2。
            y = cell_cy - text_height * 0.5
            return x, y

        if value:
            x, y = _centered_text(symbol_width, value_width, value, value_txt_w)
            block.add_text(value, dxfattribs=dict(
                text_attribs_base,
                height=text_height, style=text_style or "Standard",
                insert=(x, y, 0.0)))
        cell_x0 = symbol_width + value_width
        for j, datum in enumerate(datums):
            dw = datum_widths[j]
            d_txt_w = _estimate_text_width(datum, text_height)
            x, y = _centered_text(cell_x0, dw, datum, d_txt_w)
            block.add_text(datum, dxfattribs=dict(
                text_attribs_base,
                height=text_height, style=text_style or "Standard",
                insert=(x, y, 0.0)))
            cell_x0 += dw
    return block


def staticize_tolerance_frames(doc, stats):
    """把原生 TOLERANCE 换成按 GB/T 1182 尺寸定义的静态块框。

    GB/T 1182-1996 9.2.3：框格高度 H = 2h（h 为框内文字/字母/符号字高）；
    第一格为正方形且宽度等于高度 H；第二格宽度与公差值内容长度相适应；
    第三格以后各格宽度与基准字母宽度相适应；框内符号与文字同高 h。
    每个公差框仍为独立块（SW_GTOL_FIX_<句柄>），逐实例单独填充文字，不改锚点。
    """
    tols = [e for e in list(doc.modelspace()) if e.dxftype() == "TOLERANCE"]
    if not tols:
        return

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
        block = _build_gb_tolerance_block(doc, block_name, rows, text_height,
                                          text_style or "Standard", top_y=0.0)
        if block is None:
            continue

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


def convert_legacy_gtol_blocks(doc, stats):
    """把 SW 导出的多行公差框原生块（如 SW_GTOL_0，非 TOLERANCE）也按 GB/T 1182 重建。

    SolidWorks 只在单行公差时输出 DXF TOLERANCE；多行叠放框会导出为 SW_GTOL_* 块，
    里面仍是旧的 35/55.863/35 固定尺寸与旧符号，此前会被遗漏。这里解析其行/值/基准，
    复用 GB/T 1182 固定框格生成新的 SW_GTOL_FIX_* 块，并保留旧块中不属于框格/文字的
    附加图元（内嵌引线等）到模型空间。
    """
    msp = doc.modelspace()
    targets = [e for e in list(msp) if e.dxftype() == "INSERT"
               and (e.dxf.name or "").upper().startswith("SW_GTOL_")
               and not (e.dxf.name or "").upper().startswith("SW_GTOL_FIX_")]
    if not targets:
        return
    for ins in targets:
        blk = _find_block_case_insensitive(doc, ins.dxf.name)
        if blk is None:
            continue
        try:
            entries = list(blk)
        except Exception:
            continue
        sym_rows = []
        for e in entries:
            if e.dxftype() != "INSERT":
                continue
            nm = (e.dxf.name or "").upper()
            code = "b" if "PERP" in nm else ("c" if "FLAT" in nm else ("f" if "STRAIGHT" in nm else ""))
            if code:
                sym_rows.append((float(e.dxf.insert.y), code))
        if not sym_rows:
            continue
        sym_rows.sort(key=lambda t: -t[0])
        ys = [y for y, _ in sym_rows]
        codes = [c for _, c in sym_rows]
        # 以框格水平边线作为行边界：MTEXT 是贴行顶排版的（比行中心高约 0.5h+），
        # 不能用符号插入点的中点作为分界，否则下一行文字会归到上一行。
        row_bounds = set()
        frame_xmax = max((max(float(e.dxf.start.x), float(e.dxf.end.x))
                          for e in entries if e.dxftype() == "LINE"
                          and min(float(e.dxf.start.x), float(e.dxf.end.x)) >= -1.0), default=0.0)
        for e in entries:
            if e.dxftype() != "LINE":
                continue
            s, en = e.dxf.start, e.dxf.end
            if (min(s.x, en.x) >= -1.0 and max(s.x, en.x) <= frame_xmax + 1.0
                    and abs(s.y - en.y) <= 1e-3):
                row_bounds.add(round(float(s.y), 4))
        row_bounds = sorted(row_bounds, reverse=True)
        if len(row_bounds) >= len(ys) + 1:
            bounds = row_bounds[:len(ys) + 1]
        else:
            bounds = [ys[0] + 0.5 * (abs(ys[0] - ys[1]) if len(ys) > 1 else 35.0)]
            for i in range(len(ys) - 1):
                bounds.append((ys[i] + ys[i + 1]) / 2.0 - 8.0)
            bounds.append(ys[-1] - 0.5 * (abs(ys[0] - ys[1]) if len(ys) > 1 else 35.0))
        rows_mt = [[] for _ in ys]
        for e in entries:
            if e.dxftype() not in ("MTEXT", "TEXT"):
                continue
            y = float(e.dxf.insert.y)
            idx = len(ys) - 1
            for k in range(len(ys)):
                if y <= bounds[k] and y > bounds[k + 1]:
                    idx = k
                    break
            rows_mt[idx].append(e)
        rows = []
        for idx, code in enumerate(codes):
            ents = sorted(rows_mt[idx], key=lambda t: float(t.dxf.insert.x))
            texts = []
            for e in ents:
                s = e.text if e.dxftype() == "MTEXT" else e.dxf.text
                s = (s or "").strip()
                if s:
                    texts.append(s)
            if not texts:
                continue
            rows.append((code, texts[0], texts[1:4]))
        if not rows:
            continue

        # 字高/字体与单行公差框静态化保持一致：优先沿用本次已生成的 GB 固定框所用
        # 字高/字体（保证多行框与其余公差框视觉一致），没有再取旧块/标注样式。
        text_height = 0.0
        text_style = ""
        ref_heights = []
        for b in doc.blocks:
            if not (b.name or "").startswith("SW_GTOL_FIX"):
                continue
            for e in b:
                if e.dxftype() == "TEXT":
                    try:
                        ref_heights.append(float(e.dxf.height))
                        text_style = e.dxf.get("style") or text_style
                    except Exception:
                        pass
        if ref_heights:
            ref_heights.sort()
            text_height = ref_heights[len(ref_heights) // 2]
        for e in entries:
            if e.dxftype() == "MTEXT":
                if text_height <= 0:
                    try:
                        text_height = max(text_height, float(e.dxf.char_height))
                    except Exception:
                        pass
                text_style = text_style or (e.dxf.get("style") or "")
        try:
            dimstyle = _find_symbol_by_name(doc.dimstyles, ins.dxf.get("dimstyle") or "Standard")
            if dimstyle is not None:
                h2 = float(dimstyle.dxf.get("dimtxt") or 0.0)
                if h2 > 0:
                    text_height = h2
                ts = (dimstyle.dxf.get("dimtxsty") or "").strip()
                if ts:
                    text_style = ts
        except Exception:
            pass
        if text_height <= 0:
            text_height = 15.34
        if text_style and _find_symbol_by_name(doc.styles, text_style) is None:
            text_style = "Standard"

        block_name = "SW_GTOL_FIX_" + re.sub(r"[^0-9A-Fa-f]", "", str(ins.dxf.handle))
        if _find_block_case_insensitive(doc, block_name) is not None:
            block_name += "_M"
            if _find_block_case_insensitive(doc, block_name) is not None:
                continue
        row_height = 2.0 * text_height
        # SW_GTOL_* 块基点在首行左侧中点（首行上下各 17.5）；新块同样把首行中心放在 y=0，
        # 保持插入点不变即保持框格位置不变。
        block = _build_gb_tolerance_block(doc, block_name, rows, text_height,
                                          text_style or "Standard", top_y=row_height * 0.5)
        if block is None:
            continue

        # 旧框边界必须从块内实际框格线（含顶/底横线）量取：符号插入点在行内偏心，
        # ys[0]+17.5 会低于框顶 17.5，导致顶行横线被当成“附加图元”复制成游离残线。
        frame_ys = []
        for e in entries:
            if e.dxftype() == "LINE":
                s, en = e.dxf.start, e.dxf.end
                if min(float(s.x), float(en.x)) >= -1.0 and max(float(s.x), float(en.x)) <= frame_xmax + 1.0:
                    frame_ys += [float(s.y), float(en.y)]
        old_row_h = abs(ys[0] - ys[1]) if len(ys) >= 2 else 35.0
        old_top = max(frame_ys) if frame_ys else ys[0] + old_row_h * 0.5
        old_bottom = min(frame_ys) if frame_ys else ys[-1] - old_row_h * 0.5
        extras = []
        for e in entries:
            t = e.dxftype()
            if t == "INSERT":
                nm = (e.dxf.name or "").upper()
                if "PERP" in nm or "FLAT" in nm or "STRAIGHT" in nm:
                    continue
            elif t in ("MTEXT", "TEXT"):
                continue
            elif t == "LINE":
                s, en = e.dxf.start, e.dxf.end
                if (min(s.x, en.x) >= -1.0 and min(s.y, en.y) >= old_bottom - 1.0
                        and max(s.y, en.y) <= old_top + 1.0):
                    continue  # 框格线由新按国标重建
            extras.append(e)

        old_handle = ins.dxf.handle
        old_insert = ins.dxf.insert
        old_rotation = ins.dxf.get("rotation", 0.0) or 0.0
        old_xscale = ins.dxf.get("xscale", 1.0) or 1.0
        old_yscale = ins.dxf.get("yscale", 1.0) or 1.0
        old_layer = ins.dxf.layer or DIM_LAYER
        mat = ins.matrix44()
        for e in extras:
            try:
                ec = e.copy()
                ec.transform(mat)
                if (ec.dxf.get("layer") or "0") == "0":
                    ec.dxf.layer = old_layer
                ec.dxf.color = 256
                msp.add_entity(ec)
            except Exception:
                pass
        try:
            msp.delete_entity(ins)
        except Exception:
            continue
        new_ent = msp.add_blockref(
            block_name, (old_insert.x, old_insert.y, old_insert.z if len(old_insert) > 2 else 0.0),
            dxfattribs={"layer": old_layer, "color": 256, "lineweight": BYLAYER,
                        "rotation": old_rotation, "xscale": old_xscale, "yscale": old_yscale})
        for leader in msp.query("LEADER"):
            if leader.dxf.get("annotation_handle") == old_handle:
                leader.dxf.annotation_handle = new_ent.dxf.handle
        stats["tolerance_static"] += 1
        stats["gtol_legacy_converted"] = stats.get("gtol_legacy_converted", 0) + 1

def normalize_roughness_symbols(doc, stats):
    """按 GB/T 131-2006 定义粗糙度符号块并保持每实例独立填充。

    标准尺寸（表 A.1，h 为字高）：
      - 短边高度 H1 = 1.4h；长边高度 H2(min) = 3h；两臂与表面成 60°；
      - 完整图形符号（去除材料）在短边高度处画水平横线连接两臂；
      - 线宽 d' = h/10（保持随 08标注层线宽，图层色黄色）。
    现有 SW_SFSYMBOL_* 为 SW 按旧尺寸生成的每实例块（短边 25、长边 50、比例 1:2），
    此处保留块名与块内文字（独立填充），将块内符号几何按当前字高重定义为标准
    60° 对勾（短臂高 1.4h、长臂高 3h），横线与数值文字相对位置同步平移，
    尖端仍锚在块原位（贴合被注表面），不改动外部引线/插入点。
    """
    import math as _math

    tol = 1e-2

    def _eq(p, q):
        return abs(p[0] - q[0]) <= tol and abs(p[1] - q[1]) <= tol

    def _rot(x, y, deg):
        if deg == 0:
            return (x, y)
        if deg == 90:
            return (-y, x)
        if deg == 180:
            return (-x, -y)
        if deg == -90:
            return (y, -x)
        a = _math.radians(deg)
        c, s = _math.cos(a), _math.sin(a)
        return (x * c - y * s, x * s + y * c)

    def _line_endpoints(e):
        s = e.dxf.start
        t = e.dxf.end
        return (float(s[0]), float(s[1])), (float(t[0]), float(t[1]))

    blocks = [b for b in doc.blocks if (b.name or "").upper().startswith("SW_SFSYMBOL")]
    if not blocks:
        return
    text_heights = []
    for b in blocks:
        for e in b:
            if e.dxftype() == "MTEXT":
                try:
                    text_heights.append(float(e.dxf.char_height))
                except Exception:
                    pass
    text_heights = sorted(v for v in text_heights if v > 0)
    default_h = text_heights[len(text_heights) // 2] if text_heights else 15.34
    tan60 = _math.tan(_math.radians(60.0))

    for block in blocks:
        lines = [e for e in block if e.dxftype() == "LINE"]
        circles = [e for e in block if e.dxftype() == "CIRCLE"]
        mtexts = [e for e in block if e.dxftype() == "MTEXT"]
        if len(lines) < 2:
            continue
        for ent in mtexts:
            try:
                h = float(ent.dxf.char_height)
            except Exception:
                h = default_h
            if h > 0:
                break
        else:
            h = default_h

        # 找两条共用顶点、长度比约 1:2、夹角约 60° 的“对勾”双臂线（长臂/短臂）。
        best_legs = None
        n = len(lines)
        for i in range(n):
            s1, e1 = _line_endpoints(lines[i])
            for j in range(i + 1, n):
                s2, e2 = _line_endpoints(lines[j])
                for a1, u1 in ((s1, e1), (e1, s1)):
                    for a2, u2 in ((s2, e2), (e2, s2)):
                        if not _eq(a1, a2):
                            continue
                        v1 = (u1[0] - a1[0], u1[1] - a1[1])
                        v2 = (u2[0] - a2[0], u2[1] - a2[1])
                        l1 = _math.hypot(*v1)
                        l2 = _math.hypot(*v2)
                        if l1 <= 1e-3 or l2 <= 1e-3:
                            continue
                        ratio = max(l1, l2) / min(l1, l2)
                        if not (1.7 <= ratio <= 2.3):
                            continue
                        ang = _math.degrees(_math.acos(max(-1.0, min(1.0, (v1[0] * v2[0] + v1[1] * v2[1]) / (l1 * l2)))))
                        if not (45.0 <= ang <= 75.0):
                            continue
                        score = abs(ratio - 2.0) + abs(ang - 60.0) / 30.0
                        if best_legs is None or score < best_legs[0]:
                            if l1 >= l2:
                                best_legs = (score, i, j, a1, u2, u1)  # short=j, long=i
                            else:
                                best_legs = (score, j, i, a1, u1, u2)
        if best_legs is None:
            continue
        _, idx_short, idx_long, apex, short_end, long_end = best_legs
        short_line = lines[idx_short]
        long_line = lines[idx_long]

        base_angle = _math.degrees(_math.atan2(short_end[1] - apex[1], short_end[0] - apex[0]))
        best_rot = None
        for rot in (0, 90, 180, -90):
            exp_angle = 120.0 + rot
            diff = abs((base_angle - exp_angle + 180.0) % 360.0 - 180.0)
            if best_rot is None or diff < best_rot[0]:
                best_rot = (diff, rot)
        rot = best_rot[1]

        # 横线（完整图形符号）：连接短臂端点与长臂等高点的线。
        bar_line = None
        bar_orig_mid = None
        for k, line in enumerate(lines):
            if k in (idx_short, idx_long):
                continue
            p, q = _line_endpoints(line)
            if _eq(p, short_end) or _eq(q, short_end):
                bar_line = line
                bar_orig_mid = ((p[0] + q[0]) / 2.0, (p[1] + q[1]) / 2.0)
                break

        h1 = 1.4 * h
        h2 = 3.0 * h
        sx = h1 / tan60
        lx = h2 / tan60
        # 块局部坐标系中相对尖端的标准 60° 对勾端点。
        new_short_rel = _rot(-sx, h1, rot)
        new_long_rel = _rot(lx, h2, rot)
        new_short_end = (apex[0] + new_short_rel[0], apex[1] + new_short_rel[1])
        new_long_end = (apex[0] + new_long_rel[0], apex[1] + new_long_rel[1])

        def _set_line(e, p, q):
            e.dxf.start = (round(p[0], 5), round(p[1], 5), 0.0)
            e.dxf.end = (round(q[0], 5), round(q[1], 5), 0.0)

        _set_line(short_line, apex, new_short_end)
        _set_line(long_line, apex, new_long_end)
        new_bar_mid = None
        if bar_line is not None:
            bar_a_rel = new_short_rel
            bar_b_rel = _rot(sx, h1, rot)
            bar_a = (apex[0] + bar_a_rel[0], apex[1] + bar_a_rel[1])
            bar_b = (apex[0] + bar_b_rel[0], apex[1] + bar_b_rel[1])
            _set_line(bar_line, bar_a, bar_b)
            new_bar_mid = ((bar_a[0] + bar_b[0]) / 2.0, (bar_a[1] + bar_b[1]) / 2.0)

        # “不去除材料”变体的小圆：按 SW 原比例（圆心距尖端 0.7H1、半径 0.35H1）
        # 随标准短边高度重算。
        unit_u = _rot(0.0, 1.0, rot)
        for c in circles:
            old_c = c.dxf.center
            if h > 0:
                c.dxf.center = (round(apex[0] + unit_u[0] * 0.7 * h1, 5),
                                round(apex[1] + unit_u[1] * 0.7 * h1, 5), 0.0)
                c.dxf.radius = round(0.35 * h1, 5)

        # 数值文字独立填充位置：随横线平移，保持 SW 原相对横线的间距与朝向。
        if new_bar_mid is not None and bar_orig_mid is not None:
            dx = new_bar_mid[0] - bar_orig_mid[0]
            dy = new_bar_mid[1] - bar_orig_mid[1]
            for ent in mtexts:
                ins = ent.dxf.insert
                ent.dxf.insert = (ins[0] + dx, ins[1] + dy, ins[2] if len(ins) > 2 else 0.0)
        stats["roughness_gb"] = stats.get("roughness_gb", 0) + 1


_SW_WRAPPER_PREFIXES = (
    "SW_NOTE", "SW_HATCH", "SW_CENTERMARKSYMBOL", "SW_DATUMTAG",
    "SW_DOWELSYMBOL", "SW_PROJECTIONARROW", "SW_BROKEN",
)


def explode_sw_wrapper_blocks(doc, stats):
    """炸开 SolidWorks 导出附带的包装块，让注释/剖面线/基准/中心线等恢复为可编辑原生实体。

    SW 原生 DWG 导出会把技术说明、标题栏标签、剖面线、中心标记、基准符号、投影箭头、
    断裂线等整体包成 SW_NOTE_*/SW_HATCH_*/SW_CENTERMARKSYMBOL_*/SW_DATUMTAG_* 等块，
    在 AutoCAD 中点击任何内容都是“块参照”、无法直接改字/改线。这里仅保留按国标定义的
    形位公差框（SW_GTOL_FIX_*）与粗糙度符号（SW_SFSYMBOL_*）块，其余包装块拆回原生实体；
    拆出实体的颜色/线型/线宽统一随层，图层与插入块所在层一致，保持国标图层配置生效。
    """
    msp = doc.modelspace()
    targets = []
    for e in list(msp):
        if e.dxftype() != "INSERT":
            continue
        nm = (e.dxf.name or "").upper()
        if any(nm.startswith(p) for p in _SW_WRAPPER_PREFIXES):
            targets.append(e)
    used_names = set()
    for ins in targets:
        blk = _find_block_case_insensitive(doc, ins.dxf.name)
        if blk is None:
            continue
        used_names.add(blk.name)
        try:
            produced = list(ins.virtual_entities())
        except Exception:
            continue
        ins_layer = ins.dxf.layer or "0"
        added = 0
        for ve in produced:
            try:
                lay = ve.dxf.get("layer") or "0"
                if lay == "0":
                    ve.dxf.layer = ins_layer
                ve.dxf.color = 256       # ByLayer
                ve.dxf.linetype = "BYLAYER"
                ve.dxf.lineweight = BYLAYER
                msp.add_entity(ve)
                added += 1
            except Exception:
                pass
        try:
            msp.delete_entity(ins)
        except Exception:
            continue
        stats["sw_wrapper_blocks"] = stats.get("sw_wrapper_blocks", 0) + 1
        stats["sw_wrapper_entities"] = stats.get("sw_wrapper_entities", 0) + added

    # 清理已无任何引用的 SW 包装块定义（含之前残留/已被移出图框的孤立定义）。
    for _pass in range(3):
        referenced = set()
        for blk in doc.blocks:
            try:
                for e in blk:
                    if e.dxftype() == "INSERT":
                        referenced.add((e.dxf.name or "").upper())
            except Exception:
                pass
        for layout in doc.layouts:
            try:
                for e in layout:
                    if e.dxftype() == "INSERT":
                        referenced.add((e.dxf.name or "").upper())
            except Exception:
                pass
        candidates = []
        for blk in list(doc.blocks):
            nm = blk.name or ""
            up = nm.upper()
            if not up.startswith(_SW_WRAPPER_PREFIXES):
                continue
            if blk.is_any_layout:
                continue
            if up not in referenced:
                candidates.append(nm)
        if not candidates:
            break
        removed = 0
        for nm in candidates:
            try:
                doc.blocks.delete_block(nm, safe=True)
                removed += 1
            except Exception:
                pass
        if not removed:
            break


def fix_leader_render_color(doc, stats):
    """让 LEADER 引线的渲染颜色跟随标注图层（08标注层=绿），而不是标注样式的 DIMCLRD。

    AutoCAD 中旧式 LEADER 的引线与箭头颜色由所属标注样式的 DIMCLRD 决定，实体自身
    颜色/图层颜色都不起作用；08标注层与尺寸线同为绿色，因此把引线统一放到
    08标注层，并为被引线引用的标注样式克隆一个 *_LDR 样式把 dimclrd/dimclre/
    dimclrt 改为 ByLayer(256)，尺寸样式仍保持文字固定黄(2)、线随层绿(256)。
    """
    leaders = []
    for space in layout_spaces(doc):
        for e in space:
            if e.dxftype() == "LEADER":
                leaders.append(e)
    if not leaders:
        return
    clone_map = {}
    changed = 0
    for ld in leaders:
        try:
            ld.dxf.layer = DIM_LAYER
            ld.dxf.color = 256  # ByLayer
        except Exception:
            pass
        src_name = (ld.dxf.get("dimstyle") or "").strip()
        src = _find_symbol_by_name(doc.dimstyles, src_name) if src_name else None
        if src is None:
            cur = (doc.header.get("$DIMSTYLE") or "").strip()
            src = _find_symbol_by_name(doc.dimstyles, cur)
        if src is None:
            continue
        key = src.dxf.name
        clone_name = clone_map.get(key)
        if not clone_name:
            clone_name = key + "_LDR"
            existing = _find_symbol_by_name(doc.dimstyles, clone_name)
            if existing is None:
                attrs = {}
                for k, v in src.dxf.all_existing_dxf_attribs().items():
                    if k in ("handle", "owner", "name"):
                        continue
                    attrs[k] = v
                attrs["dimclrd"] = 256
                attrs["dimclre"] = 256
                attrs["dimclrt"] = 256
                try:
                    existing = doc.dimstyles.new(clone_name, dxfattribs=attrs)
                except Exception:
                    existing = None
            if existing is not None:
                for k, v in (("dimclrd", 256), ("dimclre", 256), ("dimclrt", 256)):
                    try:
                        existing.dxf.set(k, v)
                    except Exception:
                        pass
            clone_map[key] = clone_name
        try:
            ld.dxf.dimstyle = clone_name
            changed += 1
        except Exception:
            pass
    stats["leader_color_style"] = changed


def regroup_leader_parts(doc, stats):
    """把 08标注层上的引线 LINE/SOLID 组合保持为随层(ByLayer)绿色标注线。

    SW 导出时常把引线拆成 SOLID(箭头)+LINE(折线)，或把 LEADER 的直线段单独作为 LINE
    导出；标注图层 08标注层 的图层色为绿色，尺寸线/引线/公差框连接线统一随层为绿色，
    标注文字另由固定黄色控制。这里把组合内实体颜色清为 ByLayer，避免 SW 遗留显式色。
    """
    msp = doc.modelspace()
    lverts = []
    for space in layout_spaces(doc):
        for e in space:
            if e.dxftype() == "LEADER":
                try:
                    lverts.extend(list(e.vertices))
                except Exception:
                    pass
    items = [e for e in msp if e.dxf.layer in (DIM_LAYER, LEADER_LAYER) and e.dxftype() in ("LINE", "SOLID")]
    if not items:
        return
    frame_boxes = []
    try:
        from ezdxf import bbox as _bbox
        for ins in msp.query("INSERT"):
            if ins.dxf.layer != DIM_LAYER or "GTOL" not in str(ins.dxf.get("name") or "").upper():
                continue
            try:
                ext = _bbox.extents([ins])
                frame_boxes.append((ext.extmin.x, ext.extmin.y, ext.extmax.x, ext.extmax.y))
            except Exception:
                pass
    except Exception:
        pass

    def near_frame(pt, tol=60.0):
        px, py = float(pt[0]), float(pt[1])
        for (x0, y0, x1, y1) in frame_boxes:
            dx = max(x0 - px, 0.0, px - x1)
            dy = max(y0 - py, 0.0, py - y1)
            if math.hypot(dx, dy) <= tol:
                return True
        return False

    def pts(e):
        if e.dxftype() == "LINE":
            return [e.dxf.start, e.dxf.end]
        out = []
        for k in ("vtx0", "vtx1", "vtx2", "vtx3"):
            p = e.dxf.get(k)
            if p is not None:
                out.append(p)
        return out

    def close(p, q, tol=1.0):
        return abs(float(p[0]) - float(q[0])) <= tol and abs(float(p[1]) - float(q[1])) <= tol

    def on_seg(p, a, b, eps=0.6):
        ax, ay = float(a[0]), float(a[1])
        bx, by = float(b[0]), float(b[1])
        px, py = float(p[0]), float(p[1])
        dx, dy = bx - ax, by - ay
        l2 = dx * dx + dy * dy
        if l2 <= 1e-12:
            return abs(px - ax) <= eps and abs(py - ay) <= eps
        t = ((px - ax) * dx + (py - ay) * dy) / l2
        if t < -0.02 or t > 1.02:
            return False
        return abs(px - (ax + t * dx)) <= eps and abs(py - (ay + t * dy)) <= eps

    parent = list(range(len(items)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    ptlist = [pts(e) for e in items]
    for i in range(len(items)):
        for j in range(i + 1, len(items)):
            if any(close(a, b) for a in ptlist[i] for b in ptlist[j]):
                ri, rj = find(i), find(j)
                if ri != rj:
                    parent[ri] = rj
    groups = {}
    for i in range(len(items)):
        groups.setdefault(find(i), []).append(items[i])
    moved = 0
    for grp in groups.values():
        has_line = any(e.dxftype() == "LINE" for e in grp)
        has_solid = any(e.dxftype() == "SOLID" for e in grp)
        if not has_line:
            continue
        touch_leader = False
        for e in grp:
            if e.dxftype() != "LINE":
                continue
            s, en = e.dxf.start, e.dxf.end
            for v in lverts:
                if on_seg(v, s, en):
                    touch_leader = True
                    break
            if touch_leader:
                break
        if touch_leader or has_solid:
            grp_pts = [p for e in grp for p in pts(e)]
            is_dim_grp = any(e.dxf.layer == DIM_LAYER for e in grp)
            # 09参考引线层上的参考标注（如 K/P 向视图箭头）保持不变；只有与公差框相连的
            # 连接线组合并入 08标注层，与尺寸线同层同色（绿）。
            if is_dim_grp or any(near_frame(p) for p in grp_pts):
                for e in grp:
                    e.dxf.layer = DIM_LAYER
                    e.dxf.color = 256  # ByLayer（随 08标注层绿色）
                    moved += 1
    stats["leader_parts_moved"] = moved


def apply_annotation_text_color(doc, spec, stats):
    """标注文字统一为黄色（固定色），线条随图层；覆盖公差框/粗糙度/基准/引线标注文字。"""
    dim_cfg = spec.get("dim") or {}
    tc = as_int(dim_cfg.get("text_color", 2), 2)
    targets = (DIM_LAYER, LEADER_LAYER)
    changed = 0
    spaces = list(layout_spaces(doc))
    for block in doc.blocks:
        if block.name.startswith("*"):
            continue
        spaces.append(block)
    for sp in spaces:
        for e in sp:
            if e.dxftype() not in ("TEXT", "MTEXT"):
                continue
            try:
                if (e.dxf.get("layer") or "") not in targets:
                    continue
                if e.dxf.get("color") != tc:
                    e.dxf.color = tc
                    changed += 1
            except Exception:
                pass
    stats["annotation_text_color"] = changed


def dedupe_annotation_entities(doc, stats):
    """删除模型空间内完全重复的线/箭头/文字实体（SW 包装块拆分残留的重复副本）。"""
    msp = doc.modelspace()
    seen = set()
    removed = 0

    def rp(p):
        return (round(float(p[0]), 2), round(float(p[1]), 2))

    for e in list(msp):
        t = e.dxftype()
        try:
            layer = e.dxf.get("layer")
            # 只清理标注/引线层上的重复副本；轮廓、中心线等其它层允许重叠图线。
            if layer not in (DIM_LAYER, LEADER_LAYER):
                continue
            col = e.dxf.get("color")
            lt = e.dxf.get("linetype")
            if t == "LINE":
                sig = (t, layer, col, lt, rp(e.dxf.start), rp(e.dxf.end))
            elif t == "SOLID":
                pts = tuple(rp(getattr(e.dxf, "vtx%d" % i)) for i in range(4) if e.dxf.get("vtx%d" % i) is not None)
                sig = (t, layer, col, lt, pts)
            elif t == "CIRCLE":
                sig = (t, layer, col, lt, rp(e.dxf.center), round(float(e.dxf.radius), 2))
            elif t == "ARC":
                sig = (t, layer, col, lt, rp(e.dxf.center), round(float(e.dxf.radius), 2),
                       round(float(e.dxf.get("start_angle", 0)), 2), round(float(e.dxf.get("end_angle", 0)), 2))
            elif t == "TEXT":
                sig = (t, layer, col, lt, str(e.dxf.get("text", "")), rp(e.dxf.insert),
                       round(float(e.dxf.get("height", 0)), 2), e.dxf.get("style"))
            elif t == "MTEXT":
                sig = (t, layer, col, lt, str(e.text), rp(e.dxf.insert),
                       round(float(e.dxf.get("char_height", 0)), 2), e.dxf.get("style"))
            else:
                continue
        except Exception:
            continue
        if sig in seen:
            try:
                msp.delete_entity(e)
                removed += 1
            except Exception:
                pass
        else:
            seen.add(sig)
    stats["dup_removed"] = removed


def fit_tolerance_leaders(doc, stats):
    """修正公差框连接线：贴合框边（消除缝隙/压入框内）并修剪拐点过冲。"""
    from ezdxf import bbox

    msp = doc.modelspace()
    # 公差框实际边线（WCS）：多行阶梯框各行宽度不同，必须用块内边线而非外接矩形；
    # 否则位于窄行高度的连接线会被吸到宽行的外接边（如 11E 下宽上窄，13A 停在宽行右边线上方留缝）。
    frame_segs = []  # (x0, y0, x1, y1)
    for ins in msp.query("INSERT"):
        if ins.dxf.layer != DIM_LAYER:
            continue
        if "GTOL" not in str(ins.dxf.get("name") or "").upper():
            continue
        try:
            blk = doc.blocks.get(ins.dxf.name)
            mat = ins.matrix44()
        except Exception:
            continue
        if blk is None:
            continue
        for b in blk:
            bt = b.dxftype()
            if bt == "LINE":
                try:
                    a = mat.transform((float(b.dxf.start.x), float(b.dxf.start.y), 0.0))
                    c = mat.transform((float(b.dxf.end.x), float(b.dxf.end.y), 0.0))
                except Exception:
                    continue
                frame_segs.append((float(a.x), float(a.y), float(c.x), float(c.y)))
            elif bt == "LWPOLYLINE":
                try:
                    vs = [mat.transform((float(p[0]), float(p[1]), 0.0)) for p in b.get_points()]
                except Exception:
                    continue
                for k in range(len(vs) - 1):
                    frame_segs.append((float(vs[k].x), float(vs[k].y), float(vs[k + 1].x), float(vs[k + 1].y)))
                if getattr(b, "closed", False) and len(vs) > 2:
                    frame_segs.append((float(vs[-1].x), float(vs[-1].y), float(vs[0].x), float(vs[0].y)))
    if not frame_segs:
        stats["tolerance_leaders_fitted"] = 0
        return

    lines = [e for e in msp if e.dxftype() == "LINE" and e.dxf.layer in (DIM_LAYER, LEADER_LAYER)]
    leaders = [e for e in msp if e.dxftype() == "LEADER" and e.dxf.layer in (DIM_LAYER, LEADER_LAYER)]
    solids = [e for e in msp if e.dxftype() == "SOLID" and e.dxf.layer in (DIM_LAYER, LEADER_LAYER)]
    if not lines:
        stats["tolerance_leaders_fitted"] = 0
        return

    def lpts(e):
        if e.dxftype() == "LINE":
            return [(float(e.dxf.start.x), float(e.dxf.start.y)), (float(e.dxf.end.x), float(e.dxf.end.y))]
        if e.dxftype() == "LEADER":
            return [(float(p[0]), float(p[1])) for p in e.vertices]
        if e.dxftype() == "SOLID":
            return [(float(e.dxf.vtx0.x), float(e.dxf.vtx0.y))]
        return []

    def close(a, b, tol=1.0):
        return abs(a[0] - b[0]) <= tol and abs(a[1] - b[1]) <= tol

    def on_seg(p, a, b, eps=0.6):
        dx, dy = b[0] - a[0], b[1] - a[1]
        l2 = dx * dx + dy * dy
        if l2 < 1e-12:
            return close(p, a, eps)
        t = ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / l2
        if t < -0.01 or t > 1.01:
            return False
        return abs(p[0] - (a[0] + t * dx)) <= eps and abs(p[1] - (a[1] + t * dy)) <= eps

    # 连通分组（LINE/LEADER/SOLID）
    pool = lines + leaders + solids
    n = len(pool)
    parent = list(range(n))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    def union(i, j):
        ri, rj = find(i), find(j)
        if ri != rj:
            parent[ri] = rj

    for i in range(n):
        pi = lpts(pool[i])
        if not pi:
            continue
        for j in range(i + 1, n):
            pj = lpts(pool[j])
            if not pj:
                continue
            linked = any(close(a, b) for a in pi for b in pj)
            if not linked:
                # 端点落在对方线段上（拐点/丁字接头）
                for a in pi:
                    if pool[j].dxftype() == "LINE" and on_seg(a, pj[0], pj[1]):
                        linked = True
                        break
                if not linked and pool[i].dxftype() == "LINE":
                    for b in pj:
                        if on_seg(b, pi[0], pi[1]):
                            linked = True
                            break
            if linked:
                union(i, j)
    has_marker = {}
    for i, e in enumerate(pool):
        r = find(i)
        if e.dxftype() in ("LEADER", "SOLID"):
            has_marker[r] = True
    connector_ids = set()
    for i, e in enumerate(pool):
        if e.dxftype() == "LINE" and has_marker.get(find(i)):
            connector_ids.add(e.dxf.handle)
    if not connector_ids:
        stats["tolerance_leaders_fitted"] = 0
        return

    conn_lines = [e for e in lines if e.dxf.handle in connector_ids]
    conn_comps = set(find(i) for i, e in enumerate(pool)
                     if e.dxftype() == "LINE" and e.dxf.handle in connector_ids)
    segs_other = []  # (entity handle, a, b) 其它连接线/引线折线
    for e in conn_lines:
        segs_other.append((e.dxf.handle, (float(e.dxf.start.x), float(e.dxf.start.y)),
                           (float(e.dxf.end.x), float(e.dxf.end.y))))
    for i, e in enumerate(pool):
        if e.dxftype() == "LEADER" and find(i) in conn_comps:
            vs = lpts(e)
            for k in range(len(vs) - 1):
                segs_other.append((e.dxf.handle, vs[k], vs[k + 1]))

    # 其它 08 层块（粗糙度符号等）的几何范围：LEADER/连接线端点落在这些块边线上视为接头
    other_boxes = []
    for ins in msp.query("INSERT"):
        if ins.dxf.layer != DIM_LAYER:
            continue
        if "GTOL" in str(ins.dxf.get("name") or "").upper():
            continue
        try:
            ext = bbox.extents([ins])
            other_boxes.append((float(ext.extmin.x), float(ext.extmin.y), float(ext.extmax.x), float(ext.extmax.y)))
        except Exception:
            pass

    def on_box_edge(p, box, eps=0.8):
        x0, y0, x1, y1 = box
        x, y = p
        if not (x0 - eps <= x <= x1 + eps and y0 - eps <= y <= y1 + eps):
            return False
        return min(abs(x - x0), abs(x - x1), abs(y - y0), abs(y - y1)) <= eps

    def snap_to_frame(p, q):
        """沿 p->q 方向把自由端点 p 的垂直投影投到相邻公差框边缘（<=60，保持水平/竖直）。

        只匹配端点高度/宽度范围内的实际边线段（阶梯框窄行边线），不取整块外接矩形。
        """
        px, py = float(p[0]), float(p[1])
        qx, qy = float(q[0]), float(q[1])
        dx, dy = abs(qx - px), abs(qy - py)
        best = None
        for (x0, y0, x1, y1) in frame_segs:
            if dx >= dy:
                # 水平引线：只匹配竖边，且该竖边在 py 高度范围内
                if abs(x1 - x0) > 0.05:
                    continue
                lo, hi = (y0, y1) if y0 <= y1 else (y1, y0)
                if not (lo - 1.5 <= py <= hi + 1.5):
                    continue
                sx = x0
                if qx > sx + 0.05:
                    if not (sx - 5.0 <= px <= sx + 60.0):
                        continue
                elif qx < sx - 0.05:
                    if not (sx - 60.0 <= px <= sx + 5.0):
                        continue
                else:
                    continue
                d = abs(px - sx)
                if best is None or d < best[0]:
                    best = (d, sx, py)
            else:
                # 竖直引线：只匹配横边，且该横边在 px 宽度范围内
                if abs(y1 - y0) > 0.05:
                    continue
                lo, hi = (x0, x1) if x0 <= x1 else (x1, x0)
                if not (lo - 1.5 <= px <= hi + 1.5):
                    continue
                sy = y0
                if qy > sy + 0.05:
                    if not (sy - 5.0 <= py <= sy + 60.0):
                        continue
                elif qy < sy - 0.05:
                    if not (sy - 60.0 <= py <= sy + 5.0):
                        continue
                else:
                    continue
                d = abs(py - sy)
                if best is None or d < best[0]:
                    best = (d, px, sy)
        return best

    trimmed = 0
    fitted = 0
    for e in conn_lines:
        p0 = [float(e.dxf.start.x), float(e.dxf.start.y)]
        p1 = [float(e.dxf.end.x), float(e.dxf.end.y)]
        pts = [p0, p1]
        # 标记拐点（与其它连接线/引线端点相接的端点），这些端点不能再吸附到公差框，否则会拉断折线。
        joints = [False, False]
        for idx in (0, 1):
            p = pts[idx]
            for h, a, b in segs_other:
                if h == e.dxf.handle:
                    continue
                if close(p, a, 1.0) or close(p, b, 1.0):
                    joints[idx] = True
                    break
        # 1) 修剪拐点过冲：端点在其它连接线上有交点且越过交点不超过 15
        for idx in (0, 1):
            p = pts[idx]
            q = pts[1 - idx]
            best = None
            for h, a, b in segs_other:
                if h == e.dxf.handle:
                    continue
                rx, ry = q[0] - p[0], q[1] - p[1]
                sx, sy = b[0] - a[0], b[1] - a[1]
                den = rx * sy - ry * sx
                if abs(den) < 1e-9:
                    continue
                t = ((a[0] - p[0]) * sy - (a[1] - p[1]) * sx) / den
                u = ((a[0] - p[0]) * ry - (a[1] - p[1]) * rx) / den
                if -0.005 <= t <= 1.005 and -0.02 <= u <= 1.02:
                    ix, iy = p[0] + t * rx, p[1] + t * ry
                    dist = math.hypot(ix - p[0], iy - p[1])
                    if 0.2 <= dist <= 15.0 and 0.02 <= t <= 0.98:
                        if best is None or dist < best[0]:
                            best = (dist, ix, iy)
            if best is not None:
                p[0], p[1] = best[1], best[2]
                trimmed += 1
        # 2) 贴合公差框边缘：仅对自由端点，缝隙/嵌入 <=60 时投到框边
        for idx in (0, 1):
            if joints[idx]:
                continue
            p = pts[idx]
            q = pts[1 - idx]
            best = snap_to_frame(p, q)
            if best is not None and best[0] > 1e-4:
                p[0], p[1] = best[1], best[2]
                fitted += 1
        try:
            e.dxf.start = (pts[0][0], pts[0][1], 0.0)
            e.dxf.end = (pts[1][0], pts[1][1], 0.0)
        except Exception:
            pass

    # 3) 公差框连接引线（LEADER）端点吸附：SW 导出的两点 LEADER 端头常停在框外几十单位
    #    （例如 handle 2259 左端距框 34.8 单位），与连接线一样把自由端点投到框边；接头不动。
    def _ldr_joint(p, self_handle):
        for e2 in pool:
            if e2.dxf.handle == self_handle:
                continue
            t2 = e2.dxftype()
            if t2 == "LINE":
                a2 = (float(e2.dxf.start.x), float(e2.dxf.start.y))
                b2 = (float(e2.dxf.end.x), float(e2.dxf.end.y))
                if close(p, a2, 1.0) or close(p, b2, 1.0) or on_seg(p, a2, b2, eps=0.8):
                    return True
            elif t2 == "LEADER":
                vs2 = lpts(e2)
                for k in range(len(vs2) - 1):
                    if on_seg(p, vs2[k], vs2[k + 1], eps=0.9):
                        return True
            elif t2 == "SOLID":
                for k in ("vtx0", "vtx1", "vtx2"):
                    vv = e2.dxf.get(k)
                    if vv is not None and close(p, (float(vv[0]), float(vv[1])), 1.0):
                        return True
        for bx in other_boxes:
            if on_box_edge(p, bx):
                return True
        return False

    leader_fitted = 0
    for e in leaders:
        try:
            verts = [(float(p[0]), float(p[1])) for p in e.vertices]
        except Exception:
            continue
        if len(verts) < 2:
            continue
        changed = False
        for idx, v in enumerate(verts):
            p = [v[0], v[1]]
            if _ldr_joint(p, e.dxf.handle):
                continue
            q = verts[idx - 1] if idx > 0 else verts[idx + 1]
            best = snap_to_frame(p, q)
            if best is not None and best[0] > 1e-4:
                verts[idx] = (best[1], best[2])
                changed = True
                leader_fitted += 1
        if changed:
            try:
                e.set_vertices([(x, y, 0.0) for x, y in verts])
            except Exception:
                pass
    stats["tolerance_leaders_fitted"] = fitted + leader_fitted
    stats["tolerance_leaders_trimmed"] = trimmed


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
            # 固定文字色（黄），尺寸线/箭头/尺寸界线随 08标注层（绿）。
            attrs["dimclrt"] = text_color
            attrs["dimclrd"] = 256
            attrs["dimclre"] = 256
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


def patch_dimstyle_text_fields(dxf_path, spec, stats):
    """ezdxf 保存 DXF 时不写出 DIMSTYLE 的 DIMPOST(3)/DIMAPOST(4) 字段；
    按模板值补写原始标签，确保 AM_GB 等样式的单位后缀与模板完全一致。"""
    template = spec.get("template_styles") or {}
    defs = template.get("dim_styles") or []
    wanted = {}
    for ds in defs:
        name = str(ds.get("name") or "").strip()
        dp = ds.get("dimpost")
        dap = ds.get("dimapost")
        dp = dp if isinstance(dp, str) else ""
        dap = dap if isinstance(dap, str) else ""
        if name and (dp or dap):
            wanted[name.lower()] = (dp, dap)
    if not wanted:
        stats["dimstyle_text_fields"] = 0
        return 0
    with open(dxf_path, "r", encoding="utf-8", errors="surrogateescape") as fh:
        lines = fh.read().splitlines()
    out = []
    i = 0
    changed = 0
    n = len(lines)
    in_dimtable = False
    while i < n:
        if (i + 3 < n and lines[i].strip() == "0" and lines[i + 1].strip() == "TABLE"
                and lines[i + 2].strip() == "2" and lines[i + 3].strip() == "DIMSTYLE"):
            in_dimtable = True
        if in_dimtable and i + 1 < n and lines[i].strip() == "0" and lines[i + 1].strip() == "ENDTAB":
            in_dimtable = False
        if (in_dimtable and i + 1 < n and lines[i].strip() == "0"
                and lines[i + 1].strip() == "DIMSTYLE"):
            j = i + 2
            while j + 1 < n and lines[j].strip() != "0":
                j += 2
            rec = lines[i:j]
            name = ""
            for k in range(0, len(rec) - 1, 2):
                if rec[k].strip() == "2":
                    name = rec[k + 1].strip()
                    break
            if name.lower() in wanted:
                dp, dap = wanted[name.lower()]
                newrec = []
                for k in range(0, len(rec) - 1, 2):
                    if rec[k].strip() in ("3", "4"):
                        continue
                    newrec.extend([rec[k], rec[k + 1]])
                if dp:
                    newrec.extend(["  3", dp])
                if dap:
                    newrec.extend(["  4", dap])
                out.extend(newrec)
                changed += 1
            else:
                out.extend(rec)
            i = j
            continue
        out.append(lines[i])
        i += 1
    if changed:
        with open(dxf_path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write("\n".join(out) + "\n")
    stats["dimstyle_text_fields"] = changed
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


# 尺寸标注中承载“测量语义”的字段：每个 SW 样式可能有自己的比例/公差/后缀，
# 统一外观时不能覆盖，否则数值或公差会改变。
_SW_STYLE_SEMANTIC_KEYS = (
    "dimlfac", "dimtol", "dimlim", "dimtp", "dimtm", "dimtdec", "dimtolj",
    "dimalt", "dimaltf", "dimaltd", "dimaltu", "dimaltrnd", "dimaltz",
    "dimalttz", "dimalttd", "dimpost", "dimapost", "dimaunit", "dimarcsym",
)


def sync_dimstyles_to_sheet_scale(doc, spec, factor, stats):
    """统一 SW 原生 SLDDIMSTYLE* 的外观到模板默认标注样式（如“线性标注”）。

    背景：SW 导出的 SLDDIMSTYLE* 把模型高度/箭头等直接写成模型值（dimscale=1），
    旧逻辑只把 dimtxt 除以比例并设 dimscale=factor，其他长度（dimasz=20.4、
    dimgap=4.375 等）被 dimscale 二次放大，编辑尺寸触发重生成后箭头变成巨块、
    文字与尺寸线间距失控。这里把视觉相关字段整体对齐到模板默认样式（已应用
    dimscale/dimtxt/dimdsep/颜色/文字样式等覆盖），同时保留各 SW 样式的测量
    语义字段（dimlfac、公差、前后缀等），使已有标注与新建默认标注外观一致。
    """
    template = spec.get("template_styles") or {}
    active_name = ""
    if isinstance(template, dict):
        active_name = str(template.get("default_dim_style") or "").strip()
    if not active_name:
        active_name = "线性标注"
    target = _find_symbol_by_name(doc.dimstyles, active_name)
    if target is None:
        stats["dimstyle_normalized"] = 0
        stats["dimstyle_normalize_style"] = ""
        return 0
    target_attrs = {}
    for key, value in target.dxf.all_existing_dxf_attribs().items():
        if key in ("handle", "owner", "name") or key in _SW_STYLE_SEMANTIC_KEYS:
            continue
        target_attrs[key] = value
    dim = spec.get("dim", {}) or {}
    prefix = dim.get("style_prefix") or "SLDDIMSTYLE"
    normalized = 0
    for style in doc.dimstyles:
        name = style.dxf.name
        if not name.startswith(prefix):
            continue
        if name.upper().endswith("_LDR"):
            # 引线样式可能单独控制箭头比例，不作为普通尺寸重生成处理。
            continue
        preserved = {}
        for key in _SW_STYLE_SEMANTIC_KEYS:
            try:
                if style.dxf.hasattr(key):
                    preserved[key] = style.dxf.get(key)
            except Exception:
                pass
        try:
            for key, value in target_attrs.items():
                if key == "dimscale" and factor and factor > 0:
                    value = float(factor)
                if isinstance(value, float):
                    value = round(value, 10)
                style.dxf.set(key, value)
            for key, value in preserved.items():
                style.dxf.set(key, value)
            normalized += 1
        except Exception:
            pass
    stats["dimstyle_normalized"] = normalized
    stats["dimstyle_normalize_style"] = target.dxf.name
    stats["dimscale_synced"] = normalized
    return normalized


# 标注样式字段 -> DXF 头变量（AutoCAD 当前标注变量/新建标注默认值）。
# 默认线性标注与模板中其他标注样式的“当前值”必须以模板默认样式（线性标注）最终参数为准，
# 否则 SW/旧版后处理残留在头里的覆盖值（如 $DIMGAP=7.62、$DIMEXE=10、$DIMCLRD=0）
# 会让新建默认标注与模板样式不一致。
_STYLE_TO_HEADER_DIM_VARS = {
    "dimscale": "$DIMSCALE", "dimasz": "$DIMASZ", "dimexo": "$DIMEXO", "dimdli": "$DIMDLI",
    "dimexe": "$DIMEXE", "dimrnd": "$DIMRND", "dimdle": "$DIMDLE", "dimtp": "$DIMTP",
    "dimtm": "$DIMTM", "dimtxt": "$DIMTXT", "dimcen": "$DIMCEN", "dimtsz": "$DIMTSZ",
    "dimaltf": "$DIMALTF", "dimlfac": "$DIMLFAC", "dimtvp": "$DIMTVP", "dimtfac": "$DIMTFAC",
    "dimgap": "$DIMGAP", "dimaltrnd": "$DIMALTRND", "dimtol": "$DIMTOL", "dimlim": "$DIMLIM",
    "dimtih": "$DIMTIH", "dimtoh": "$DIMTOH", "dimse1": "$DIMSE1", "dimse2": "$DIMSE2",
    "dimtad": "$DIMTAD", "dimzin": "$DIMZIN", "dimazin": "$DIMAZIN", "dimalt": "$DIMALT",
    "dimaltd": "$DIMALTD", "dimtofl": "$DIMTOFL", "dimsah": "$DIMSAH", "dimtix": "$DIMTIX",
    "dimsoxd": "$DIMSOXD", "dimclrd": "$DIMCLRD", "dimclre": "$DIMCLRE",
    "dimclrt": "$DIMCLRT", "dimadec": "$DIMADEC", "dimdec": "$DIMDEC",
    "dimtdec": "$DIMTDEC", "dimaltu": "$DIMALTU", "dimalttd": "$DIMALTTD",
    "dimaunit": "$DIMAUNIT", "dimfrac": "$DIMFRAC", "dimlunit": "$DIMLUNIT",
    "dimdsep": "$DIMDSEP", "dimtmove": "$DIMTMOVE", "dimjust": "$DIMJUST",
    "dimsd1": "$DIMSD1", "dimsd2": "$DIMSD2", "dimtolj": "$DIMTOLJ",
    "dimtzin": "$DIMTZIN", "dimaltz": "$DIMALTZ", "dimalttz": "$DIMALTTZ",
    "dimupt": "$DIMUPT", "dimatfit": "$DIMATFIT", "dimlwd": "$DIMLWD",
    "dimlwe": "$DIMLWE", "dimtfill": "$DIMTFILL", "dimtfillclr": "$DIMTFILLCLR",
    "dimltype": "$DIMLTYPE", "dimltex1": "$DIMLTEX1", "dimltex2": "$DIMLTEX2",
    "dimtxsty": "$DIMTXSTY", "dimldrblk": "$DIMLDRBLK", "dimblk": "$DIMBLK",
    "dimblk1": "$DIMBLK1", "dimblk2": "$DIMBLK2", "dimpost": "$DIMPOST",
    "dimapost": "$DIMAPOST", "dimfxl": "$DIMFXL", "dimjogang": "$DIMJOGANG",
}


def sync_current_dim_vars(doc, spec, stats):
    """把当前标注样式（模板默认标注样式，如“线性标注”）的最终参数同步到头变量 $DIM*。"""
    template = spec.get("template_styles") or {}
    active_name = ""
    if isinstance(template, dict):
        active_name = str(template.get("default_dim_style") or "").strip()
    if not active_name:
        active_name = str(doc.header.get("$DIMSTYLE") or "").strip()
    style = _find_symbol_by_name(doc.dimstyles, active_name) if active_name else None
    if style is None:
        stats["dim_vars_synced"] = 0
        stats["dim_vars_style"] = ""
        return 0
    try:
        doc.header["$DIMSTYLE"] = style.dxf.name
    except Exception:
        pass
    existing = None
    try:
        existing = set(str(v).upper() for v in doc.header.varnames())
    except Exception:
        existing = None
    synced = 0
    for attr, var in _STYLE_TO_HEADER_DIM_VARS.items():
        try:
            if not style.dxf.hasattr(attr):
                continue
            value = style.dxf.get(attr)
            if value is None:
                continue
            if existing is not None and var.upper() not in existing:
                continue
            if isinstance(value, float):
                value = round(value, 10)
            doc.header[var] = value
            synced += 1
        except Exception:
            pass
    stats["dim_vars_synced"] = synced
    stats["dim_vars_style"] = style.dxf.name
    return synced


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
            # 手工标注（DIM）文字固定黄色；尺寸线/箭头/尺寸界线 ByLayer 随 08标注层（绿色）。
            # 不能把 DIMCLRD/DIMCLRE 写成固定黄，否则与标注图层颜色不一致。
            tc = as_int(dim_cfg.get("text_color", 2), 2)
            doc.header["$DIMCLRD"] = 256  # ByLayer
            doc.header["$DIMCLRE"] = 256  # ByLayer
            doc.header["$DIMCLRT"] = tc
        else:
            doc.header["$DIMCLRD"] = 256  # ByLayer
            doc.header["$DIMCLRE"] = 256  # ByLayer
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
    # 5) 标注文字统一引用配置的标注文本样式（dim.text_style），尺寸数值/公差值/基准/粗糙度等
    #    文字与 11文本层同源；颜色由 dimclrt=text_color(黄) 固定，手工新标注与已有标注一致。
    want_dim_txsty = (dim_cfg.get("text_style") or "").strip()
    if want_dim_txsty:
        target_tx = _find_symbol_by_name(doc.styles, want_dim_txsty)
        if target_tx is not None:
            aligned = 0
            for style in doc.dimstyles:
                try:
                    cur = (style.dxf.get("dimtxsty") or "").strip()
                    if cur.lower() != target_tx.dxf.name.lower():
                        style.dxf.dimtxsty = target_tx.dxf.name
                        aligned += 1
                except Exception:
                    pass
            stats["dim_txsty_aligned"] = aligned
    # 6) 当前标注变量（新建默认线性标注等）逐个对齐到模板默认标注样式的最终值，
    #    清掉 SW 导出残留在头里的 $DIMGAP/$DIMEXE/$DIMCLRD 等覆盖值。
    sync_current_dim_vars(doc, spec, stats)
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
             "roughness_gb": 0, "gtol_legacy_converted": 0,
             "sw_wrapper_blocks": 0, "sw_wrapper_entities": 0,
             "note_height_calibrated": 0,
             "entity_color": 0, "off_sheet_removed": 0,
             "sheet": None, "dim_height": None, "scale": 1.0, "scale_source": "默认",
             "scale_factor": 1.0, "template_styles": {}, "template_tables": 0,
             "dim_txsty_aligned": 0, "dim_vars_synced": 0, "dim_vars_style": "",
             "dimstyle_text_fields": 0, "dimstyle_normalized": 0, "dimstyle_normalize_style": ""}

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
                # 标注文字固定黄色；尺寸线/箭头/尺寸界线 ByLayer 随 08标注层（绿色）。
                style.dxf.dimclrt = text_color
                style.dxf.dimclrd = 256
                style.dxf.dimclre = 256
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
    # 多行公差框（SW 原生 SW_GTOL_* 块）同样按 GB/T 1182 重建，避免漏掉 35 旧尺寸旧符号。
    convert_legacy_gtol_blocks(doc, stats)
    # 粗糙度符号块按 GB/T 131 尺寸重定义（每实例仍为独立块、数值单独填充）。
    normalize_roughness_symbols(doc, stats)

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
    # 拆开 SW 原生包装块（注释/剖面线/基准/中心符号/引线箭头等），只保留国标公差框与粗糙度符号块。
    explode_sw_wrapper_blocks(doc, stats)
    # 08 层上被拆散的引线图元保持 ByLayer 随 08标注层（绿）；LEADER 颜色改用随层样式。
    regroup_leader_parts(doc, stats)
    fix_leader_render_color(doc, stats)
    # 清理重复副本，修正公差框连接线贴合/过冲，标注文字固定黄色。
    dedupe_annotation_entities(doc, stats)
    fit_tolerance_leaders(doc, stats)
    apply_annotation_text_color(doc, spec, stats)

    return stats


def _acad_retry(operation):
    # Retry only RPC_E_CALL_REJECTED while AutoCAD is busy.
    for attempt in range(21):
        try:
            return operation()
        except Exception as exc:
            if getattr(exc, "hresult", None) != -2147418111 or attempt == 20:
                raise
            time.sleep(0.25)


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
        doc = _acad_retry(lambda: app.Documents.Open(os.path.abspath(in_dxf), False))
        time.sleep(0.3)
        _acad_retry(lambda: doc.SaveAs(os.path.abspath(out_dwg)))
        try:
            _acad_retry(lambda: doc.Close(False))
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


def patch_libredwg_dimstyle_colors(doc, stats):
    """LibreDWG dxf2dwg 回退路径的颜色兼容补丁。

    LibreDWG 会把 DIMSTYLE 里 ByLayer(256) 的 dimclrd/dimclre/dimclrt 位编码写坏，
    AutoCAD 打开后这些值变成 ACI 18（近黑）：引线（LEADER）实时按 DIMCLRD 绘制直接变黑，
    尺寸重生成后尺寸线也会变黑。回退 LibreDWG 前把 ByLayer/ByBlock 颜色落成 08标注层
    的显式绿色 ACI 3（文字色 ACI 2 保持黄），保证无 AutoCAD 环境导出外观一致。
    """
    changed = 0
    for st in doc.dimstyles:
        for attr in ("dimclrd", "dimclre", "dimclrt"):
            try:
                v = st.dxf.get(attr)
            except Exception:
                v = None
            if v in (0, 256):
                st.dxf.set(attr, 3)
                changed += 1
    # 头部 $DIMCLR* 同样会被 LibreDWG 写成坏值（AutoCAD 读成 ACI 18），一并落成显式色
    for var in ("$DIMCLRD", "$DIMCLRE", "$DIMCLRT"):
        try:
            v = doc.header.get(var)
        except Exception:
            v = None
        if v in (0, 256):
            doc.header[var] = 3
            changed += 1
    stats["libredwg_color_patch"] = int(stats.get("libredwg_color_patch") or 0) + changed
    return changed


def convert_dxf_to_dwg(in_dxf, out_dwg, fallback_prepare=None):
    """优先 AutoCAD COM；显式要求或 AutoCAD 不可用时回退 LibreDWG dxf2dwg。"""
    mode = (os.environ.get("SW_POLISH_DWG_CONVERTER") or "autocad").strip().lower()
    if mode != "libredwg":
        try:
            convert_dxf_to_dwg_autocad(in_dxf, out_dwg)
            return "autocad"
        except Exception as exc:
            print("AutoCAD 转 DWG 失败，回退 LibreDWG（尺寸标注可能需 AutoCAD 重新生成）: %s" % exc)
    if fallback_prepare is not None:
        # Never convert the original DXF if the color patch failed.
        in_dxf = fallback_prepare()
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
        patch_dimstyle_text_fields(out_dxf, spec, stats)

        def _prepare_libredwg_fallback():
            # 回退 LibreDWG 前处理 ByLayer(256) 颜色位编码损坏问题，重写 DXF 并补丁
            # AutoCAD can still hold out.dxf after rejecting a COM call.
            fallback_dxf = os.path.join(work, "fallback.dxf")
            patch_libredwg_dimstyle_colors(doc, stats)
            doc.saveas(fallback_dxf, encoding="utf-8")
            patch_table_style_file(fallback_dxf, spec, stats)
            patch_dimstyle_text_fields(fallback_dxf, spec, stats)
            return fallback_dxf

        out_dwg = os.path.join(work, "out.dwg")
        try:
            converter = convert_dxf_to_dwg(out_dxf, out_dwg, fallback_prepare=_prepare_libredwg_fallback)
        except Exception as exc:
            # 本机 LibreDWG dxf2dwg 对 AC1024 会崩溃；AutoCAD 不可用时降级 AC1018 保底出图。
            print("AC1024 转 DWG 失败，降级 AC1018 重试: %s" % exc)
            out_dxf = os.path.join(work, "retry.dxf")
            doc.dxfversion = "AC1018"
            doc.saveas(out_dxf, encoding="utf-8")
            patch_table_style_file(out_dxf, spec, stats)
            patch_dimstyle_text_fields(out_dxf, spec, stats)
            converter = convert_dxf_to_dwg(out_dxf, out_dwg, fallback_prepare=_prepare_libredwg_fallback) + "/AC1018"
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
        print("公差框校准: 定位 %d, 字高 %d, 固定格子静态化 %d(多行旧块 %d); 注释字高校准 %d; 粗糙度国标块 %d; SW包装块拆开 %d→%d 实体; 引线归08标注层 %d(随层样式 %d); 连接线贴合 %d/修剪 %d; 重复清理 %d; 标注文字黄 %d; 标注文字样式对齐 %d; 当前标注变量对齐 %d(%s); 模板后缀字段补写 %d; SW标注样式统一 %d(%s)" % (
            stats.get("tolerance_reposition", 0), stats.get("tolerance_height", 0),
            stats.get("tolerance_static", 0), stats.get("gtol_legacy_converted", 0),
            stats.get("note_height_calibrated", 0), stats.get("roughness_gb", 0),
            stats.get("sw_wrapper_blocks", 0), stats.get("sw_wrapper_entities", 0),
            stats.get("leader_parts_moved", 0), stats.get("leader_color_style", 0),
            stats.get("tolerance_leaders_fitted", 0), stats.get("tolerance_leaders_trimmed", 0),
            stats.get("dup_removed", 0), stats.get("annotation_text_color", 0),
            stats.get("dim_txsty_aligned", 0),
            stats.get("dim_vars_synced", 0), stats.get("dim_vars_style", ""),
            stats.get("dimstyle_text_fields", 0),
            stats.get("dimstyle_normalized", 0), stats.get("dimstyle_normalize_style", "")))
        if sheet:
            print("图幅识别: %s %s x%g -> 字母数字字高 %.2f 模型单位" % (
                sheet["paper"], sheet["orientation"], sheet["scale"], sheet["letter_model"]))
        print("DWG 转换器:", converter)
        if stats.get("libredwg_color_patch"):
            print("LibreDWG 回退颜色兼容: DIMSTYLE ByLayer→显式色 3 ×%d" % stats["libredwg_color_patch"])
        print("输出:", dst)
        return 0
    except Exception as exc:
        print("样式后处理失败: %s" % exc)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
