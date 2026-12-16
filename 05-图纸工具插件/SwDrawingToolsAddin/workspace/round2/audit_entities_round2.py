# -*- coding: utf-8 -*-
"""Round2：AutoCAD COM 读取新导出 DWG 的实体分布/标注/文字统计（只读）。"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom
from win32com.client import VARIANT, dynamic
from cadctrl.controller import CADController

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2"
DWG = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座.dwg"
c = CADController()
ex = c.executor
result = {}


def log(m):
    print(time.strftime("%H:%M:%S "), m, flush=True)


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


def select_all(doc, name, typ):
    ss = doc.SelectionSets.Add(name)
    ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
    fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, typ)])
    ss.Select(5, None, None, ft, fd)
    return ss


def run():
    if not c.is_running() and not c.start_cad():
        raise RuntimeError("start_cad failed: " + str(c.last_connect_error))
    if not c.open_drawing(DWG, read_only=True):
        raise RuntimeError("open failed: " + str(c.last_error))
    doc = c.doc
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
            ss = select_all(doc, "R2_" + typ, typ)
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

    try:
        ss = select_all(doc, "R2_DIMS", "DIMENSION")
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

    try:
        ss = select_all(doc, "R2_MTEXT", "MTEXT")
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
    json.dump(result, open(os.path.join(OUT, "entities_audit.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)
    log("close -> %s" % c.close_drawing(save=False))


try:
    ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
log("AUDIT DONE")
