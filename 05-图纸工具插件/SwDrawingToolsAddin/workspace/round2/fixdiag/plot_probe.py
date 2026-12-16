# -*- coding: utf-8 -*-
"""探测 DWG To PDF.pc3 的可用纸张名，并试打 A0 横向窗口 1:5 PDF。"""
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom, win32com.client
from win32com.client import VARIANT, dynamic
from cadctrl.controller import CADController

OUT = os.path.dirname(os.path.abspath(__file__))
DWG = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2\fixed\CJ03000218滑座.dwg"
c = CADController()
ex = c.executor


def log(m):
    print(time.strftime("%H:%M:%S "), m, flush=True)


def run():
    if not c.is_running() and not c.start_cad():
        raise RuntimeError("start_cad failed: " + str(c.last_connect_error))
    if not c.open_drawing(DWG, read_only=True):
        raise RuntimeError("open failed: " + str(c.last_error))
    time.sleep(1.0)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    try:
        doc = dynamic.Dispatch(app.ActiveDocument)
        _ = doc.Name
    except Exception as exc:
        log("dynamic ActiveDocument failed (%r), fallback c.doc" % exc)
        doc = c.doc
    log("doc=%s" % doc.Name)
    layout = dynamic.Dispatch(doc.ActiveLayout)
    log("ConfigName=%s" % layout.ConfigName)
    log("CanonicalMediaName(before)=%s rotation=%s" % (layout.CanonicalMediaName, layout.PlotRotation))
    try:
        names = layout.GetCanonicalMediaNames()
        log("media count=%d" % len(names))
        for n in names:
            try:
                loc = layout.GetLocaleMediaName(n)
            except Exception:
                loc = ""
            if "A0" in n.upper() or "A1" in n.upper() or "A2" in n.upper():
                log("  %s | %s" % (n, loc))
    except Exception as exc:
        log("GetCanonicalMediaNames err %r" % exc)
    # try set A0 landscape directly
    target = "ISO_A0_(1189.00_x_841.00_MM)"
    names = list(layout.GetCanonicalMediaNames())
    if target not in names:
        target = next((n for n in names if n.upper().startswith("ISO_A0_")), None)
    log("target media=%s" % target)
    if target:
        for label, fn in [
            ("media", lambda: setattr(layout, "CanonicalMediaName", target)),
            ("rotation", lambda: setattr(layout, "PlotRotation", 0)),
            ("window", lambda: layout.SetWindowToPlot(
                VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [0.0, 0.0]),
                VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [5945.0, 4205.0]))),
            ("plottype=4", lambda: setattr(layout, "PlotType", 4)),
            ("center", lambda: setattr(layout, "CenterPlot", True)),
            ("stdscale", lambda: (setattr(layout, "UseStandardScale", False), layout.SetCustomScale(1.0, 5.0))),
            ("lw", lambda: setattr(layout, "PlotWithLineweights", True)),
            ("styles", lambda: setattr(layout, "PlotWithPlotStyles", True)),
        ]:
            try:
                fn()
                log("  %s OK -> media=%s rot=%s type=%s" % (label, layout.CanonicalMediaName, layout.PlotRotation, layout.PlotType))
            except Exception as exc:
                log("  %s ERR %r" % (label, exc))
        plot = dynamic.Dispatch(doc.Plot)
        plot.QuietErrorMode = True
        out = os.path.join(OUT, "probe_a0.pdf")
        if os.path.exists(out):
            os.remove(out)
        plot.PlotToFile(out, "DWG To PDF.pc3")
        for _ in range(40):
            if os.path.exists(out) and os.path.getsize(out) > 100:
                break
            time.sleep(0.5)
        log("pdf exists=%s size=%s" % (os.path.exists(out), os.path.getsize(out) if os.path.exists(out) else 0))
    log("close -> %s" % c.close_drawing(save=False))
    log("DONE")


try:
    ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
