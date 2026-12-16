# -*- coding: utf-8 -*-
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom, win32com.client
from win32com.client import VARIANT, dynamic
from cadctrl.controller import CADController
DWG = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2\fixed\CJ03000218滑座.dwg"
c = CADController(); ex = c.executor
def run():
    if not c.is_running() and not c.start_cad():
        raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(DWG, read_only=True):
        raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    print("doc", doc.Name, "ms", doc.ModelSpace.Count)
    lay = dynamic.Dispatch(doc.Layers.Item("08标注层"))
    for p in ("LayerOn","Freeze","Lock","Plottable","Color","Linetype","Lineweight"):
        try: print("layer08", p, getattr(lay,p))
        except Exception as e: print("layer08", p, "ERR", e)
    ss = doc.SelectionSets.Add("DBG_DIM")
    ft = VARIANT(pythoncom.VT_ARRAY|pythoncom.VT_I2, [0])
    fd = VARIANT(pythoncom.VT_ARRAY|pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "DIMENSION")])
    ss.Select(5, None, None, ft, fd)
    print("dims", ss.Count)
    for i in range(min(8, ss.Count)):
        e = dynamic.Dispatch(ss.Item(i))
        info = {}
        for p in ("Layer","Visible","StyleName","Measurement","TextOverride","Color","Linetype","Lineweight","PlotStyleName","DimLineSuppress","TextPosition","ExtLine1Point","ExtLine2Point","TextHeight"):
            try:
                v = getattr(e, p)
                info[p] = v if isinstance(v,(int,float,str,bool)) else tuple(v)
            except Exception as ex2:
                info[p] = "ERR:"+str(ex2)[:40]
        print("dim", i, info)
    ss.Delete()
    print("zoom", c.zoom_window(2400, 2800, 3000, 3300))
    time.sleep(1.0)
    open(os.path.join(os.path.dirname(DWG), "dbg_acad_dim.png"), "wb").write(c.screenshot())
    print("shot saved")
    print("close", c.close_drawing(save=False))
try:
    ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
