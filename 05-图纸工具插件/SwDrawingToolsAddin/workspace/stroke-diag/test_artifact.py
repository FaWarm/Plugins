import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client
from PIL import Image
import numpy as np

path = os.path.abspath(sys.argv[1])
out = os.path.abspath(sys.argv[2])
x = float(sys.argv[3]); y = float(sys.argv[4]); half = float(sys.argv[5])
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
d = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_)
time.sleep(0.5)
d.ViewZoomtofit2()
time.sleep(0.5)
d.ViewZoomTo2((x - half) / 1000.0, (y - half) / 1000.0, 0.0, (x + half) / 1000.0, (y + half) / 1000.0, 0.0)
time.sleep(0.6)
bmp = out + '.bmp'
print('save', d.SaveBMP(bmp, 1600, 1600))
Image.open(bmp).save(out)
os.remove(bmp)
a = np.array(Image.open(out).convert('L'))
cols = (a < 128).sum(axis=0)
full = [i for i, c in enumerate(cols) if c >= 780]
print('near-full black columns:', full[:20])
sw.CloseDoc(path)
