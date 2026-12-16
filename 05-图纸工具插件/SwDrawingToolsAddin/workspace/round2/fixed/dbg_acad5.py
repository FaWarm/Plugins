# -*- coding: utf-8 -*-
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController
path = sys.argv[1]
out = sys.argv[2]
c = CADController(); ex = c.executor
def run():
    if not c.is_running() and not c.start_cad(): raise RuntimeError(str(c.last_connect_error))
    if not c.open_drawing(path, read_only=True): raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    print("doc", doc.Name, "layers", doc.Layers.Count)
    print("zoom", c.zoom_window(2450, 2820, 2850, 3220)); time.sleep(1.0)
    open(out,"wb").write(c.screenshot()); print("shot", out)
    # lisp query block and dim count/visible
    f = out.replace(".png",".txt")
    if os.path.exists(f): os.remove(f)
    lisp = ('(progn (setq f (open "%s" "w")) '
            '(prin1 (tblsearch "BLOCK" "_D") f) (terpri f) '
            '(setq e (handent "21E")) (prin1 (if e (entget e) nil) f) (terpri f) '
            '(setq ss (ssget "_X" (list (cons 0 "DIMENSION")))) (prin1 (if ss (sslength ss) 0) f) (terpri f) '
            '(setq lay (tblsearch "LAYER" "08标注层")) (prin1 lay f) (terpri f) '
            '(close f) (princ))') % f.replace("\\","/")
    doc.SendCommand(lisp + "\n")
    time.sleep(1.2)
    if os.path.exists(f):
        print(open(f,encoding="utf-8",errors="replace").read()[:3000])
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
