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
rows = load(path)
bs = [r['bbox'] for r in rows if r['bbox']]
print('n', len(rows), 'minx', min(b[0] for b in bs), 'miny', min(b[1] for b in bs), 'maxx', max(b[2] for b in bs), 'maxy', max(b[3] for b in bs))
# 500mm grid histogram for layer 0 geometry only
grid = collections.Counter()
for r in rows:
    if r['layer'] != '0' or r['type'] not in ('Line', 'Arc', 'Circle', 'LwPolyline', 'Ellipse', 'Spline'):
        continue
    b = r['bbox']
    if not b:
        continue
    gx = int(((b[0] + b[2]) / 2.0) // 500) * 500
    gy = int(((b[1] + b[3]) / 2.0) // 500) * 500
    grid[(gx, gy)] += 1
print('layer0 geom total', sum(grid.values()))
for k in sorted(grid):
    if k[0] >= 4000 and k[1] >= 1000 and k[1] < 4000:
        print('  cell', k, grid[k])
# sample entity tail lines
print('--- lines mentioning 局部 or view-related inserts')
for r in rows:
    if r['type'] == 'Insert' and ('BROKEN' in r['extra'].upper() or 'DETAIL' in r['extra'].upper() or 'VIEW' in r['extra'].upper()):
        print('  INS', r['layer'], r['bbox'], r['extra'][:120])
