# -*- coding: utf-8 -*-
"""Round2：直接用动态 COM 读取新导出 DWG 实体分布/标注/文字（复用首轮 audit_entities.py 方式）。"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
import pythoncom, win32com.client
from win32com.client import VARIANT, dynamic

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2"
RES = os.path.join(OUT, "entities_audit.json")
DWG = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座.dwg"
result = {}


def log(m):
    print(time.strftime("%H:%M:%S "), m, flush=True)


def save():
    json.dump(result, open(RES, "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)


def dyn(o):
    try:
        return dynamic.Dispatch(o)
    except Exception:
        return o


def num(v):
    try:
        return float(v)
    except Exception:
        return v


pythoncom.CoInitialize()
app = win32com.client.GetActiveObject("AutoCAD.Application.24")
doc = app.ActiveDocument
if str(doc.Name) != "CJ03000218滑座.dwg":
    log("active doc is %r, opening target read-only ..." % str(doc.Name))
    doc = app.Documents.Open(DWG, True)
result["doc"] = str(doc.Name)
result["modelspace_count"] = int(doc.ModelSpace.Count)
result["paperspace_count"] = int(doc.PaperSpace.Count)
log("ms=%s ps=%s" % (result["modelspace_count"], result["paperspace_count"]))
for n in list(doc.SelectionSets):
    try:
        n.Delete()
    except Exception:
        pass

types = ["DIMENSION", "TEXT", "MTEXT", "TOLERANCE", "LEADER", "INSERT", "LINE", "CIRCLE",
         "ARC", "LWPOLYLINE", "POLYLINE", "SPLINE", "ELLIPSE", "HATCH", "SOLID", "POINT",
         "ACAD_PROXY_ENTITY", "3DFACE", "ATTRIB", "ATTDEF", "ACAD_TABLE", "MLEADER"]
counts = {}
bylayer = {}
for typ in types:
    try:
        ss = doc.SelectionSets.Add("R2_" + typ)
        ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
        fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, typ)])
        ss.Select(5, None, None, ft, fd)
        counts[typ] = int(ss.Count)
        bl = {}
        for i in range(ss.Count):
            try:
                ln = str(dyn(ss.Item(i)).Layer)
            except Exception:
                ln = "<err>"
            bl[ln] = bl.get(ln, 0) + 1
        bylayer[typ] = dict(sorted(bl.items(), key=lambda kv: -kv[1]))
        ss.Delete()
        log("%s=%s" % (typ, counts[typ]))
    except Exception as exc:
        counts[typ] = "ERR:" + str(exc)[:120]
        log("%s ERR %s" % (typ, exc))
result["type_counts"] = counts
result["by_layer"] = bylayer
save()

try:
    ss = doc.SelectionSets.Add("R2_DIMS")
    ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
    fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "DIMENSION")])
    ss.Select(5, None, None, ft, fd)
    dims = []
    for i in range(ss.Count):
        e = dyn(ss.Item(i))
        d = {"layer": str(e.Layer), "style": str(e.StyleName)}
        try: d["measurement"] = round(num(e.Measurement), 3)
        except Exception: d["measurement"] = None
        try: d["text_override"] = str(e.TextOverride)[:80]
        except Exception: d["text_override"] = None
        try: d["text_height"] = num(e.TextHeight)
        except Exception: pass
        try: d["color"] = int(e.Color)
        except Exception: pass
        dims.append(d)
    ss.Delete()
    result["dims"] = dims
    log("dims collected %d" % len(dims))
except Exception as exc:
    result["dims_error"] = str(exc)[:200]
save()

try:
    ss = doc.SelectionSets.Add("R2_MTEXT")
    ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
    fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "MTEXT")])
    ss.Select(5, None, None, ft, fd)
    mts = []
    for i in range(ss.Count):
        e = dyn(ss.Item(i))
        m = {"layer": str(e.Layer), "style": str(e.StyleName), "text": str(e.TextString)[:200]}
        try: m["height"] = num(e.Height)
        except Exception: pass
        mts.append(m)
    ss.Delete()
    result["mtexts"] = mts
    log("mtexts collected %d" % len(mts))
except Exception as exc:
    result["mtext_error"] = str(exc)[:200]
save()
log("DONE")
