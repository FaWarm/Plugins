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
    print("doc", doc.Name, "blocks", doc.Blocks.Count)
    names = []
    for i in range(doc.Blocks.Count):
        try: names.append(str(dynamic.Dispatch(doc.Blocks.Item(i)).Name))
        except Exception as e: names.append("ERR")
    print("sample names", names[:20])
    print("has _D", "_D" in names, "has _D_1", "_D_1" in names)
    for bn in ("_D","_D_1"):
        if bn in names:
            b = dynamic.Dispatch(doc.Blocks.Item(bn))
            print(bn, "count", b.Count)
            for j in range(min(8, b.Count)):
                o = dynamic.Dispatch(b.Item(j))
                info={}
                for p in ("ObjectName","Layer","Color","Visible"):
                    try: info[p]=getattr(o,p)
                    except Exception as e: info[p]="ERR"
                print("   ", j, info)
    print("close", c.close_drawing(save=False))
try: ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
