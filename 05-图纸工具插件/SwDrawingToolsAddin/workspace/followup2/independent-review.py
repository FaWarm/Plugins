"""独立复核：直接解析局部证据 SVG 的几何坐标重算命中，不读取 geometry.tsv，
也不沿用 review_geometry.py 的结论，用于人工标注样本的第二意见。"""
import re, math, csv
from pathlib import Path

out = Path(__file__).resolve().parent
path_re = re.compile(r'<path d="M ([-\d.eE]+) ([-\d.eE]+) L ([-\d.eE]+) ([-\d.eE]+)" stroke="#e43535"')
rect_re = re.compile(
    r'<rect x="([-\d.eE]+)" y="([-\d.eE]+)" width="([-\d.eE]+)" height="([-\d.eE]+)" '
    r'transform="rotate\(([-\d.eE]+) ([-\d.eE]+) ([-\d.eE]+)\)"')


def parse(name):
    txt = (out / name).read_text(encoding='utf8')
    # SVG display y is negated model y; restore model coordinates.
    segs = [(float(a), -float(b), float(c), -float(d)) for a, b, c, d in path_re.findall(txt)]
    rects = []
    for x, y, w, h, ang, cx, cy in rect_re.findall(txt):
        rects.append((float(cx), -float(cy), float(w), float(h), -math.radians(float(ang))))
    return segs, rects


def local(pt, rect):
    u, v = pt
    x, y, w, h, a = rect
    dx, dy = u - x, v - y
    c, s = math.cos(a), math.sin(a)
    return dx * c + dy * s, dy * c - dx * s


def clip(seg, rect, hw, hh):
    (x, y), (X, Y) = local((seg[0], seg[1]), rect), local((seg[2], seg[3]), rect)
    lo, hi = 0.0, 1.0
    for origin, delta, limit in ((x, X - x, hw), (y, Y - y, hh)):
        if abs(delta) < 1e-12:
            if abs(origin) >= limit:
                return False
        else:
            a, b = sorted(((-limit - origin) / delta, (limit - origin) / delta))
            lo, hi = max(lo, a), min(hi, b)
            if lo >= hi:
                return False
    return True


def crossing(s, t):
    x, y, X, Y = s
    u, v, U, V = t
    a, b, c, d = X - x, Y - y, U - u, V - v
    l, m = math.hypot(a, b), math.hypot(c, d)
    if min(l, m) < 0.001:
        return False, None
    det = a * d - b * c
    if abs(det) < 1e-10:
        return False, None
    i = ((u - x) * d - (v - y) * c) / det
    j = ((u - x) * b - (v - y) * a) / det
    ok = 0.02 / l < i < 1 - 0.02 / l and 0.02 / m < j < 1 - 0.02 / m
    return ok, (x + i * a, y + i * b)


def parallel_gap(s, t):
    x, y, X, Y = s
    u, v, U, V = t
    a, b, c, d = X - x, Y - y, U - u, V - v
    l, m = math.hypot(a, b), math.hypot(c, d)
    if min(l, m) < 0.001:
        return None
    det = a * d - b * c
    if abs(det / l / m) >= 0.02:
        return None
    gap = abs((u - x) * b - (v - y) * a) / l
    p, q = sorted((((u - x) * a + (v - y) * b) / l, ((U - x) * a + (V - y) * b) / l))
    overlap = min(q, l) - max(p, 0)
    return gap, overlap


with (out / '逐项复核.csv').open(encoding='utf-8-sig') as f:
    rows = list(csv.reader(f))

report = []
for row in rows[1:]:
    if row[0] != '实图' or row[1] not in ('D02', 'D03', 'D05'):
        continue
    idx = int(row[12].split('-')[1].split('.')[0]) if len(row) > 12 and row[12] else None
    if idx is None:
        continue
    name = f'case-{idx:02}.svg'
    segs, rects = parse(name)
    rule = row[1]
    hit, evidence = False, ''
    if rule == 'D05':
        near, inside = [], []
        for s in segs:
            if any(clip(s, r, r[2] / 2 + 8, r[3] / 2 + 8) for r in rects):
                near.append(s)
        for s in near:
            if any(clip(s, r, r[2] / 2, r[3] / 2) for r in rects):
                inside.append(s)
        hit = bool(inside)
        evidence = f'近邻线 {len(near)} 条，穿入黄框 {len(inside)} 条，黄框 {len(rects)} 个'
    else:
        pairs = []
        for i in range(len(segs)):
            for j in range(i + 1, len(segs)):
                if rule == 'D02':
                    ok, pt = crossing(segs[i], segs[j])
                    if ok:
                        pairs.append(f'内交点({pt[0]:.3f},{pt[1]:.3f})')
                else:
                    g = parallel_gap(segs[i], segs[j])
                    if g and 0.05 < g[0] < 4.999 and g[1] >= 0.1:
                        pairs.append(f'间距{g[0]:.3f}mm/重叠{g[1]:.3f}mm')
        hit = bool(pairs)
        evidence = '; '.join(pairs[:3]) if pairs else '无满足条件的几何对'
    report.append([idx, rule, row[2], row[3], row[4], '是' if hit else '否', evidence, row[12]])

with (out / 'independent-review.csv').open('w', encoding='utf-8-sig', newline='') as f:
    w = csv.writer(f)
    w.writerow(['编号', '规则', '视图', '对象', '自动判定', '独立复核', '数值证据', '局部图'])
    w.writerows(report)

agree = sum(1 for r in report if r[4] == r[5])
print(f'样本 {len(report)} 条；独立复核与自动判定一致 {agree} 条，不一致 {len(report)-agree} 条')
for r in report:
    if r[4] != r[5]:
        print('  差异:', r)
