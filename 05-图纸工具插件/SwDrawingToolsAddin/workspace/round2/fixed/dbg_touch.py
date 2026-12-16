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
    if not c.open_drawing(path, read_only=False): raise RuntimeError(str(c.last_error))
    time.sleep(1.2)
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    e = dynamic.Dispatch(doc.HandleToObject("21E"))
    print("before", e.StyleName, e.TextHeight, e.TextOverride)
    for attempt in ("update", "setstyle", "seth"):
        try:
            if attempt == "update":
                try: e.Update(); print("Update() ok")
                except Exception as x: print("Update err", x)
            elif attempt == "setstyle":
                st = e.StyleName; e.StyleName = st; print("StyleName reset")
            elif attempt == "seth":
                e.TextHeight = 25.0; print("TextHeight set")
            doc.Regen(1); time.sleep(0.5)
            c.zoom_window(2450, 2820, 2850, 3220); time.sleep(0.6)
            open(path.replace(".dwg","_%s.png"%attempt),"wb").write(c.screenshot())
            print("shot", attempt)
        except Exception as x:
            print(attempt, "err", x)
    # try LISP DIMREGEN
    try:
        doc.SendCommand('(command "_.DIMREGEN")\n')
        time.sleep(0.8)
        open(path.replace(".dwg","_dimregen.png"),"wb").write(c.screenshot()); print("shot dimregen")
    except Exception as x: print("lisp err", x)
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
