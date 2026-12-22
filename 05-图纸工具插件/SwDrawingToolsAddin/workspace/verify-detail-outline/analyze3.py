# -*- coding: utf-8 -*-
import io, collections


def load(path):
    rows = []
    for line in io.open(path, encoding='utf-8'):
        line = line.rstrip('\r\n')
        if not line.startswith('E|'):
            continue
        p = line.split('|')
        rows.append({'idx': int(p[1]), 'type': p[2], 'layer': p[3], 'bbox': p[4], 'extra': p[5], 'tail': '|'.join(p[6:])})
    return rows


raw = load('raw_ent.txt')
proc = load('proc_ent.txt')
proc_keys = set((r['type'], r['bbox'], r['extra']) for r in proc)
removed = [r for r in raw if (r['type'], r['bbox'], r['extra']) not in proc_keys]
print('removed', len(removed))
# all entities with bbox outside frame (x>5945 or y>4205 or x<0 or y<0)
out = []
for r in raw:
    if r['bbox'] == '?':
        continue
    b = [float(v) for v in r['bbox'].split(',')]
    if b[2] > 5945.5 or b[0] < -0.5 or b[3] > 4205.5 or b[1] < -0.5:
        out.append((r, b))
print('raw outside-frame entities', len(out))
print('--- removed texts/dims ---')
for r in removed:
    if r['type'] in ('MText', 'TextEntity', 'DimensionLinear', 'DimensionDiameter', 'DimensionRadius', 'DimensionAngular2Line', 'Insert'):
        print(' ', r['idx'], r['type'], r['layer'], r['bbox'], r['extra'])
print('--- outside entities by region ---')
# cluster by x band
for r, b in out:
    print(' ', r['idx'], r['type'], r['layer'], r['bbox'], r['extra'][:80])
