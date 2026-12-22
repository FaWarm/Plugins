import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client

path = os.path.abspath(sys.argv[1])
mode = sys.argv[2] if len(sys.argv) > 2 else 'get'
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
d = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_)
dd = diag.mod.IDrawingDoc(sw.ActiveDoc._oleobj_)
vps = dd.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]
for vp in vps:
    v = diag.mod.IView(vp._oleobj_)
    try:
        nm = v.Name
    except Exception:
        nm = '?'
    if nm == '剖面视图 C-C':
        print('before pos', v.Position, 'outline', [round(x * 1000, 1) for x in v.GetOutline()])
        if mode == 'move':
            v.Position = (0.6, 0.4)
            time.sleep(0.6)
            print('after pos', v.Position, 'outline', [round(x * 1000, 1) for x in v.GetOutline()])
            d.EditRebuild3()
            time.sleep(0.5)
            print('rebuild pos', v.Position, 'outline', [round(x * 1000, 1) for x in v.GetOutline()])
sw.CloseDoc(path)
