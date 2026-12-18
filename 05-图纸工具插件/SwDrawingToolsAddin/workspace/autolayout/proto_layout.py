import json, sys, math
sys.stdout.reconfigure(encoding='utf-8')

FIRST = float(sys.argv[3]) if len(sys.argv) > 3 else 7.0
SPACE = float(sys.argv[4]) if len(sys.argv) > 4 else 7.0
TOL = 0.5

d = json.load(open(sys.argv[1], encoding='utf-8'))
only = sys.argv[2] if len(sys.argv) > 2 else ''

def dim_geom(dim):
    texts = dim.get('texts') or []
    if not texts:
        return None
    t = texts[0]
    ang = t['angle'] % math.pi
    deg = math.degrees(ang)
    if not (abs(deg) < 2 or abs(deg - 90) < 2 or abs(deg - 180) < 2):
        return None
    ux, uy = math.cos(ang), math.sin(ang)
    ax = t['cx'] + ux * t['w'] / 2
    ay = t['cy'] + uy * t['w'] / 2
    # find dim line pieces parallel and near annotation pos
    pieces = []
    for l in dim.get('lines', []):
        x1, y1, x2, y2 = l[:4]
        dx, dy = x2 - x1, y2 - y1
        ln = math.hypot(dx, dy)
        if ln < 0.05:
            continue
        if abs(dx * uy - dy * ux) / ln > 0.03:
            continue
        if abs((ax - x1) * dy - (ay - y1) * dx) / ln > 0.3:
            continue
        t1 = x1 * ux + y1 * uy
        t2 = x2 * ux + y2 * uy
        pieces.append((min(t1, t2), max(t1, t2)))
    if not pieces:
        return None
    # only use pieces whose normal coordinate matches annotation (dimension line on annotation)
    # all pieces already within 0.3
    tmin = min(p[0] for p in pieces)
    tmax = max(p[1] for p in pieces)
    return dict(ux=ux, uy=uy, ax=ax, ay=ay, tmin=tmin, tmax=tmax,
                span=tmax - tmin, w=t['w'], h=t['h'], deg=deg)

def overlap(a, b):
    return min(a[1], b[1]) - max(a[0], b[0]) > 0.2

for v in d:
    if only and only not in v['view']:
        continue
    p = v.get('proj') or []
    if p:
        xs = [a for seg in p for a in (seg[0], seg[2])]
        ys = [a for seg in p for a in (seg[1], seg[3])]
        L, B, R, T = min(xs), min(ys), max(xs), max(ys)
        if R - L < 1 or T - B < 1:
            L, B, R, T = v['outline']
    else:
        L, B, R, T = v.get('outline', [0, 0, 0, 0])
    print('==', v['view'], 'body', round(L,1), round(B,1), round(R,1), round(T,1))
    groups = {'TOP': [], 'BOT': [], 'LEFT': [], 'RIGHT': []}
    for dim in v['dims']:
        nm = dim['name'].split('@')[0]
        g = dim_geom(dim)
        if not g:
            continue
        ang = g['deg']
        horizontal = abs(ang) < 2 or abs(ang - 180) < 2
        if horizontal:
            if g['ay'] > T:
                side, off = 'TOP', g['ay'] - T
            elif g['ay'] < B:
                side, off = 'BOT', B - g['ay']
            else:
                continue
            ncoord = g['ay']
        else:
            if g['ax'] > R:
                side, off = 'RIGHT', g['ax'] - R
            elif g['ax'] < L:
                side, off = 'LEFT', L - g['ax']
            else:
                continue
            ncoord = g['ax']
        g.update(nm=nm, side=side, off=off, ncoord=ncoord, text=dim.get('text', ''), cur=off,
                 orient='H' if horizontal else 'V')
        groups[side].append(g)
    moves = 0
    for side, arr in groups.items():
        if not arr:
            continue
        horiz = side in ('TOP', 'BOT')
        outer = 1 if side in ('TOP', 'RIGHT') else -1
        # interval along dimension direction: use dim line span; also inflate by text if text sticks out? use span
        for g in arr:
            g['iv'] = (g['tmin'], g['tmax'])
        arr.sort(key=lambda g: (g['span'], g['off'], g['nm']))
        placed = []
        for g in arr:
            layer = 0
            for q in placed:
                if overlap(g['iv'], q['iv']):
                    layer = max(layer, q['layer'] + 1)
            g['layer'] = layer
            g['target'] = FIRST + layer * SPACE
            placed.append(g)
        for g in sorted(arr, key=lambda g: (g['layer'], -g['span'])):
            delta = g['target'] - g['off']
            mark = 'MOVE' if abs(delta) >= TOL else 'keep'
            if mark == 'MOVE':
                moves += 1
            print('  %-5s %-4s span=%6.1f cur=%5.1f layer=%d tgt=%5.1f d=%+5.1f %-4s %s' % (
                side, g['nm'], g['span'], g['off'], g['layer'], g['target'], delta, mark, g['text'][:30]))
    print('  moves:', moves)
