# -*- coding: utf-8 -*-
"""复验字体优先修复后的 DWG：AutoCAD 只读打开，读回 TextStyle/DimStyle 字体，截图并导出 PDF。"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController

OUT = os.path.dirname(os.path.abspath(__file__))
DWG = os.path.join(OUT, "CJ03000218滑座.dwg")
PDF = os.path.join(OUT, "CJ03000218滑座.pdf")
c = CADController()
ex = c.executor


def log(*a):
    print(*a, flush=True)


def dyn(o):
    try:
        return dynamic.Dispatch(o)
    except Exception:
        return o


def run():
    if not c.is_running() and not c.start_cad():
        raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(DWG, read_only=True):
        raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dyn(app.ActiveDocument)
    log("doc", doc.Name)
    styles = []
    for i in range(doc.TextStyles.Count):
        st = dyn(doc.TextStyles.Item(i))
        d = {"name": str(st.Name)}
        for p in ("FontFile", "BigFontFile", "Height", "Width"):
            try:
                d[p] = getattr(st, p)
            except Exception as exc:
                d[p] = "ERR:" + str(exc)[:60]
        styles.append(d)
    dstyles = []
    for i in range(doc.DimStyles.Count):
        ds = dyn(doc.DimStyles.Item(i))
        d = {"name": str(ds.Name)}
        for p in ("TextStyle", "TextHeight", "DimScale"):
            try:
                d[p] = getattr(ds, p)
            except Exception as exc:
                d[p] = "ERR:" + str(exc)[:60]
        dstyles.append(d)
    json.dump({"styles": styles, "dimstyles": dstyles},
              open(os.path.join(OUT, "styles_audit.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    log("styles:")
    for d in styles:
        log(" ", d)
    log("dimstyles:", [(d["name"], d.get("TextStyle")) for d in dstyles[:6]])
    # 实体审计：样式使用
    import pythoncom
    from win32com.client import VARIANT
    ss = doc.SelectionSets.Add("VF_DIM_FONT")
    ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
    fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "DIMENSION")])
    ss.Select(5, None, None, ft, fd)
    log("dims", ss.Count)
    used = {}
    for i in range(ss.Count):
        e = dyn(ss.Item(i))
        try:
            nm = str(e.StyleName)
        except Exception:
            nm = "?"
        used[nm] = used.get(nm, 0) + 1
    log("dim style usage", used)
    ss.Delete()
    try:
        log("zoom_extents", c.zoom_extents())
        time.sleep(1.0)
        open(os.path.join(OUT, "fontfix_full.png"), "wb").write(c.screenshot())
        log("zoom dims", c.zoom_window(2400, 2800, 3000, 3300))
        time.sleep(0.8)
        open(os.path.join(OUT, "fontfix_dim.png"), "wb").write(c.screenshot())
        log("zoom tech", c.zoom_window(3900, 250, 5945, 1500))
        time.sleep(0.8)
        open(os.path.join(OUT, "fontfix_tech.png"), "wb").write(c.screenshot())
    except Exception as exc:
        log("shot err", repr(exc))
    try:
        info = c.plot_pdf(PDF, paper="A0", scale="1:5", window=(0.0, 0.0, 5945.0, 4205.0), landscape=True)
        log("plot_pdf", info)
    except Exception as exc:
        log("plot err", repr(exc))
    log("close", c.close_drawing(save=False))
    log("DONE")


try:
    ex.submit(run)
except Exception:
    import traceback
    traceback.print_exc()
