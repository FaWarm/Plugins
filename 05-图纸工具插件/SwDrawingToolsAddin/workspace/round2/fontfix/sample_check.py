# -*- coding: utf-8 -*-
"""对修复后 DWG/PDF 做 1/10 抽检：尺寸标注 27/270、文本 11/105、图形 289/2891。
数据校验基于 fixed_check.dxf，渲染校验基于同次导出的 A0 1:5 PDF。"""
import json, math, os, random, re, sys
from collections import Counter, defaultdict
sys.stdout.reconfigure(encoding="utf-8")
import ezdxf
from ezdxf import bbox as B
import pymupdf
from PIL import Image, ImageDraw

OUT = os.path.dirname(os.path.abspath(__file__))
DXF = os.path.join(OUT, "fixed_check_new.dxf")
PDF = os.path.join(OUT, "CJ03000218滑座.pdf")
SEED = 20261216
MODEL_W, MODEL_H = 5945.0, 4205.0
SCALE = (72 / 25.4) / 5.0  # model unit -> pdf pt (A0 1:5)
PAD = 8.0                  # pt padding around bbox for text matching

doc = ezdxf.readfile(DXF)
msp = doc.modelspace()
pdoc = pymupdf.open(PDF)
page = pdoc[0]
PAGE_H = page.rect.height
PAGE_W = page.rect.width
words = page.get_text("words")
drawings = page.get_drawings()
draw_rects = [d["rect"] for d in drawings if d.get("rect") is not None]


def log(*a):
    print(*a, flush=True)


def model_bbox(e):
    try:
        ext = B.extents([e])
        if ext.has_data:
            return [float(ext.extmin.x), float(ext.extmin.y), float(ext.extmax.x), float(ext.extmax.y)]
    except Exception:
        pass
    return None


# PyMuPDF 对旋转页(rotation=270)的 get_text/get_drawings 返回“未旋转页面坐标”：
#   x_u = y_model * SCALE, y_u = x_model * SCALE
# 而 get_pixmap(clip=...) 使用“旋转后页面坐标”(page.rect 3370x2384)：
#   x_r = x_model * SCALE, y_r = PAGE_H - y_model * SCALE
def to_pdf_rect(bb, pad=PAD):
    x1, y1, x2, y2 = bb
    return (y1 * SCALE - pad, x1 * SCALE - pad, y2 * SCALE + pad, x2 * SCALE + pad)


def to_view_rect(bb, pad=0.0):
    x1, y1, x2, y2 = bb
    return (x1 * SCALE - pad, PAGE_H - y2 * SCALE - pad, x2 * SCALE + pad, PAGE_H - y1 * SCALE + pad)


def rect_intersect(a, b):
    return not (a[2] < b[0] or a[0] > b[2] or a[3] < b[1] or a[1] > b[3])


def words_in(rect):
    out = []
    for w in words:
        cx = (w[0] + w[2]) / 2
        cy = (w[1] + w[3]) / 2
        if rect[0] <= cx <= rect[2] and rect[1] <= cy <= rect[3]:
            out.append(w)
    return out


def drawings_in(rect):
    return [r for r in draw_rects if rect_intersect(rect, (r.x0, r.y0, r.x1, r.y1))]


def within_frame(bb, tol=0.5):
    return bb[0] >= -tol and bb[1] >= -tol and bb[2] <= MODEL_W + tol and bb[3] <= MODEL_H + tol


BAD_CHARS = ("\ufffd", "锟", "烫", "?")


def has_mojibake(t):
    return any(ch in t for ch in BAD_CHARS)


random.seed(SEED)
ent_all = list(msp)
report = {"seed": SEED, "pdf_page_pt": [PAGE_W, PAGE_H], "categories": {}}

# ---------------- 1) Dimensions ----------------
dims = [e for e in ent_all if e.dxftype() == "DIMENSION"]
samp_dims = random.sample(dims, round(len(dims) / 10))
dim_res = []
dim_issues = []
for e in samp_dims:
    bb = model_bbox(e)
    ds = doc.dimstyles.get(e.dxf.dimstyle)
    lfac = float(ds.dxf.get("dimlfac", 1.0) or 1.0)
    try:
        meas = float(e.get_measurement())
    except Exception:
        meas = None
    override = e.dxf.get("text", "") or ""
    blk = doc.blocks.get(e.dxf.geometry)
    block_text = ""
    if blk is not None:
        block_text = "".join(x.plain_text() for x in blk if x.dxftype() == "MTEXT").strip()
    item = {"handle": e.dxf.handle, "layer": e.dxf.layer, "style": e.dxf.dimstyle,
            "dimtype": int(e.dimtype), "measurement": meas, "dimlfac": lfac,
            "text_override": override, "text_height": float(ds.dxf.get("dimtxt", 0) or 0),
            "block_text": block_text,
            "color": int(e.dxf.get("color", 256)), "bbox": bb}
    issues = []
    if e.dxf.layer != "08标注层": issues.append("layer!=08标注层")
    if item["color"] != 256: issues.append("color!=ByLayer")
    # 保真模式：dimtxt 由 SW 原始值按字体度量系数换算（约 0.78~0.88 倍），不再强制改为图幅字高 25。
    for k, cond in (("dimtxt", 0.0 < float(ds.dxf.get("dimtxt", 0) or 0) < 20.0),
                    ("dimdec", int(ds.dxf.get("dimdec", 0) or 0) == 2),
                    ("dimzin", int(ds.dxf.get("dimzin", 0) or 0) == 10),
                    ("dimdsep", int(ds.dxf.get("dimdsep", 0) or 0) == 46),
                    ("dimlunit", int(ds.dxf.get("dimlunit", 0) or 0) == 2)):
        if not cond: issues.append("dimstyle %s异常" % k)
    if bb is None:
        issues.append("无有效包围盒")
        item["rendered_text"] = ""
    else:
        if not within_frame(bb): issues.append("越出图框")
        pr = to_pdf_rect(bb, pad=PAD)
        ws = words_in(pr)
        txt = " ".join(w[4] for w in ws).strip()
        item["rendered_text"] = txt[:120]
        item["n_words"] = len(ws)
        if not any(ch.isdigit() for ch in txt): issues.append("PDF中未取到尺寸数字")
        if has_mojibake(txt): issues.append("文字含异常字符")
        # 数值一致性：SolidWorks 导出的尺寸数值固化在匿名块 MTEXT 中（图面实际显示值），
        # DIMENSION 定义点在回转后与 ezdxf get_measurement 不一致，因此以 block_text 为准。
        exp_nums = re.findall(r"\d+(?:\.\d+)?", block_text)
        item["expected_text"] = block_text[:80]
        if exp_nums:
            ok = any(re.search(r"(?<![\d.])" + re.escape(en) + r"(?![\d.])", txt) for en in exp_nums)
            if not ok:
                # PDF 相邻尺寸文字可能被提取成合并词（如 25/78/28 -> '257828'），放宽为包含匹配
                ok = any(en in txt for en in exp_nums)
            if not ok:
                issues.append("PDF数值不符(块内文字=%r, PDF文本=%r)" % (block_text[:40], txt[:40]))
    item["issues"] = issues
    if issues: dim_issues.append(item)
    dim_res.append(item)
report["categories"]["dimensions"] = {
    "total": len(dims), "sampled": len(samp_dims), "passed": len(samp_dims) - len(dim_issues),
    "issues": len(dim_issues), "layer_dist": Counter(d.dxf.layer for d in dims),
    "style_dist": Counter(d.dxf.dimstyle for d in dims).most_common(8),
    "pdf_missing_text": sum(1 for x in dim_res if any("PDF中未取到尺寸数字" in i for i in x["issues"])),
}
log("[尺寸] 抽样 %d/%d，通过 %d，异常 %d" % (len(samp_dims), len(dims), len(samp_dims) - len(dim_issues), len(dim_issues)))
for it in dim_res[:8]:
    log("  %s style=%s meas=%.2f lfac=%s exp=%s pdf=%r issues=%s" % (
        it["handle"], it["style"], it["measurement"] or 0, it["dimlfac"], it.get("expected_text"), it["rendered_text"], it["issues"]))
if dim_issues:
    log("  异常明细:")
    for it in dim_issues:
        log("   !", it["handle"], it["issues"])

# ---------------- 2) Texts ----------------
mts = [e for e in ent_all if e.dxftype() == "MTEXT"]
heights = Counter(round(e.dxf.char_height, 2) for e in mts)
alloc = {}
target = max(1, int(len(mts) / 10 + 0.5))
remaining = target
for h, n in heights.items():
    alloc[h] = 1
    remaining -= 1
for h, n in sorted(heights.items(), key=lambda kv: -kv[1]):
    if remaining <= 0: break
    add = min(remaining, max(0, int(n / 10 + 0.5) - alloc[h]))
    alloc[h] += add
    remaining -= add
# fallback distribute
while remaining > 0:
    for h in sorted(heights, key=lambda k: -heights[k]):
        pool = [e for e in mts if round(e.dxf.char_height, 2) == h]
        if alloc[h] < len(pool):
            alloc[h] += 1; remaining -= 1
            if remaining == 0: break
samp_mt = []
for h, n in alloc.items():
    pool = [e for e in mts if round(e.dxf.char_height, 2) == h]
    samp_mt += random.sample(pool, min(n, len(pool)))
samp_mt = samp_mt[:target]
mt_res, mt_issues = [], []
for e in samp_mt:
    bb = model_bbox(e)
    style = doc.styles.get(e.dxf.style)
    font = style.dxf.font if style else None
    if style is not None and not font:
        try:
            for code, value in style.get_xdata("ACAD"):
                if code == 1000 and str(value).strip():
                    font = str(value).strip()
                    break
        except Exception:
            pass
    plain = e.plain_text()
    item = {"handle": e.dxf.handle, "layer": e.dxf.layer, "height": round(float(e.dxf.char_height), 2),
            "style": e.dxf.style, "font": font, "color": int(e.dxf.get("color", 256)),
            "text": plain[:80].replace("\n", "\\n"), "bbox": bb}
    issues = []
    if e.dxf.layer != "11文本层": issues.append("layer!=11文本层")
    low_font = (font or "").lower()
    if not any(k in low_font for k in ("simfang", "fangsong", "hysw")): issues.append("字体非长仿宋/汉仪长仿宋: %s" % font)
    if not plain.strip(): issues.append("文本为空")
    if has_mojibake(plain): issues.append("原文含异常字符")
    if bb is None:
        issues.append("无有效包围盒")
        item["rendered_text"] = ""
    else:
        if not within_frame(bb): issues.append("越出图框(源布局)")
        pr = to_pdf_rect(bb, pad=PAD + 4)
        ws = words_in(pr)
        item["rendered_text"] = " ".join(w[4] for w in ws)[:100]
        item["n_words"] = len(ws)
        if not ws: issues.append("PDF中未取到文字")
        if has_mojibake(item["rendered_text"]): issues.append("PDF文字含异常字符")
        item["color_note"] = "ByLayer" if item["color"] == 256 else "explicit=%d" % item["color"]
        if item["color"] != 256:
            issue_i = "颜色显式=%d(层色=%d)" % (item["color"], doc.layers.get(e.dxf.layer).dxf.color)
            item.setdefault("observations", []).append(issue_i)
    item["issues"] = issues
    if issues:
        # 越出图框属源布局已知项，单独归类
        hard = [x for x in issues if not x.startswith("越出图框")]
        if hard: mt_issues.append(item)
    mt_res.append(item)
report["categories"]["texts"] = {
    "total": len(mts), "sampled": len(samp_mt), "passed": len(samp_mt) - len(mt_issues),
    "issues": len(mt_issues), "height_dist": dict(heights), "sample_alloc": alloc,
    "explicit_white": sum(1 for e in mts if int(e.dxf.get("color", 256)) == 7),
}
log("[文本] 抽样 %d/%d，通过 %d，异常 %d（全量显式白字 MTEXT=%d）" % (
    len(samp_mt), len(mts), len(samp_mt) - len(mt_issues), len(mt_issues), report["categories"]["texts"]["explicit_white"]))
for it in mt_res:
    log("  %s h=%.2f color=%s %r -> pdf %r issues=%s" % (it["handle"], it["height"], it.get("color_note"), it["text"][:32], it["rendered_text"][:40], it["issues"]))

# ---------------- 3) Graphics ----------------
GEO = ["LINE", "CIRCLE", "ARC", "LWPOLYLINE", "SPLINE", "ELLIPSE", "SOLID", "INSERT"]
STD_LAYERS = {l.dxf.name for l in doc.layers}
geo_by_type = defaultdict(list)
for e in ent_all:
    if e.dxftype() in GEO:
        geo_by_type[e.dxftype()].append(e)
geo_total = sum(len(v) for v in geo_by_type.values())
samp_geo = []
for t in GEO:
    pool = geo_by_type.get(t, [])
    n = int(len(pool) / 10 + 0.5)
    if n == 0 and pool: n = 1
    samp_geo += random.sample(pool, min(n, len(pool)))
geo_res, geo_issues = [], []
layer_color_issue = Counter()
for e in samp_geo:
    t = e.dxftype()
    bb = model_bbox(e)
    item = {"handle": e.dxf.handle, "type": t, "layer": e.dxf.layer,
            "color": int(e.dxf.get("color", 256)),
            "linetype": str(e.dxf.get("linetype", "BYLAYER")),
            "lineweight": int(e.dxf.get("lineweight", -1)),
            "bbox": bb}
    issues = []
    obs = []
    if e.dxf.layer not in STD_LAYERS: issues.append("图层非标准层")
    if item["linetype"].upper() != "BYLAYER": issues.append("线型未BYLAYER")
    if item["lineweight"] != -1: issues.append("线宽未BYLAYER")
    if item["color"] != 256:
        layer_color = doc.layers.get(e.dxf.layer).dxf.color
        if item["color"] != layer_color:
            obs.append("显式颜色%d≠图层色%d" % (item["color"], layer_color))
            layer_color_issue[e.dxf.layer] += 1
    # 几何有效性
    try:
        if t == "LINE":
            if math.hypot(e.dxf.end.x - e.dxf.start.x, e.dxf.end.y - e.dxf.start.y) <= 1e-6: issues.append("LINE长度为0")
        elif t in ("CIRCLE", "ARC"):
            if e.dxf.radius <= 0: issues.append("半径<=0")
        elif t == "LWPOLYLINE":
            pts = list(e.get_points("xy"))
            if len(pts) < 2: issues.append("顶点<2")
        elif t == "ELLIPSE":
            if e.dxf.major_axis.magnitude <= 0: issues.append("长轴为0")
        elif t == "SPLINE":
            if len(list(e.control_points)) < 4: issues.append("控制点<4")
        elif t == "SOLID":
            if len(list(e.wcs_vertices())) < 3: issues.append("顶点<3")
        elif t == "INSERT":
            item["block"] = e.dxf.name
            if e.dxf.name not in doc.blocks: issues.append("块定义缺失")
    except Exception as exc:
        issues.append("几何检查异常:%s" % str(exc)[:40])
    if bb is None:
        issues.append("无包围盒")
    else:
        in_frame = within_frame(bb)
        item["in_frame"] = in_frame
        if not in_frame:
            obs.append("越出图框(源布局)")
        else:
            pr = to_pdf_rect(bb, pad=4)
            dr = drawings_in(pr)
            ws = words_in(pr)
            item["pdf_paths"] = len(dr)
            item["pdf_words"] = len(ws)
            if not dr and not ws:
                issues.append("PDF中未检出对应渲染图元")
    item["issues"] = issues
    item["observations"] = obs
    if issues: geo_issues.append(item)
    geo_res.append(item)
geo_oof = [x for x in geo_res if not x.get("in_frame", True)]
geo_in_frame = [x for x in geo_res if x.get("in_frame", True)]
report["categories"]["graphics"] = {
    "total": geo_total, "sampled": len(samp_geo), "passed": len(geo_in_frame) - len(geo_issues),
    "issues": len(geo_issues), "out_of_frame": len(geo_oof),
    "in_frame_sampled": len(geo_in_frame),
    "by_type": {t: len(v) for t, v in geo_by_type.items()},
    "sampled_by_type": dict(Counter(x["type"] for x in geo_res)),
    "issue_by_type": dict(Counter(x["type"] for x in geo_issues)),
    "out_of_frame_by_layer": dict(Counter(x["layer"] for x in geo_oof)),
    "color_override_obs": dict(layer_color_issue),
}
log("[图形] 抽样 %d/%d，图框内通过 %d/%d，异常 %d；越框(源布局) %d；颜色覆盖观察=%s" % (
    len(samp_geo), geo_total, len(geo_in_frame) - len(geo_issues), len(geo_in_frame), len(geo_issues),
    len(geo_oof), dict(layer_color_issue)))
if geo_issues:
    log("  异常按类型:", Counter(x["type"] for x in geo_issues))
    for it in geo_issues[:10]:
        log("   !", it["handle"], it["type"], it["layer"], it["issues"])
if geo_oof:
    log("  越框抽样:", Counter((x["type"], x["layer"]) for x in geo_oof))

report["samples"] = {"dimensions": dim_res, "texts": mt_res, "graphics": geo_res}
json.dump(report, open(os.path.join(OUT, "sample_report.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)

# ---------------- 4) Visual contact sheet ----------------
def render_crop(bb, dpi=220, margin_units=90):
    m = margin_units * SCALE  # pt margin
    x1, y1, x2, y2 = to_view_rect(bb, pad=0.0)
    clip = pymupdf.Rect(max(0, x1 - m), max(0, y1 - m), min(PAGE_W, x2 + m), min(PAGE_H, y2 + m))
    if clip.width < 20 or clip.height < 20:
        cx, cy = (x1 + x2) / 2, (y1 + y2) / 2
        clip = pymupdf.Rect(max(0, cx - 80), max(0, cy - 80), min(PAGE_W, cx + 80), min(PAGE_H, cy + 80))
    pix = page.get_pixmap(dpi=dpi, clip=clip)
    return Image.frombytes("RGB", [pix.width, pix.height], pix.samples)


# pick 4 dims (incl. variants), 4 texts (diff heights), 4 graphics (diff types incl. hidden/hatch/center)
def pick(pool, cond, n):
    return [x for x in pool if cond(x)][:n]

dims_pick = []
dims_pick += pick(dim_res, lambda x: x["text_override"] not in ("<>", "") and x["dimtype"] == 0, 1)
dims_pick += pick(dim_res, lambda x: x["dimtype"] == 3, 1)
dims_pick += pick(dim_res, lambda x: x["text_override"] == "<>" and not x["issues"] and x.get("bbox") and x["bbox"][0] > 800, 1)
dims_pick += [x for x in dim_res if x["text_override"] == "(<>)"][:1] or [x for x in dim_res if x["text_override"] == "<>"][-1:]
mts_pick = []
for h in (23.81, 17.5, 25.0, 15.0, 22.5):
    for x in mt_res:
        if abs(x["height"] - h) < 0.01 and x["bbox"]:
            mts_pick.append(x); break
mts_pick = mts_pick[:4]
geo_pick = []
for t, lay in (("LINE", "04细虚线层"), ("LINE", "01粗实线层"), ("CIRCLE", "01粗实线层"), ("INSERT", "10剖面线层")):
    found = [x for x in geo_res if x["type"] == t and x["layer"] == lay and x["bbox"] and x["bbox"][2] - x["bbox"][0] > 1]
    if found: geo_pick.append(found[0])
for t, lay in (("INSERT", "05中心线层"), ("ARC", "04细虚线层")):
    if len(geo_pick) < 6:
        found = [x for x in geo_res if x["type"] == t and x["layer"] == lay and x["bbox"]]
        if found: geo_pick.append(found[0])

tiles = []
for tag, x in [("DIM", d) for d in dims_pick] + [("TXT", m) for m in mts_pick] + [("GEO", g) for g in geo_pick]:
    if not x.get("bbox"): continue
    img = render_crop(x["bbox"])
    label = "%s %s %s h=%s %s" % (tag, x["handle"], x.get("type") or x.get("style") or "", x.get("height", ""), x.get("dimtype", x.get("layer", "")))
    if tag == "DIM":
        label = "DIM %s style=%s meas=%.2f exp=%s" % (x["handle"], x["style"], x["measurement"] or 0, x.get("expected_text"))
    elif tag == "TXT":
        label = "TXT %s h=%s color=%s" % (x["handle"], x["height"], x.get("color_note"))
    else:
        label = "GEO %s %s %s color=%s" % (x["handle"], x["type"], x["layer"], x["color"])
    tiles.append((label, img))
    log("tile:", label)

TW, TH, BAR = 600, 380, 20
cols = 3
rows = (len(tiles) + cols - 1) // cols
sheet = Image.new("RGB", (cols * TW, rows * (TH + BAR)), "white")
dr = ImageDraw.Draw(sheet)
for i, (label, img) in enumerate(tiles):
    r, c = divmod(i, cols)
    img2 = img.copy()
    img2.thumbnail((TW - 6, TH - 6), Image.LANCZOS)
    x = c * TW + (TW - img2.width) // 2
    y = r * (TH + BAR) + BAR + (TH - img2.height) // 2
    sheet.paste(img2, (x, y))
    dr.rectangle([c * TW, r * (TH + BAR), (c + 1) * TW - 1, (r + 1) * (TH + BAR) - 1], outline=(160, 160, 160))
    dr.text((c * TW + 4, r * (TH + BAR) + 4), label.encode("ascii", "replace").decode("ascii"), fill=(0, 0, 0))
sheet.save(os.path.join(OUT, "sample_sheet.png"))
log("contact sheet saved sample_sheet.png (%dx%d)" % sheet.size)
log("SAMPLE DONE")
