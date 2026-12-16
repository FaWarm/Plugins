# -*- coding: utf-8 -*-
"""
SW 导出 DWG 的统一样式后处理：字体、图层线宽、标注样式。

背景
- SolidWorks 导出的 DWG 里，文字样式 SLDTEXTSTYLE* 使用 SHX 字体（TXT/GBCBIG），
  AutoCAD 缺少这些 SHX 时中文会显示异常。脚本支持两种模式：text.font_kind=ttf 时统一改写为
  TrueType 中文字体；=shx 时按配置写入本机 CAD 字形（默认 gbenor.shx）与大字体（默认 gbcbig.shx）。
- SW 的 SW990001 映射文件只能写图层颜色和线型，无法写线宽；本脚本写 LAYER 表 group 370
  （单位 1/100 mm），并把实体线宽改为 BYLAYER，使图层线宽真正生效。
- SW 导出的标注样式 SLDDIMSTYLE* 小数位/消零/文字颜色不符合国标，导致 170 显示成 170.00、
  文字白色；本脚本按配置修正小数位、尾随零抑制与标注颜色。

依赖：ezdxf + LibreDWG 的 dwg2dxf/dxf2dwg（自动查找，见 postprocess_geometry_layers.py）。
用法：python polish_dwg.py <input.dwg> <spec.json> <output.dwg>

spec.json 结构：
{
  "layers": {"01粗实线层": 0.5, ...},
  "text":  {"font_kind": "ttf", "font_file": "simsun.ttc",
            "shx_font": "gbenor.shx", "shx_bigfont": "gbcbig.shx",
            "style_prefix": "SLDTEXTSTYLE"},
  "dim":   {"decimals": 2, "zero_suppress": 10, "text_color": 3,
            "color_mode": "fixed", "text_height": 3.5, "style_prefix": "SLDDIMSTYLE"},
  "entity_lineweight_bylayer": true,
  "keep_layer_lineweight": ["图框层", "Defpoints"]
}
"""
import json
import os
import re
import shutil
import sys
import tempfile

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
GEOM_TYPES = set(["LINE", "LWPOLYLINE", "POLYLINE", "CIRCLE", "ARC", "SPLINE", "ELLIPSE", "POINT"])
LTYPE_LAYER = {"DASHED": "03虚线层", "HIDDEN": "03虚线层", "CENTER": "05中心线层", "CENTER2": "05中心线层"}
# SW 导出的剖面线/投影箭头是块引用，块名固定前缀；按 GB/T 14665-2012 表 6 归层。
HATCH_BLOCK_PREFIXES = ("SW_HATCH",)
LEADER_BLOCK_PREFIXES = ("SW_PROJECTIONARROW", "SW_BROKENVIEW", "SW_BROKEN_VIEW")


def as_int(value, default):
    try:
        return int(value)
    except (TypeError, ValueError):
        return default


def read_spec(path):
    with open(path, "r", encoding="utf-8-sig") as fh:
        return json.load(fh)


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
    for layout in [doc.modelspace()] + list(doc.layouts):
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


def fix_hatch_colors(doc):
    """剖面线块内 LINE 是 ByBlock(0)，靠 INSERT 的颜色上色；原 INSERT 是白色(7)，
    所以剖面线恒为白色。只把 INSERT 改为 ByLayer(256)，让它继承所在的 10剖面线层 颜色；
    块内几何必须保留 ByBlock，否则会错误地取图层 0 的白色。
    归到 10剖面线层 的剖切字母 MTEXT/SOLID 也一并改为 ByLayer。"""
    changed = 0
    for ent in doc.modelspace():
        etype = ent.dxftype()
        name = ""
        if etype == "INSERT":
            try:
                name = (ent.dxf.get("name", "") or "").upper()
            except Exception:
                name = ""
        is_hatch_insert = etype == "INSERT" and name.startswith(HATCH_BLOCK_PREFIXES)
        is_hatch_letter = (ent.dxftype() in ("MTEXT", "SOLID") and
                           ent.dxf.layer == HATCH_LAYER)
        if is_hatch_insert or is_hatch_letter:
            try:
                ent.dxf.color = 256
                changed += 1
            except Exception:
                pass
    return changed


def polish(doc, spec):
    stats = {"font": 0, "layer_lw": 0, "entity_lw": 0, "dimstyle": 0, "dimcolor": 0,
             "regroup": 0, "regroup_hatch": 0, "font_mode": "TrueType",
             "dimtext": 0, "hatch_color": 0}

    layers = spec.get("layers", {}) or {}
    keep_lw = set(spec.get("keep_layer_lineweight", []) or [])

    # 0) 视图几何归层：SW 的 [Entities] 映射对投影几何无效，这些线落在图层 0。
    #    只处理图层 0 的几何图元，图框层与各标注层不动。
    if spec.get("regroup_layer0_geometry", True):
        for name in set(LTYPE_LAYER.values()) | set([TARGET_LAYER, HATCH_LAYER, LEADER_LAYER]):
            if name not in doc.layers:
                doc.layers.new(name, dxfattribs={"color": 8, "linetype": "CONTINUOUS"})
        for ent in doc.modelspace():
            if ent.dxf.layer != "0":
                continue
            etype = ent.dxftype()
            # 剖面线块 / 投影箭头块：优先按块名归到 10剖面线层、09参考引线层。
            if etype == "INSERT":
                bname = (ent.dxf.get("name", "") or "").upper()
                if bname.startswith(HATCH_BLOCK_PREFIXES):
                    ent.dxf.layer = HATCH_LAYER
                    stats["regroup_hatch"] += 1
                    continue
                if bname.startswith(LEADER_BLOCK_PREFIXES):
                    ent.dxf.layer = LEADER_LAYER
                    stats["regroup"] += 1
                    continue
            # 剖切字母 MTEXT 与其 SOLID 箭头（如 A/B/C）随剖面线归入 10剖面线层。
            if etype == "MTEXT" and (ent.dxf.get("text", "") or "").strip() in (
                    "A", "B", "C", "D", "E", "F", "G", "H", "I", "I1", "II", "III"):
                ent.dxf.layer = HATCH_LAYER
                stats["regroup_hatch"] += 1
                continue
            if etype not in GEOM_TYPES and etype not in ("SOLID", "INSERT"):
                continue
            ltype = (ent.dxf.get("linetype", "CONTINUOUS") or "CONTINUOUS").upper()
            target = LTYPE_LAYER.get(ltype, TARGET_LAYER)
            if target not in doc.layers:
                target = TARGET_LAYER
            ent.dxf.layer = target
            stats["regroup"] += 1

    # 1) 文字样式：TrueType 中文字体，或 CAD 的 SHX 字形 + 大字体
    text = spec.get("text", {}) or {}
    font_kind = (text.get("font_kind") or "ttf").strip().lower()
    font = (text.get("font_file") or text.get("font") or "").strip()
    shx_font = (text.get("shx_font") or "gbenor.shx").strip() or "gbenor.shx"
    shx_bigfont = (text.get("shx_bigfont") or "gbcbig.shx").strip()
    use_shx = font_kind in ("shx", "bigfont", "shape")
    stats["font_mode"] = "SHX" if use_shx else "TrueType"
    prefix = text.get("style_prefix") or "SLDTEXTSTYLE"
    for style in doc.styles:
        name = style.dxf.name
        # 大小写不敏感：部分 DWG 的样式名为大写 STANDARD，需一并写入字体，
        # 避免 AutoCAD 回退到空字体导致标注/文字不显示。
        if not (name.startswith(prefix) or name.upper() == "STANDARD"):
            continue
        if use_shx:
            # SHX 模式中 font 是主字形（默认 gbenor.shx），bigfont 负责中文（默认 gbcbig.shx）。
            style.dxf.font = shx_font
            try:
                style.dxf.bigfont = shx_bigfont
            except Exception:
                pass
        elif font:
            style.dxf.font = font
            try:
                style.dxf.bigfont = ""
            except Exception:
                pass
        else:
            continue
        stats["font"] += 1

    # 2) 图层线宽
    for name, mm in layers.items():
        try:
            value = int(round(float(mm) * 100))
        except (TypeError, ValueError):
            continue
        if value < 0 or value > 21100:
            continue
        if name in doc.layers:
            doc.layers.get(name).dxf.lineweight = value
            stats["layer_lw"] += 1

    # 3) 实体线宽统一 BYLAYER，让图层线宽生效；图框层/Defpoints 保留原有设置
    if spec.get("entity_lineweight_bylayer", True):
        for layout in [doc.modelspace()] + list(doc.layouts):
            for ent in layout:
                if ent.dxf.layer in keep_lw:
                    continue
                if ent.dxf.get("lineweight", BYLAYER) >= 0:
                    ent.dxf.lineweight = BYLAYER
                    stats["entity_lw"] += 1

    # 4) 标注样式：小数位、尾随零抑制、文字颜色、文字样式
    dim = spec.get("dim", {}) or {}
    dim_prefix = dim.get("style_prefix") or "SLDDIMSTYLE"
    decimals = as_int(dim.get("decimals", 2), 2)
    zero_suppress = as_int(dim.get("zero_suppress", 10), 10)
    decimal_sep = as_int(dim.get("decimal_separator", 46), 46)  # 46='.'；阻止 170,00
    linear_unit = as_int(dim.get("linear_unit", 2), 2)           # 2=Decimal 十进制
    color_mode = dim.get("color_mode") or "bylayer"
    text_color = as_int(dim.get("text_color", 3), 3)
    text_height = dim.get("text_height")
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
            if want_font_style:
                style.dxf.dimtxsty = want_font_style
            elif font:
                style.dxf.dimtxsty = style_target + "0" if style_target else "Standard"
            if text_height is not None:
                try:
                    style.dxf.dimtxt = float(text_height)
                except (TypeError, ValueError):
                    pass
            if color_mode == "fixed":
                style.dxf.dimclrt = text_color
                style.dxf.dimclrd = text_color
                style.dxf.dimclre = text_color
                stats["dimcolor"] += 1
            stats["dimstyle"] += 1

    # 5) 固化标注数值去尾随 0（DIMSTYLE 的 dimzin 对已生成文字无效）。
    if spec.get("normalize_dimension_text", True):
        stats["dimtext"] = fix_dimension_text(doc, decimals)

    # 6) 剖面线 ByBlock 改 ByLayer，跟随图层国标颜色。
    if spec.get("hatch_color_bylayer", True):
        stats["hatch_color"] = fix_hatch_colors(doc)

    return stats


def main():
    import ezdxf
    if len(sys.argv) < 4:
        print("用法: python polish_dwg.py <input.dwg> <spec.json> <output.dwg>")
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
    work = tempfile.mkdtemp(prefix="sw-polish-")
    mid_dxf = os.path.join(work, "mid.dxf")
    out_dxf = os.path.join(work, "out.dxf")
    try:
        convert(src, mid_dxf, find_tool("dwg2dxf"))
        doc = ezdxf.readfile(mid_dxf)
        stats = polish(doc, spec)
        # LibreDWG 的 dxf2dwg 对 AC1024(R2010)/AC1027(R2013)/AC1032(R2018) DXF 存在
        # 崩溃 bug（实测 0xC0000005，导致整个后处理失败、标注字体样式未写入、CAD 中尺寸不显示）。
        # 降级到 AC1018(R2004)：实测转换稳定，且 AutoCAD 2021 可正常打开。
        # 注意不可降到 AC1015(R2000)：dxf2dwg 产物 AutoCAD 2021 报「解密数据时出错」无法打开。
        # R2004 完整支持国标所需的字体/线宽/颜色/图层/标注样式。
        try:
            doc.dxfversion = "AC1018"
        except Exception:
            pass
        doc.saveas(out_dxf)
        convert(out_dxf, dst, find_tool("dxf2dwg"))
        print("样式后处理完成: 几何归层 %d(剖面符号 %d), 字体样式 %d(%s), 图层线宽 %d, 实体线宽BYLAYER %d, 标注样式 %d, 标注着色 %d, 数值去尾0 %d, 剖面线BYLAYER %d"
              % (stats["regroup"], stats["regroup_hatch"], stats["font"], stats["font_mode"],
                 stats["layer_lw"], stats["entity_lw"], stats["dimstyle"], stats["dimcolor"],
                 stats["dimtext"], stats["hatch_color"]))
        print("输出:", dst)
        return 0
    except Exception as exc:
        print("样式后处理失败: %s" % exc)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
