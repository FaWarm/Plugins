import os, sys, time, json, win32com.client
from PIL import Image, ImageDraw
sys.path.insert(0, '.')
import diag

path = os.path.abspath(sys.argv[1])
outdir = os.path.abspath(sys.argv[2])
cands = json.load(open(sys.argv[3], encoding='utf-8'))
os.makedirs(outdir, exist_ok=True)
sw = win32com.client.GetActiveObject('SldWorks.Application')
cur = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_).GetPathName() if sw.ActiveDoc is not None else None
print('active before', cur)
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
doc = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_)
print('opened', doc.GetPathName())
tiles = []
for c in cands:
    label, x, y, half = c
    x = float(x); y = float(y); half = float(half)
    doc.ViewZoomTo2((x - half) / 1000.0, (y - half) / 1000.0, 0.0, (x + half) / 1000.0, (y + half) / 1000.0, 0.0)
    time.sleep(0.35)
    out = os.path.join(outdir, label + '.png')
    bmp = out + '.bmp'
    ok = doc.SaveBMP(bmp, 800, 800)
    if ok and os.path.exists(bmp):
        Image.open(bmp).save(out)
        os.remove(bmp)
        tiles.append((label, out))
    else:
        print('save failed', label, ok)
if tiles:
    cols = 5
    rows = (len(tiles) + cols - 1) // cols
    sheet = Image.new('RGB', (cols * 400, rows * 420), 'white')
    dr = ImageDraw.Draw(sheet)
    for idx, (label, p) in enumerate(tiles):
        im = Image.open(p).convert('RGB').resize((400, 400))
        cx = (idx % cols) * 400; cy = (idx // cols) * 420
        sheet.paste(im, (cx, cy + 20))
        dr.text((cx + 4, cy + 2), label, fill='black')
    sheet.save(os.path.join(outdir, 'sheet.png'))
if doc.GetPathName().lower() == path.lower():
    sw.CloseDoc(path)
    time.sleep(0.5)
print('done', len(tiles), 'active after', diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_).GetPathName())
