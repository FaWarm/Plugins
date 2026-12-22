import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client
from PIL import Image

path = os.path.abspath(sys.argv[1])
outdir = os.path.abspath(sys.argv[2])
shift = float(sys.argv[3])
viewname = sys.argv[4]
os.makedirs(outdir, exist_ok=True)
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
d = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_)
dd = diag.mod.IDrawingDoc(sw.ActiveDoc._oleobj_)
vps = dd.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]
target = None
for vp in vps:
    v = diag.mod.IView(vp._oleobj_)
    try:
        nm = v.Name
    except Exception:
        nm = ''
    if nm == viewname:
        target = v
        break
print('found', target is not None)
try:
    pos = target.GetPosition()
except Exception:
    pos = target.Position
print('old pos', pos)
target.Position = (pos[0] + shift / 1000.0, pos[1])
time.sleep(0.5)
print('new outline', [round(x * 1000, 1) for x in target.GetOutline()])
shots = [('vCC_RD9', -633.97 + shift, 247.86, 8), ('vCC_RD5', -633.99 + shift, 255.68, 8), ('vCC_full', -568 + shift, 296.6, 130)]
for name, x, y, half in shots:
    d.ViewZoomTo2((x - half) / 1000.0, (y - half) / 1000.0, 0.0, (x + half) / 1000.0, (y + half) / 1000.0, 0.0)
    time.sleep(0.4)
    bmp = os.path.join(outdir, name + '.bmp')
    png = os.path.join(outdir, name + '.png')
    ok = d.SaveBMP(bmp, 800, 800)
    print(name, ok)
    if ok:
        Image.open(bmp).save(png)
        os.remove(bmp)
sw.CloseDoc(path)
