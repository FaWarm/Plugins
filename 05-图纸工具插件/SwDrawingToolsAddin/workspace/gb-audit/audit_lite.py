# -*- coding: utf-8 -*-
"""连接已运行的 AutoCAD 2021，只读核验目标 DWG，同时用应用级 ZoomExtents/ZoomWindow + GDI 截图。"""
import json
import os
import sys
import time
import traceback

sys.stdout.reconfigure(encoding="utf-8")
import pythoncom
import win32com.client

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit"
LOG = os.path.join(OUT, "audit_lite.log")
RES = os.path.join(OUT, "cad_audit.json")

result = {}
logf = open(LOG, "w", encoding="utf-8")


def log(msg):
    line = time.strftime("%H:%M:%S ") + str(msg)
    print(line, flush=True)
    logf.write(line + "\n")
    logf.flush()


def save():
    with open(RES, "w", encoding="utf-8") as fh:
        json.dump(result, fh, ensure_ascii=False, indent=1, default=str)


def num(v):
    try:
        return float(v)
    except Exception:
        return v


def safe(o, attr, default=None):
    try:
        return getattr(o, attr)
    except Exception as exc:
        return default if default is not None else "<ERR:%s>" % str(exc)[:60]


pythoncom.CoInitialize()
log("connect")
app = win32com.client.GetActiveObject("AutoCAD.Application.24")
log("connected app.Version=" + str(safe(app, "Version")))
doc = app.ActiveDocument
log("doc=" + str(safe(doc, "FullName")))
result["app_version"] = str(safe(app, "Version"))
result["doc_name"] = str(safe(doc, "Name"))
result["doc_fullname"] = str(safe(doc, "FullName"))
result["doc_readonly"] = bool(safe(doc, "ReadOnly", False))

# 系统变量
sv = {}
for k in ["ACADVER", "DWGCODEPAGE", "INSUNITS", "MEASUREMENT", "LTSCALE", "PSLTSCALE",
          "DIMSCALE", "TEXTSTYLE", "CLAYER", "LWDISPLAY", "FONTALT", "PROXYGRAPHICS",
          "EXTMIN", "EXTMAX"]:
    try:
        v = doc.GetVariable(k)
        if k in ("EXTMIN", "EXTMAX"):
            v = [num(v[0]), num(v[1]), num(v[2])] if len(v) >= 3 else [num(x) for x in v]
        sv[k] = v
    except Exception as exc:
        sv[k] = "ERR:" + str(exc)[:100]
result["sysvars"] = sv
log("sysvars done")
save()

# 图层
layers = []
try:
    n = doc.Layers.Count
    for i in range(n):
        l = doc.Layers.Item(i)
        lw = safe(l, "Lineweight", None)
        desc = ""
        try:
            desc = str(l.Description)
        except Exception:
            desc = ""
        layers.append({
            "name": str(safe(l, "Name", "")),
            "color": safe(l, "Color"),
            "linetype": str(safe(l, "Linetype", "")),
            "lineweight_mm": (round(lw / 100.0, 2) if isinstance(lw, (int, float)) and lw >= 0 else lw),
            "plottable": bool(safe(l, "Plottable", True)),
            "frozen": bool(safe(l, "Freeze", False)),
            "description": desc[:80],
        })
except Exception as exc:
    result["layers_error"] = traceback.format_exc()[:500]
result["layers"] = layers
log("layers done: %d" % len(layers))
save()

# 文字样式
styles = []
try:
    for i in range(doc.TextStyles.Count):
        s = doc.TextStyles.Item(i)
        styles.append({
            "name": str(safe(s, "Name", "")),
            "font": str(safe(s, "fontFile", "")),
            "bigfont": str(safe(s, "bigFontFile", "")),
            "height": safe(s, "Height"),
            "width": safe(s, "Width"),
            "oblique": safe(s, "ObliqueAngle"),
        })
except Exception as exc:
    result["textstyles_error"] = traceback.format_exc()[:500]
result["text_styles"] = styles
log("textstyles done: %d" % len(styles))
save()

# 标注样式名
try:
    result["dimstyles"] = [str(doc.DimStyles.Item(i).Name) for i in range(doc.DimStyles.Count)]
except Exception as exc:
    result["dimstyles_error"] = traceback.format_exc()[:500]
log("dimstyles done")
save()

# 选择集按类型统计
for nm in list(doc.SelectionSets):
    try:
        nm.Delete()
    except Exception:
        pass
counts = {}
types = ["DIMENSION", "TEXT", "MTEXT", "TOLERANCE", "LEADER", "INSERT", "LINE", "CIRCLE",
         "ARC", "LWPOLYLINE", "POLYLINE", "SPLINE", "ELLIPSE", "HATCH", "SOLID", "POINT",
         "ACAD_PROXY_ENTITY", "3DFACE", "ATTRIB", "ATTDEF", "ACAD_TABLE", "MLEADER"]
for typ in types:
    try:
        ss = doc.SelectionSets.Add("AUD_" + typ)
        ss.Select(5, None, None, 0, typ)  # acSelectionSetAll
        counts[typ] = int(ss.Count)
        if typ in ("DIMENSION", "MTEXT", "TEXT", "TOLERANCE", "LEADER", "INSERT", "ACAD_PROXY_ENTITY", "HATCH", "SOLID"):
            bylayer = {}
            for i in range(ss.Count):
                try:
                    ln = str(ss.Item(i).Layer)
                except Exception:
                    ln = "<err>"
                bylayer[ln] = bylayer.get(ln, 0) + 1
            result.setdefault("by_layer", {})[typ] = dict(sorted(bylayer.items(), key=lambda kv: -kv[1]))
        log("type %s count=%s" % (typ, ss.Count))
        ss.Delete()
    except Exception as exc:
        counts[typ] = "ERR:" + str(exc)[:100]
        log("type %s ERR %s" % (typ, exc))
result["type_counts"] = counts
save()

# DIMENSION 样本（前 40 + 文本替代非空统计）
try:
    ss = doc.SelectionSets.Add("AUD_DIMTEXT")
    ss.Select(5, None, None, 0, "DIMENSION")
    dims = []
    override_nonempty = 0
    for i in range(ss.Count):
        e = ss.Item(i)
        try:
            ov = str(safe(e, "TextOverride", "") or "")
            if ov:
                override_nonempty += 1
            if len(dims) < 40:
                dims.append({
                    "layer": str(safe(e, "Layer", "")),
                    "measurement": num(safe(e, "Measurement", None)),
                    "text_override": ov[:40],
                    "style": str(safe(e, "StyleName", "")),
                    "color": safe(e, "Color"),
                    "text_height": num(safe(e, "TextHeight", None)),
                })
        except Exception:
            pass
    ss.Delete()
    result["dims_total"] = int(ss_count := 0) if False else len(dims)
    result["dims_total"] = counts.get("DIMENSION")
    result["dims_override_nonempty"] = override_nonempty
    result["dims_sample"] = dims
except Exception as exc:
    result["dims_error"] = traceback.format_exc()[:500]
log("dims done override_nonempty=%s" % result.get("dims_override_nonempty"))
save()

# MTEXT 样本（前 25 条）
try:
    ss = doc.SelectionSets.Add("AUD_MTEXT")
    ss.Select(5, None, None, 0, "MTEXT")
    mts = []
    for i in range(min(ss.Count, 25)):
        e = ss.Item(i)
        mts.append({
            "layer": str(safe(e, "Layer", "")),
            "text": str(safe(e, "TextString", ""))[:120],
            "height": num(safe(e, "Height", None)),
            "style": str(safe(e, "StyleName", "")),
        })
    ss.Delete()
    result["mtext_sample"] = mts
except Exception as exc:
    result["mtext_error"] = traceback.format_exc()[:500]
log("mtext done")
save()

log("ALL COM READ DONE")
logf.close()
