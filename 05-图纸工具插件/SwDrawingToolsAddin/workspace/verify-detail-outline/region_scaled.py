# -*- coding: utf-8 -*-
import io, sys, collections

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
        rows.append({'idx': p[1], 'type': p[2], 'layer': p[3], 'bbox': b, 'extra': p[5], 'tail': '|'.join(p[6:])})
    return rows

path = sys.argv[1]
scale = float(sys.argv[2]) if len(sys.argv) > 2 else 1.0
rows = load(path)
REG = [('DETAIL-I', 4645, 2801, 5865, 3691), ('DETAIL-II', 4640, 1475, 5845, 2355)]
for name, x0, y0, x1, y1 in REG:
    x0, y0, x1, y1 = x0 * scale, y0 * scale, x1 * scale, y1 * scale
    inside = []
    for r in rows:
        b = r['bbox']
        if not b or any(v != v for v in b):
            continue
        cx = (b[0] + b[2]) / 2.0
        cy = (b[1] + b[3]) / 2.0
        if x0 <= cx <= x1 and y0 <= cy <= y1:
            inside.append(r)
    print(name, 'n=', len(inside), 'types=', dict(collections.Counter(r['type'] for r in inside).most_common()),
          'layers=', dict(collections.Counter(r['layer'] for r in inside).most_common(8)))
    geo = [r for r in inside if r['type'] in ('Line', 'Arc', 'Circle', 'LwPolyline', 'Ellipse', 'Spline')]
    for r in geo[:8]:
        print('   GEO', r['type'], r['layer'], r['bbox'], r['extra'][:90])
