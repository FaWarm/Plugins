# -*- coding: utf-8 -*-
import io, re, sys, collections

def load(path):
    rows = []
    for line in io.open(path, encoding='utf-8', errors='replace'):
        line = line.rstrip('\r\n')
        if not line.startswith('E|'):
            continue
        p = line.split('|')
        if len(p) < 6:
            continue
        try:
            b = [float(v) for v in p[4].split(',')]
        except Exception:
            b = None
        rows.append({'type': p[2], 'layer': p[3], 'bbox': b, 'extra': p[5]})
    return rows

views = []
for line in io.open('views.txt', encoding='utf-8'):
    m = re.search(r'VIEW name=(.*?) type=(\d+) scale=([\d.]+).*outline\(mm\)=([-\d.]+),([-\d.]+),([-\d.]+),([-\d.]+)', line)
    if m:
        views.append((m.group(1), int(m.group(2)), float(m.group(3)),
                      [float(m.group(i)) for i in range(4, 8)]))

good = load('raw1048_ent.txt')
bad = load('raw_ent.txt')

def geom(rows):
    return [r for r in rows if r['layer'] == '0' and r['type'] in ('Line', 'Arc', 'Circle', 'LwPolyline', 'Ellipse', 'Spline')]

def gk(r):
    return (r['type'], round(r['bbox'][0], 2), round(r['bbox'][1], 2), round(r['bbox'][2], 2), round(r['bbox'][3], 2))

gs = collections.Counter(gk(r) for r in geom(good))
bs = collections.Counter(gk(r) for r in geom(bad))
missing = gs - bs
print('good layer0 geom', sum(gs.values()), 'bad', sum(bs.values()), 'missing', sum(missing.values()))
# per view
for name, typ, sc, o in views:
    x0, y0, x1, y1 = [v * 5.0 for v in o]
    gm = sum(1 for k in missing.elements() if x0 <= (k[1] + k[3]) / 2 <= x1 and y0 <= (k[2] + k[4]) / 2 <= y1)
    gb = collections.Counter(k[0] for k in missing.elements() if x0 <= (k[1] + k[3]) / 2 <= x1 and y0 <= (k[2] + k[4]) / 2 <= y1)
    bt = collections.Counter()
    for r in geom(bad):
        b = r['bbox']
        if x0 <= (b[0] + b[2]) / 2 <= x1 and y0 <= (b[1] + b[3]) / 2 <= y1:
            bt[r['type']] += 1
    gt = collections.Counter()
    for r in geom(good):
        b = r['bbox']
        if x0 <= (b[0] + b[2]) / 2 <= x1 and y0 <= (b[1] + b[3]) / 2 <= y1:
            gt[r['type']] += 1
    print('%-22s type=%d sc=%s good=%3d bad=%3d miss=%3d %s' % (name, typ, sc, sum(gt.values()), sum(bt.values()), gm, dict(gb)))
