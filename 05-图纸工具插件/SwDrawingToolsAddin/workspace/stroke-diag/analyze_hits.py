import json, math, sys
sys.path.insert(0, '.')
import diag

data = json.load(open('orig_all.json', encoding='utf-8'))

def corrected(t):
    a = t['angle']
    return (t['cx'] - math.sin(a) * t['h'] / 2, t['cy'] + math.cos(a) * t['h'] / 2)

def seg_close(s, t, tol=0.08):
    # collinear overlapping segments within tol (endpoints may differ)
    ax, ay, bx, by = s
    for (px, py, qx, qy) in [t, (t[2], t[3], t[0], t[1])]:
        dx, dy = qx - px, qy - py
        L = math.hypot(dx, dy)
        if L < 0.05: continue
        ux, uy = dx / L, dy / L
        def proj(x, y):
            return ((x - px) * ux + (y - py) * uy, abs(-uy * (x - px) + ux * (y - py)))
        a1, d1 = proj(ax, ay); b1, d2 = proj(bx, by)
        if d1 > tol or d2 > tol: continue
        lo, hi = min(a1, b1), max(a1, b1)
        if min(hi, L) - max(lo, 0) > 0.2:
            return True
    return False

for vi in data:
    proj = [tuple(s) for s in vi['proj']]
    ann = []
    for d in vi['dims']:
        if not d['visible']: continue
        for ln in d['lines']:
            ann.append((d['name'].split('@')[0], tuple(ln)))
    print('=====', vi['view'], 'proj', len(proj), 'annlines', len(ann))
    for d in vi['dims']:
        if not d['visible']: continue
        hits = []
        for t in d['texts']:
            c = corrected(t)
            for s in proj:
                if diag.seg_hits_rect(s, c[0], c[1], t['w'] / 2, t['h'] / 2, t['angle']):
                    hits.append((s, t))
        if not hits: continue
        name = d['name'].split('@')[0]
        print('  %-5s off=%-5s hits=%d' % (name, d['offset'], len(hits)))
        seen = set()
        for s, t in hits:
            key = (round(s[0], 2), round(s[1], 2), round(s[2], 2), round(s[3], 2))
            if key in seen: continue
            seen.add(key)
            ln = math.hypot(s[2] - s[0], s[3] - s[1])
            owners = [o for o, al in ann if seg_close(s, al)]
            print('      seg (%.2f,%.2f)-(%.2f,%.2f) len=%.2f ann_owners=%s' % (s[0], s[1], s[2], s[3], ln, owners[:5]))
