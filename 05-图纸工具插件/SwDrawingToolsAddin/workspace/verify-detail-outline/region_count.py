# -*- coding: utf-8 -*-
import io, sys, collections

REGIONS = [
    ('DETAIL-I', 4645, 2801, 5865, 3691),
    ('DETAIL-II', 4640, 1475, 5845, 2355),
]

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

for path in sys.argv[1:]:
    rows = load(path)
    types = collections.Counter(r['type'] for r in rows)
    print('====', path, 'total', len(rows))
    print('types', dict(types.most_common(12)))
    for name, x0, y0, x1, y1 in REGIONS:
        inside = []
        for r in rows:
            b = r['bbox']
            if b is None:
                continue
            # center inside region
            cx = (b[0] + b[2]) / 2.0
            cy = (b[1] + b[3]) / 2.0
            if x0 <= cx <= x1 and y0 <= cy <= y1:
                inside.append(r)
        tc = collections.Counter(r['type'] for r in inside)
        lc = collections.Counter(r['layer'] for r in inside)
        print(' ', name, 'n=', len(inside), 'types=', dict(tc.most_common()),
              'layers=', dict(lc.most_common()))
        geo = [r for r in inside if r['type'] in ('Line', 'Arc', 'Circle', 'LwPolyline', 'Ellipse', 'Spline', 'Polyline2D')]
        for r in geo[:12]:
            print('     GEO', r['type'], r['layer'], r['bbox'], r['extra'][:90])
