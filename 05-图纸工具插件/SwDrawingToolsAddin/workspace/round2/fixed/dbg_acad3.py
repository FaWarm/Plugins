# -*- coding: utf-8 -*-
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom, win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController
DWG = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2\fixed\CJ03000218滑座.dwg"
OUT = os.path.dirname(DWG)
c = CADController(); ex = c.executor
def run():
    if not c.is_running() and not c.start_cad(): raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(DWG, read_only=True): raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    print("doc", doc.Name)
    print("zoom", c.zoom_window(2450, 2820, 2850, 3220)); time.sleep(1.0)
    open(os.path.join(OUT,"dbg_acad_z2.png"),"wb").write(c.screenshot()); print("shot1")
    # LISP: print entget of 21E and update/regen
    try:
        lisp = '(progn (setq e (handent "21E")) (princ (strcat "\nENT:" (vl-prin1-to-string (entget e)))) (command "_.DIMREGEN") (princ))'
        print("lisp", doc.SendCommand(lisp + "\n"))
    except Exception as ex:
        print("lisp err", ex)
    try:
        lisp2 = '(progn (setq e (handent "21E")) (command "_.ZOOM" "_O" e "") (princ))'
        doc.SendCommand(lisp2 + "\n")
    except Exception as ex:
        print("lisp2 err", ex)
    time.sleep(1.0)
    open(os.path.join(OUT,"dbg_acad_z3.png"),"wb").write(c.screenshot()); print("shot2")
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
