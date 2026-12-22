# -*- coding: utf-8 -*-
import io, math
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\diag-freeze.txt'
DWG = r'C:\Users\admin\Desktop\test\CJ03000218滑座.dwg'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


def dist(p, q):
    return math.hypot(p[0] - q[0], p[1] - q[1])


def vec(p):
    try:
        return (float(p[0]), float(p[1]), float(p[2]))
    except Exception:
        return (0.0, 0.0, 0.0)


pythoncom.CoInitialize()
try:
    acad = win32com.client.Dispatch('AutoCAD.Application')
    try:
        acad.Visible = True
    except Exception:
        pass
    doc = acad.Documents.Open(DWG)
    log('OPENED', DWG)
    ms = doc.ModelSpace
    total = ms.Count
    log('TOTAL', total)

    texts = []
    lines = []
    solids = []
    for i in range(total):
        e = ms.Item(i)
        try:
            en = e.EntityName
        except Exception:
            en = '?'
        if en in ('AcDbMText', 'AcDbText'):
            try:
                t = e.TextString
            except Exception:
                t = ''
            try:
                p = vec(e.InsertionPoint)
            except Exception:
                p = (0, 0, 0)
            try:
                h = float(e.Height)
            except Exception:
                h = 0.0
            texts.append((i, en, t, p, h, e.Layer))
        elif en == 'AcDbLine':
            try:
                s = vec(e.StartPoint)
                t = vec(e.EndPoint)
            except Exception:
                continue
            L = dist(s, t)
            lines.append((i, s, t, L, e.Layer))
        elif en == 'AcDbSolid':
            try:
                pts = [vec(e.GetPoint(j)) for j in range(4)]
            except Exception:
                try:
                    pts = [vec(getattr(e, 'Point' + str(j))) for j in range(1, 5)]
                except Exception:
                    pts = []
            solids.append((i, pts, e.Layer))

    log('TEXTS', len(texts), 'LINES', len(lines), 'SOLIDS', len(solids))

    keys = ['锥销', '13 - M6', '13-M6', '20-M8', '20 - M8', '2 x 4', '2×4', 'M8 - 6H', 'M6 - 6H', 'M5 - 6H', '配作']
    targets = [x for x in texts if any(k.replace(' ', '') in x[2].replace(' ', '') for k in keys)]
    log('TARGET_TEXTS', len(targets))
    def seg_dist(p, a, b):
        dx, dy = b[0] - a[0], b[1] - a[1]
        if abs(dx) < 1e-9 and abs(dy) < 1e-9:
            return dist(p, a)
        t = max(0.0, min(1.0, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / (dx * dx + dy * dy)))
        return dist(p, (a[0] + t * dx, a[1] + t * dy))

    for (i, en, t, p, h, lay) in targets:
        log('TEXT', i, en, 'layer=' + lay, 'h=' + str(h), 'ins=' + str(p), 'txt=' + repr(t))
        near = [(seg_dist(p, s, tp), L, idx, s, tp, lay2) for (idx, s, tp, L, lay2) in lines
                if seg_dist(p, s, tp) < 60]
        near.sort()
        log('  NEAR_LINES', len(near))
        for (d, L, idx, s, tp, lay2) in near[:12]:
            log('    L', idx, 'd=' + str(round(d, 1)), 'len=' + str(round(L, 1)), 'layer=' + lay2,
                'from=' + str(s), 'to=' + str(tp))
        ns = []
        for (idx, pts, lay2) in solids:
            if not pts:
                continue
            mid = tuple(sum(q[k] for q in pts) / len(pts) for k in range(3))
            ns.append((dist(mid, p), idx, mid, lay2))
        ns.sort()
        log('  NEAR_SOLIDS', len(ns))
        for (d, idx, mid, lay2) in ns[:6]:
            log('    S', idx, 'd=' + str(round(d, 1)), 'layer=' + lay2, 'mid=' + str(mid))

    doc.Close(False)
except Exception as ex:
    log('ERR', repr(ex))
finally:
    out.close()
    pythoncom.CoUninitialize()
print('DONE', OUT)
