import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client

path = os.path.abspath(sys.argv[1])
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
dd = diag.mod.IDrawingDoc(sw.ActiveDoc._oleobj_)
vps = dd.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]
print('view count', len(vps))
for vp in vps:
    v = diag.mod.IView(vp._oleobj_)
    try:
        nm = v.Name
    except Exception:
        nm = '?'
    try:
        pos = v.Position
    except Exception as e:
        pos = str(e)
    try:
        outl = v.GetOutline()
    except Exception as e:
        outl = str(e)
    print('VIEW', nm, '| pos', pos, '| outline', [round(x * 1000, 1) for x in outl] if not isinstance(outl, str) else outl)
sw.CloseDoc(path)
