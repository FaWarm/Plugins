# -*- coding: utf-8 -*-
"""修复后完整复验：AutoCAD 只读打开 fixed DWG，图层读回 + 实体审计 + 截图 + A0 1:5 PDF。"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom, win32com.client
from win32com.client import VARIANT, dynamic
from cadctrl.controller import CADController

ROOT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2"
FIX = os.path.join(ROOT, "fixed")
DWG = os.path.join(FIX, "CJ03000218滑座.dwg")
c = CADController()
ex = c.executor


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


def save_json(name, data):
    json.dump(data, open(os.path.join(FIX, name), "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)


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
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dyn(app.ActiveDocument)
    log("doc=%s" % doc.Name)

    # 1) layers readback
    layers = []
    errs = 0
    for i in range(doc.Layers.Count):
        l = dyn(doc.Layers.Item(i))
        d = {}
        for prop in ("Name", "Color", "Linetype", "Lineweight", "LayerOn", "Freeze", "Lock"):
            try:
                d[prop] = getattr(l, prop)
            except Exception as exc:
                d[prop] = "ERR:" + str(exc)[:80]
                errs += 1
        layers.append(d)
    save_json("layers_raw.json", layers)
    log("layers=%d read_errs=%d" % (len(layers), errs))
    for d in layers:
        log("  layer %s" % d)

    # 2) entity audit
    result = {"doc": str(doc.Name),
              "modelspace_count": int(doc.ModelSpace.Count),
              "paperspace_count": int(doc.PaperSpace.Count)}
    log("ms=%s ps=%s" % (result["modelspace_count"], result["paperspace_count"]))
    for n in list(doc.SelectionSets):
        try:
            n.Delete()
        except Exception:
            pass
    types = ["DIMENSION", "TEXT", "MTEXT", "TOLERANCE", "LEADER", "MLEADER", "INSERT", "LINE", "CIRCLE",
             "ARC", "LWPOLYLINE", "POLYLINE", "SPLINE", "ELLIPSE", "HATCH", "SOLID", "POINT",
             "ACAD_PROXY_ENTITY", "3DFACE", "ATTRIB", "ATTDEF", "ACAD_TABLE"]
    counts, bylayer = {}, {}
    for typ in types:
        try:
            ss = select_all(doc, "VF_" + typ, typ)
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
        except Exception as exc:
            counts[typ] = "ERR:" + str(exc)[:120]
    result["type_counts"] = counts
    result["by_layer"] = bylayer
    log("type_counts=%s" % counts)

    for typ, key in (("DIMENSION", "dims"), ("MTEXT", "mtexts"), ("LEADER", "leaders")):
        try:
            ss = select_all(doc, "VF_" + key, typ)
            items = []
            for i in range(ss.Count):
                e = dyn(ss.Item(i))
                it = {"layer": str(e.Layer)}
                if typ == "DIMENSION":
                    it["style"] = str(e.StyleName)
                    try: it["measurement"] = round(num(e.Measurement), 3)
                    except Exception: pass
                    try: it["text_override"] = str(e.TextOverride)[:80]
                    except Exception: pass
                    try: it["text_height"] = num(e.TextHeight)
                    except Exception: pass
                    try: it["color"] = int(e.Color)
                    except Exception: pass
                elif typ == "MTEXT":
                    it["style"] = str(e.StyleName)
                    it["text"] = str(e.TextString)[:120]
                    try: it["height"] = num(e.Height)
                    except Exception: pass
                    try: it["color"] = int(e.Color)
                    except Exception: pass
                else:
                    try: it["color"] = int(e.Color)
                    except Exception: pass
                items.append(it)
            ss.Delete()
            result[key] = items
            log("%s collected %d" % (key, len(items)))
        except Exception as exc:
            result[key + "_error"] = str(exc)[:200]
    save_json("entities_audit.json", result)

    # 3) screenshots
    def shot(name):
        data = c.screenshot()
        p = os.path.join(FIX, name)
        open(p, "wb").write(data)
        log("shot %s (%d bytes)" % (name, len(data)))

    try:
        log("zoom_extents -> %s" % c.zoom_extents())
        time.sleep(1.0)
        shot("fixed_full.png")
        log("zoom title -> %s" % c.zoom_window(4650, 0, 5945, 600))
        time.sleep(0.8)
        shot("fixed_title.png")
        log("zoom tech -> %s" % c.zoom_window(3900, 250, 5945, 1500))
        time.sleep(0.8)
        shot("fixed_tech.png")
        log("zoom dims -> %s" % c.zoom_window(1700, 1700, 3000, 2700))
        time.sleep(0.8)
        shot("fixed_dims.png")
        log("zoom left table -> %s" % c.zoom_window(0, 2700, 900, 4205))
        time.sleep(0.8)
        shot("fixed_lefttable.png")
    except Exception as exc:
        log("screenshot err %r" % exc)

    # 4) PDF A0 1:5
    try:
        pdf = os.path.join(FIX, "CJ03000218滑座.pdf")
        info = c.plot_pdf(pdf, paper="A0", scale="1:5", window=(0.0, 0.0, 5945.0, 4205.0), landscape=True)
        log("plot_pdf -> %s" % info)
    except Exception as exc:
        log("plot_pdf err %r" % exc)

    log("close -> %s" % c.close_drawing(save=False))
    log("DONE")


try:
    ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
