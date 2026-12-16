# -*- coding: utf-8 -*-
"""排查 DWG To PDF.pc3 纸张实际输出尺寸：对比不同设备/纸张/ConfigName。"""
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom, win32com.client
from win32com.client import VARIANT, dynamic
from cadctrl.controller import CADController
from pypdf import PdfReader

OUT = os.path.dirname(os.path.abspath(__file__))
DWG = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2\fixed\CJ03000218滑座.dwg"
c = CADController()
ex = c.executor


def log(m):
    print(time.strftime("%H:%M:%S "), m, flush=True)


def pdfdim(p):
    try:
        r = PdfReader(p)
        b = r.pages[0].mediabox
        return "%d pages, %.1f x %.1f mm" % (len(r.pages), float(b.width) * 25.4 / 72, float(b.height) * 25.4 / 72)
    except Exception as exc:
        return "ERR " + str(exc)[:80]


def run():
    if not c.is_running() and not c.start_cad():
        raise RuntimeError("start_cad failed")
    if not c.open_drawing(DWG, read_only=True):
        raise RuntimeError("open failed: " + str(c.last_error))
    time.sleep(1.0)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    layout = dynamic.Dispatch(doc.ActiveLayout)
    log("ConfigName=%r PaperUnits=%s media=%s" % (layout.ConfigName, layout.PaperUnits, layout.CanonicalMediaName))
    try:
        devs = list(layout.GetPlotDeviceNames())
        log("devices: %s" % [d for d in devs if "PDF" in d.upper()])
    except Exception as exc:
        log("GetPlotDeviceNames err %r" % exc)
    plot = dynamic.Dispatch(doc.Plot)
    plot.QuietErrorMode = True
    cases = [
        ("dwg_pdf_a0_noCfg", "DWG To PDF.pc3", "ISO_A0_(1189.00_x_841.00_MM)", False),
        ("dwg_pdf_a0_cfg", "DWG To PDF.pc3", "ISO_A0_(1189.00_x_841.00_MM)", True),
        ("dwg_pdf_a1_noCfg", "DWG To PDF.pc3", "ISO_A1_(841.00_x_594.00_MM)", False),
        ("gdoc_pdf_a0_noCfg", "AutoCAD PDF (General Documentation).pc3", "ISO_A0_(1189.00_x_841.00_MM)", False),
    ]
    for tag, dev, media, setcfg in cases:
        try:
            if setcfg:
                layout.ConfigName = dev
            layout.CanonicalMediaName = media
            layout.SetWindowToPlot(VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [0.0, 0.0]),
                                   VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [5945.0, 4205.0]))
            layout.PlotType = 4
            layout.CenterPlot = True
            layout.UseStandardScale = False
            layout.SetCustomScale(1.0, 5.0)
            layout.PlotWithLineweights = True
            out = os.path.join(OUT, "pp_" + tag + ".pdf")
            if os.path.exists(out):
                os.remove(out)
            plot.PlotToFile(out, dev)
            for _ in range(40):
                if os.path.exists(out) and os.path.getsize(out) > 100:
                    break
                time.sleep(0.5)
            log("%s -> %s (%s bytes)" % (tag, pdfdim(out), os.path.getsize(out) if os.path.exists(out) else 0))
        except Exception as exc:
            log("%s ERR %s" % (tag, str(exc)[:120]))
    log("close -> %s" % c.close_drawing(save=False))
    log("DONE")


try:
    ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
