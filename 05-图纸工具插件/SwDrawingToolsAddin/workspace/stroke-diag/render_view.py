import os, sys, time, win32com.client
from PIL import Image
sys.path.insert(0, '.')
import diag

mode = sys.argv[1] if len(sys.argv) > 1 else 'render'

def open_doc(path):
    sw = win32com.client.GetActiveObject('SldWorks.Application')
    doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
    time.sleep(1.0)
    return sw, doc

if mode == 'render':
    path = os.path.abspath(sys.argv[2])
    x1, y1, x2, y2 = [float(v) for v in sys.argv[3:7]]
    out = os.path.abspath(sys.argv[7])
    sw, raw = open_doc(path)
    doc = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_)
    doc.ViewZoomTo2(x1 / 1000.0, y1 / 1000.0, 0.0, x2 / 1000.0, y2 / 1000.0, 0.0)
    time.sleep(0.5)
    bmp = out + '.bmp'
    doc.SaveBMP(bmp, 1600, 1600)
    Image.open(bmp).save(out)
    try: os.remove(bmp)
    except Exception: pass
    sw.CloseDoc(os.path.abspath(path))
    time.sleep(0.5)
    print('rendered', out)
elif mode == 'montage':
    # args: path viewname indexprefix  y? : render view outline + margins as 1800 square
    path = os.path.abspath(sys.argv[2])
    viewname = sys.argv[3]
    out = os.path.abspath(sys.argv[4])
    sw, raw = open_doc(path)
    v = diag.get_view('', viewname)
    o = [x * 1000.0 for x in v.GetOutline()]
    mx = max(8.0, (o[2] - o[0]) * 0.04)
    my = max(8.0, (o[3] - o[1]) * 0.04)
    cx = (o[0] + o[2]) / 2.0; cy = (o[1] + o[3]) / 2.0
    half = max(o[2] - o[0] + 2 * mx, o[3] - o[1] + 2 * my) / 2.0
    doc = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_)
    doc.ViewZoomTo2((cx - half) / 1000.0, (cy - half) / 1000.0, 0.0, (cx + half) / 1000.0, (cy + half) / 1000.0, 0.0)
    time.sleep(0.5)
    bmp = out + '.bmp'
    doc.SaveBMP(bmp, 1600, 1600)
    Image.open(bmp).save(out)
    try: os.remove(bmp)
    except Exception: pass
    sw.CloseDoc(path)
    print('rendered', out, 'center', cx, cy, 'half', half)
