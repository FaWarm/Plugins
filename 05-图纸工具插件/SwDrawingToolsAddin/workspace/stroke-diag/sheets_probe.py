import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client
path = os.path.abspath(sys.argv[1])
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
d = diag.mod.IDrawingDoc(sw.ActiveDoc._oleobj_)
print('sheets', d.GetSheetCount())
names = d.GetSheetNames()
print('names', names)
for nm in names:
    d.ActivateSheet(nm)
    time.sleep(0.3)
    sh = d.GetCurrentSheet()
    props = sh.GetProperties() if callable(sh.GetProperties) else sh.GetProperties
    print('== sheet', nm, 'props', [round(x*1000,1) for x in props])
    vps = sh.GetViews()
    if len(vps) == 1 and isinstance(vps[0], tuple): vps = vps[0]
    for vp in vps:
        v = diag.mod.IView(vp._oleobj_)
        try: vn = v.Name
        except Exception: vn = '?'
        pos = v.GetPosition()
        outl = v.GetOutline()
        print('   view', vn, 'pos', round(pos[0]*1000,1), round(pos[1]*1000,1), 'outline', [round(x*1000,1) for x in outl])
d.ActivateSheet(names[0])
sw.CloseDoc(path)
