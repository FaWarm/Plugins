# -*- coding: utf-8 -*-
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom, win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController
DWG = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2\fixed\CJ03000218滑座.dwg"
c = CADController(); ex = c.executor
def run():
    if not c.is_running() and not c.start_cad(): raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(DWG, read_only=True): raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    print("doc", doc.Name)
    for name in ("21E",):
        try:
            e = dynamic.Dispatch(doc.HandleToObject(name))
            print("obj", e.ObjectName, e.EntityName, "layer", e.Layer, "vis", e.Visible)
            props = ["StyleName","TextOverride","TextHeight","Color","TrueColor","Linetype","Lineweight","PlotStyleName","ScaleFactor","VerticalTextPosition","HorizontalTextPosition","DimensionLineColor","ExtensionLineColor","TextColor","ArrowheadSize","TextGap","DimLineSuppress","TextPosition","TextRotation","DimensionLineWeight"]
            for p in props:
                try:
                    v = getattr(e,p)
                    print("  ", p, v if isinstance(v,(int,float,str,bool)) else tuple(v))
                except Exception as ex2:
                    print("  ", p, "ERR", ex2)
            # try block content
            try:
                blk = e.Block
                print("  block", blk.Name, blk.Count)
                for i in range(blk.Count):
                    o = dynamic.Dispatch(blk.Item(i))
                    print("     item", i, o.EntityName, o.Layer, getattr(o,'TextString',''))
            except Exception as ex2:
                print("  block ERR", ex2)
            # zoom to it
            try:
                doc.SetVariable("CMDECHO", 0)
                doc.SendCommand("_.ZOOM\n_Object\n" + "(handent \"21E\")\n\n")
            except Exception as ex2:
                print("   zoomcmd err", ex2)
        except Exception as ex2:
            print("handle err", ex2)
    # list layers off? and count dims displayed via viewport?
    print("regen", doc.Regen(1))
    time.sleep(0.5)
    try:
        ss = doc.SelectionSets.Add("DBG_DIM2")
        ft = VARIANT = __import__("win32com.client", fromlist=["VARIANT"]).VARIANT
        import pythoncom as pc
        s = ss.Select(5, None, None, ft(pc.VT_ARRAY|pc.VT_I2,[0]), ft(pc.VT_ARRAY|pc.VT_VARIANT,[ft(pc.VT_BSTR,"DIMENSION")]))
        print("dims selected", ss.Count)
        # try get first dim handle
        print("first handle", ss.Item(0).Handle)
        ss.Delete()
    except Exception as e3:
        print("ss err", e3)
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
