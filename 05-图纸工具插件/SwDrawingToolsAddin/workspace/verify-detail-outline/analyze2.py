# -*- coding: utf-8 -*-
import io, collections


def load(path):
    rows = []
    for line in io.open(path, encoding='utf-8'):
        line = line.rstrip('\r\n')
        if not line.startswith('E|'):
            continue
        parts = line.split('|')
        rows.append({
            'idx': int(parts[1]), 'type': parts[2], 'layer': parts[3],
            'bbox': parts[4], 'extra': parts[5], 'tail': '|'.join(parts[6:]),
        })
    return rows


raw = load('raw_ent.txt')
proc = load('proc_ent.txt')
print('raw', len(raw), 'proc', len(proc), 'diff', len(raw) - len(proc))


def gkey(r):
    return (r['type'], r['bbox'], r['extra'])


proc_cnt = collections.Counter(gkey(r) for r in proc)
raw_cnt = collections.Counter(gkey(r) for r in raw)
removed = list((raw_cnt - proc_cnt).elements())
added = list((proc_cnt - raw_cnt).elements())
print('removed(delta)', len(removed), 'added(delta)', len(added))
by = collections.Counter()
kept = []
seen = collections.Counter()
for r in raw:
    k = gkey(r)
    if seen[k] < proc_cnt[k]:
        seen[k] += 1
    else:
        kept.append(r)
        by[(r['type'], r['layer'])] += 1
print('--- removed by type/layer ---')
for (t, l), n in by.most_common(30):
    print('  REM', n, t, l)
print('--- sample removed (first 45) ---')
for r in kept[:45]:
    print('  ', r['idx'], r['type'], r['layer'], r['bbox'], r['extra'], r['tail'])
print('--- added delta ---')
for r in added[:20]:
    print('  ', r['type'], r['bbox'], r['extra'])
