# -*- coding: utf-8 -*-
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController
path = sys.argv[1]; outp = sys.argv[2]
c = CADController(); ex = c.executor
def run():
    if not c.is_running() and not c.start_cad(): raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(path, read_only=True): raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    print("zoom", c.zoom_window(2450, 2820, 2850, 3220)); time.sleep(0.8)
    print("regen", doc.Regen(1)); time.sleep(0.8)
    open(outp,"wb").write(c.screenshot()); print("shot after regen")
    # try LISP entmod touch one dim then regen? modify text override same value
    try:
        doc.SendCommand('(progn (setq e (handent "21E")) (entupd e) (command "_.REGENALL") (princ))\n')
        time.sleep(1.0)
        open(outp.replace(".png","_2.png"),"wb").write(c.screenshot()); print("shot after lisp")
    except Exception as e: print("lisp err", e)
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
