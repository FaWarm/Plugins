import json, sys, math
sys.stdout.reconfigure(encoding='utf-8')
d = json.load(open(sys.argv[1], encoding='utf-8'))
v = [x for x in d if x['view'] == sys.argv[2]][0]
p = v['proj']
xs = [a for seg in p for a in (seg[0], seg[2])]
ys = [a for seg in p for a in (seg[1], seg[3])]
L, B, R, T = min(xs), min(ys), max(xs), max(ys)
print('body bbox', round(L, 1), round(B, 1), round(R, 1), round(T, 1))
rows = []
for dim in v['dims']:
    nm = dim['name'].split('@')[0]
    texts = dim.get('texts') or []
    if not texts:
        continue
    t = texts[0]
    ang = t['angle'] % math.pi
    ux, uy = math.cos(ang), math.sin(ang)
    ax = t['cx'] + ux * t['w'] / 2
    ay = t['cy'] + uy * t['w'] / 2
    cand = []
    for l in dim.get('lines', []):
        x1, y1, x2, y2 = l[:4]
        dx, dy = x2 - x1, y2 - y1
        ln = math.hypot(dx, dy)
        if ln < 0.05:
            continue
        cross = abs(dx * uy - dy * ux) / ln
        if cross > 0.02:
            continue
        dist = abs((ax - x1) * dy - (ay - y1) * dx) / ln
        if dist < 0.2:
            t1 = x1 * ux + y1 * uy
            t2 = x2 * ux + y2 * uy
            cand.append((min(t1, t2), max(t1, t2), ln))
    if cand:
        tmin = min(c[0] for c in cand)
        tmax = max(c[1] for c in cand)
        span = tmax - tmin
        if ay > T:
            side = 'TOP'; off = ay - T
        elif ay < B:
            side = 'BOT'; off = B - ay
        elif ax < L:
            side = 'LEFT'; off = L - ax
        elif ax > R:
            side = 'RIGHT'; off = ax - R
        else:
            side = 'IN'; off = 0
        rows.append((side, nm, round(off, 1), round(span, 1), round(ax, 1), round(ay, 1), round(math.degrees(ang), 1), repr(dim.get('text', '')), len(dim.get('lines', []))))
    else:
        rows.append(('?', nm, 0, 0, round(ax, 1), round(ay, 1), round(math.degrees(ang), 1), repr(dim.get('text', '')), len(dim.get('lines', []))))
for side in ['TOP', 'BOT', 'LEFT', 'RIGHT', 'IN', '?']:
    print('===', side)
    for r in sorted([r for r in rows if r[0] == side], key=lambda r: (-r[3], r[2])):
        print(' ', r)
