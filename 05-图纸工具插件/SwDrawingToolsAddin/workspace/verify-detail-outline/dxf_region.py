# -*- coding: utf-8 -*-
import io, collections, sys

path = sys.argv[1]
lines = io.open(path, encoding='utf-8', errors='replace').read().splitlines()
pairs = []
for i in range(0, len(lines) - 1, 2):
    code = lines[i].strip()
    val = lines[i + 1].rstrip()
    pairs.append((code, val))

# find ENTITIES section
start = end = None
for idx, (c, v) in enumerate(pairs):
    if c == '2' and v == 'ENTITIES':
        start = idx
        break
# entities section ends with ENDSEC
i = start
while i < len(pairs):
    if pairs[i][0] == '0' and pairs[i][1] == 'ENDSEC':
        end = i
        break
    i += 1
print('entities section', start, end)

ents = []
cur = None
for i in range(start + 1, end):
    c, v = pairs[i]
    if c == '0':
        if cur:
            ents.append(cur)
        cur = {'type': v, 'vals': []}
    elif cur is not None:
        cur['vals'].append((c, v))
if cur:
    ents.append(cur)
print('entities parsed', len(ents), collections.Counter(e['type'] for e in ents).most_common(10))

def getf(e, c):
    for k, v in e['vals']:
        if k == c:
            try:
                return float(v)
            except ValueError:
                return None
    return None

def get_str(e, c):
    for k, v in e['vals']:
        if k == c:
            return v
    return ''


regions = [('DETAIL-I', 4645, 2801, 5865, 3691), ('DETAIL-II', 4640, 1475, 5845, 2355)]
for name, x0, y0, x1, y1 in regions:
    cnt = collections.Counter()
    inside = []
    for e in ents:
        t = e['type']
        if t in ('BLOCK', 'ENDBLK', 'SEQEND', 'VERTEX'):
            continue
        pts = []
        # collect coordinate pairs 10/20, 11/21, 13/23, 14/24, 15/25, 16/26
        for gc in ('10', '11', '12', '13', '14', '15', '16'):
            x = getf(e, gc)
            y = getf(e, gc[:-1] + '0' if False else str(int(gc) + 10))
            if x is not None:
                pts.append((x, y if y is not None else 0))
            # for 10, y is code 20; 11->21, etc: 10->20 (+10)
        # simpler: 10->20, 11->21, 13->23, 14->24, 15->25
        pts = []
        for gx, gy in (('10', '20'), ('11', '21'), ('12', '22'), ('13', '23'), ('14', '24'), ('15', '25'), ('16', '26')):
            x = getf(e, gx)
            y = getf(e, gy)
            if x is not None and y is not None:
                pts.append((x, y))
        if not pts:
            continue
        # center
        if t == 'CIRCLE' or t == 'ARC':
            cx, cy = pts[0]
            if x0 <= cx <= x1 and y0 <= cy <= y1:
                cnt[(t, get_str(e, '8'))] += 1
                inside.append((t, get_str(e, '8'), cx, cy, getf(e, '40')))
            continue
        if any(x0 <= x <= x1 and y0 <= y <= y1 for x, y in pts):
            cnt[(t, get_str(e, '8'))] += 1
            inside.append((t, get_str(e, '8'), pts[:2]))
    print(name, sum(cnt.values()), dict(cnt.most_common(15)))
    for it in inside[:12]:
        print('  ', it)
