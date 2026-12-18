import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client
from PIL import Image
path = os.path.abspath(sys.argv[1]); out = os.path.abspath(sys.argv[2])
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
d = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_)
d.ViewZoomtofit2()
time.sleep(0.6)
bmp = out + '.bmp'
ok = d.SaveBMP(bmp, 1200, 850)
print('save', ok)
if ok:
    Image.open(bmp).save(out); os.remove(bmp)
sw.CloseDoc(path)
