import json, math
d = json.load(open('orig_all.json', encoding='utf-8'))
v = [x for x in d if x['view'] == '工程图视图11'][0]
dims = {x['name'].split('@')[0]: x for x in v['dims']}

def center(name):
    t = dims[name]['texts'][0]
    return (t['cx'] - math.sin(t['angle']) * t['h'] / 2,
            t['cy'] + math.cos(t['angle']) * t['h'] / 2,
            t['angle'], t['w'], t['h'])

def hits(ink, seg):
    cx, cy, a, w, h = ink
    x1, y1, x2, y2 = seg
    ux, uy = math.cos(a), math.sin(a)
    vx, vy = -uy, ux
    mx, my = (x1 + x2) / 2 - cx, (y1 + y2) / 2 - cy
    dx, dy = (x2 - x1) / 2, (y2 - y1) / 2
    if abs(ux * mx + uy * my) > w / 2 + abs(ux * dx + uy * dy) + 1e-6:
        return False
    if abs(vx * mx + vy * my) > h / 2 + abs(vx * dx + vy * dy) + 1e-6:
        return False
    L = math.hypot(dx, dy)
    if L < 1e-6:
        return False
    nx, ny = -dy / L, dx / L
    r = abs(nx * ux + ny * uy) * w / 2 + abs(nx * vx + ny * vy) * h / 2
    return abs(nx * mx + ny * my) <= r + 1e-6

for name in ['RD31', 'RD10', 'RD36', 'RD22', 'RD39', 'RD67', 'RD34', 'RD28', 'RD50']:
    cx, cy, a, w, h = center(name)
    ink = (cx, cy, a, w - 0.6, h - 0.6)
    print(name, 'center', round(cx, 2), round(cy, 2), 'ang', round(math.degrees(a)),
          'box x', round(cx - (h / 2 if abs(math.sin(a)) > .5 else w / 2), 2),
          round(cx + (h / 2 if abs(math.sin(a)) > .5 else w / 2), 2),
          'y', round(cy - (w / 2 if abs(math.sin(a)) > .5 else h / 2), 2),
          round(cy + (w / 2 if abs(math.sin(a)) > .5 else h / 2), 2))
    for on in dims:
        if on == name:
            continue
        for ln in dims[on]['lines']:
            if hits(ink, ln):
                print('   hit', on, [round(q, 2) for q in ln])
