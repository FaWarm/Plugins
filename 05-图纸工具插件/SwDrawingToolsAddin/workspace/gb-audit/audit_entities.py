# -*- coding: utf-8 -*-
"""AutoCAD COM 读取实体分布、标注与文字样本（选择集 + 动态分发）。"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
import pythoncom, win32com.client
from win32com.client import VARIANT, dynamic

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit"
RES = os.path.join(OUT, "cad_entities.json")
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
        ss = doc.SelectionSets.Add("A2_" + typ)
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

# DIMENSION 全量
try:
    ss = doc.SelectionSets.Add("A2_DIMS")
    ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
    fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "DIMENSION")])
    ss.Select(5, None, None, ft, fd)
    dims = []
    for i in range(ss.Count):
        e = dyn(ss.Item(i))
        d = {"layer": str(e.Layer), "style": str(e.StyleName)}
        try: d["measurement"] = round(num(e.Measurement), 3)
        except Exception: d["measurement"] = None
        try: d["text_override"] = str(e.TextOverride)[:60]
        except Exception: d["text_override"] = None
        try: d["text_height"] = num(e.TextHeight)
        except Exception: pass
        try: d["color"] = int(e.Color)
        except Exception: pass
        try: d["dimstyle"] = str(e.DimensionStyle)
        except Exception: pass
        dims.append(d)
    ss.Delete()
    result["dims"] = dims
    log("dims collected %d" % len(dims))
except Exception as exc:
    result["dims_error"] = str(exc)[:200]
save()

# MTEXT 全量（内容、高度、样式、图层、位置）
try:
    ss = doc.SelectionSets.Add("A2_MTEXT")
    ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
    fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "MTEXT")])
    ss.Select(5, None, None, ft, fd)
    mts = []
    for i in range(ss.Count):
        e = dyn(ss.Item(i))
        m = {"layer": str(e.Layer), "style": str(e.StyleName), "text": str(e.TextString)[:200]}
        try: m["height"] = num(e.Height)
        except Exception: pass
        try:
            ip = e.InsertionPoint
            m["pos"] = [round(num(ip[0]), 1), round(num(ip[1]), 1)]
        except Exception: pass
        mts.append(m)
    ss.Delete()
    result["mtexts"] = mts
    log("mtexts collected %d" % len(mts))
except Exception as exc:
    result["mtext_error"] = str(exc)[:200]
save()
log("DONE")
