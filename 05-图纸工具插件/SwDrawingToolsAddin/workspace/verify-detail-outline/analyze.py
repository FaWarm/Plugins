# -*- coding: utf-8 -*-
import io, os, collections


def load(path):
    rows = []
    for line in io.open(path, encoding='utf-8'):
        line = line.rstrip('\r\n')
        if not line.startswith('E|'):
            continue
        parts = line.split('|')
        # E|idx|type|layer|bbox|extra|lw=..|color=..
        rows.append({
            'idx': int(parts[1]), 'type': parts[2], 'layer': parts[3],
            'bbox': parts[4], 'extra': parts[5], 'tail': '|'.join(parts[6:]),
        })
    return rows


def key(r):
    return (r['type'], r['layer'], r['bbox'], r['extra'])


raw = load('raw_ent.txt')
proc = load('proc_ent.txt')
print('raw', len(raw), 'proc', len(proc), 'diff', len(raw) - len(proc))

# frame bbox from raw 图框层
import re
xs, ys = [], []
for r in raw:
    if r['layer'] == '图框层' and r['bbox'] != '?':
        b = [float(v) for v in r['bbox'].split(',')]
        xs += [b[0], b[2]]; ys += [b[1], b[3]]
print('frame bbox', min(xs), min(ys), max(xs), max(ys))

cnt_raw = collections.Counter(key(r) for r in raw)
removed = []
for r in raw:
    k = key(r)
    if cnt_raw[k] > 0:
        cnt_raw[k] -= 1
    else:
        pass
cnt_proc = collections.Counter(key(r) for r in proc)
removed = list((cnt_raw - cnt_proc).elements())
print('removed(multiset delta)', len(removed))
by = collections.Counter((t, l) for t, l, b, e in removed)
for (t, l), n in by.most_common(30):
    print('  REM', n, t, l)
print('--- sample removed ---')
for t, l, b, e in removed[:25]:
    print('  ', t, l, b, e)

print('--- raw type/layer counts ---')
for (t, l), n in collections.Counter((r['type'], r['layer']) for r in raw).most_common(40):
    print(' ', n, t, l)
print('--- proc type/layer counts ---')
for (t, l), n in collections.Counter((r['type'], r['layer']) for r in proc).most_common(40):
    print(' ', n, t, l)
