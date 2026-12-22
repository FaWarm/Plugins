# -*- coding: utf-8 -*-
import io, math
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\diag-solid.txt'
DWG = r'C:\Users\admin\Desktop\test\CJ03000218滑座.dwg'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


def vec(p):
    try:
        return (float(p[0]), float(p[1]), float(p[2]))
    except Exception:
        return None


pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
try:
    acad.Visible = True
except Exception:
    pass
doc = acad.Documents.Open(DWG)
ms = doc.ModelSpace
cx, cy = 2443.0, 3855.0
log('SOLIDS near note text region center', cx, cy)
for i in range(ms.Count):
    e = ms.Item(i)
    try:
        en = e.EntityName
    except Exception:
        continue
    if en != 'AcDbSolid':
        continue
    pts = []
    for j in range(4):
        p = None
        for m in ('Point1', 'Point2', 'Point3', 'Point4'):
            try:
                p = vec(getattr(e, m))
                if p:
                    break
            except Exception:
                pass
        pts.append(p)
    pts = [p for p in pts if p]
    if not pts:
        try:
            pts = [vec(e.GetPoint(k)) for k in range(4)]
            pts = [p for p in pts if p]
        except Exception:
            pass
    if not pts:
        log('  SOLID', i, 'no pts', 'layer=' + str(getattr(e, 'Layer', '?')))
        continue
    ax = sum(p[0] for p in pts) / len(pts)
    ay = sum(p[1] for p in pts) / len(pts)
    d = math.hypot(ax - cx, ay - cy)
    if d < 400:
        log('  SOLID', i, 'layer=' + str(getattr(e, 'Layer', '?')),
            'd=' + str(round(d, 1)), 'avg=(' + str(round(ax, 1)) + ',' + str(round(ay, 1)) + ')',
            'pts=' + str([(round(p[0], 1), round(p[1], 1)) for p in pts]))

log('--- BLOCKREFERENCE near region ---')
for i in range(ms.Count):
    e = ms.Item(i)
    try:
        en = e.EntityName
    except Exception:
        continue
    if en != 'AcDbBlockReference':
        continue
    try:
        p = vec(e.InsertionPoint)
    except Exception:
        continue
    if not p:
        continue
    d = math.hypot(p[0] - cx, p[1] - cy)
    if d < 250:
        try:
            bn = e.Name
        except Exception:
            bn = '?'
        log('  BLK', i, 'layer=' + str(getattr(e, 'Layer', '?')),
            'd=' + str(round(d, 1)), 'ins=' + str((round(p[0], 1), round(p[1], 1))), 'name=' + str(bn))
doc.Close(False)
print('DONE', OUT)
