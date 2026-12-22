# -*- coding: utf-8 -*-
import io, math, collections
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\diag-region.txt'
DWG = r'C:\Users\admin\Desktop\test\CJ03000218滑座.dwg'
BAK = r'C:\Users\admin\AppData\Local\SwDrawingToolsAddin\workspace\backup\CJ03000218滑座.dwg.1359156d7bb6421e949bb93d948f0210.bak'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


def vec(p):
    try:
        return (float(p[0]), float(p[1]), float(p[2]))
    except Exception:
        return (0.0, 0.0, 0.0)


def dist(p, q):
    return math.hypot(p[0] - q[0], p[1] - q[1])


pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
try:
    acad.Visible = True
except Exception:
    pass

for tag, path in [('CURRENT', DWG), ('BAK_NOPROCESS', BAK)]:
    log('=====', tag, path)
    try:
        doc = acad.Documents.Open(path)
    except Exception as ex:
        log('OPEN_ERR', repr(ex))
        continue
    ms = doc.ModelSpace
    total = ms.Count
    types = collections.Counter()
    # 文字区域中心：2-锥销孔/配作/13-M6 约 (2400,3850)
    cx, cy = 2400.0, 3850.0
    R = 700.0
    rows = []
    for i in range(total):
        e = ms.Item(i)
        try:
            en = e.EntityName
        except Exception:
            en = '?'
        types[en] += 1
        try:
            p = vec(e.InsertionPoint)
        except Exception:
            p = None
        try:
            s = vec(e.StartPoint)
        except Exception:
            s = None
        ref = p if p is not None else s
        if ref is None:
            continue
        if dist(ref, (cx, cy)) > R:
            continue
        info = [en, 'idx=' + str(i), 'layer=' + str(getattr(e, 'Layer', '?')), 'ref=' + str(ref)]
        try:
            info.append('txt=' + repr(e.TextString))
        except Exception:
            pass
        rows.append((dist(ref, (cx, cy)), ' '.join(info)))
    log('TOTAL', total, 'TYPES', dict(types))
    log('REGION_ENTITIES', len(rows))
    for d, line in sorted(rows):
        log('  d=' + str(round(d, 1)), line)
    doc.Close(False)
print('DONE', OUT)
