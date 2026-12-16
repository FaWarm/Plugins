# -*- coding: utf-8 -*-
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController
path = sys.argv[1]
c = CADController(); ex = c.executor
def run():
    if not c.is_running() and not c.start_cad(): raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(path, read_only=True): raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    print("doc", doc.Name, "ms", doc.ModelSpace.Count, "dims?")
    for h in ("21E",):
        try:
            e = dynamic.Dispatch(doc.HandleToObject(h))
            print("obj", e.ObjectName, "handle", e.Handle, "layer", e.Layer, "vis", e.Visible)
            for p in ("StyleName","TextOverride","TextHeight","Color","Linetype","Lineweight","PlotStyleName","ScaleFactor","VerticalTextPosition","HorizontalTextPosition","DimensionLineColor","ExtensionLineColor","TextColor","ArrowheadSize","TextGap","TextPosition","TextRotation","DimensionLineWeight","Measurement","ExtLine1Suppress","ExtLine2Suppress","CenterMarkSize","PrimaryUnitsPrecision","AngularUnitsPrecision"):
                try:
                    v = getattr(e,p)
                    print("  ", p, v if isinstance(v,(int,float,str,bool)) else str(v)[:80])
                except Exception as ex2:
                    print("  ", p, "ERR")
            try:
                print("  bbox", tuple(e.GetBoundingBox()))
            except Exception as ex2: print("  bbox ERR", ex2)
        except Exception as ex2: print("handle err", ex2)
    lay = dynamic.Dispatch(doc.Layers.Item("08标注层"))
    for p in ("LayerOn","Freeze","Lock","Plottable","Color","Linetype","Lineweight","Transparency","ViewportDefault","TrueColor"):
        try: print("layer08", p, getattr(lay,p))
        except Exception as ex2: print("layer08", p, "ERR")
    # check blocks count and _D content
    try:
        b=dynamic.Dispatch(doc.Blocks.Item("_D"))
        print("_D count", b.Count)
    except Exception as ex2: print("_D err", ex2)
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
