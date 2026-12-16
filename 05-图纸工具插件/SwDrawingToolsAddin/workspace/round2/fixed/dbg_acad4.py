# -*- coding: utf-8 -*-
import os, sys, time, json
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController
DWG = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2\fixed\CJ03000218滑座.dwg"
OUT = os.path.dirname(DWG)
EI = os.path.join(OUT,"dbg_entget.txt")
c = CADController(); ex = c.executor
def run():
    if not c.is_running() and not c.start_cad(): raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(DWG, read_only=True): raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    if os.path.exists(EI): os.remove(EI)
    lisp = '(progn (setq f (open "%s" "w")) (prin1 (entget (handent "21E")) f) (close f) (princ))' % EI.replace("\\","/")
    doc.SendCommand(lisp + "\n")
    # also dimensions count and sample via lisp
    EI2 = EI.replace(".txt","_dims.txt")
    lisp2 = ('(progn (setq f (open "%s" "w") ss (ssget "_X" (list (cons 0 "DIMENSION"))) i 0) '
             '(repeat (min 5 (sslength ss)) (prin1 (entget (ssname ss i)) f) (terpri f) (setq i (1+ i))) '
             '(close f) (princ))') % EI2.replace("\\","/")
    doc.SendCommand(lisp2 + "\n")
    time.sleep(1.0)
    print("exists", os.path.exists(EI), os.path.getsize(EI) if os.path.exists(EI) else 0)
    if os.path.exists(EI):
        print(open(EI,encoding="utf-8",errors="replace").read()[:4000])
    print("dims file", os.path.exists(EI2), os.path.getsize(EI2) if os.path.exists(EI2) else 0)
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
