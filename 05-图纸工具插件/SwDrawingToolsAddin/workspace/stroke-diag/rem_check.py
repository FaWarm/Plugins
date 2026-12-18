import json, math, sys
sys.stdout.reconfigure(encoding='utf-8')
d = json.load(open('orig_all.json', encoding='utf-8'))

def trim_ink(rect, text):
    cx, cy, a, w, h = rect
    t = (text or '').strip()
    if not t:
        return rect
    s = 0.0
    i = 0
    while i < len(t):
        c = t[i]
        if c == '<':
            j = t.find('>', i + 1)
            if j > i:
                s += 0.65 * h
                i = j + 1
                continue
        if c in '\r\n':
            i += 1
            continue
        if ord(c) >= 0x2E80: s += 0.92 * h
        elif c == ' ': s += 0.30 * h
        elif c in ".,:'": s += 0.20 * h
        elif c in '-~': s += 0.35 * h
        else: s += 0.38 * h
        i += 1
    tight = max(0.4 * h, min(w, s))
    return (cx, cy, a, tight, h)

def shrink(rect, along, normal):
    cx, cy, a, w, h = rect
    return (cx, cy, a, max(0, w - 2 * along), max(0, h - 2 * normal))

def hits(rect, seg):
    cx, cy, a, w, h = rect
    ux, uy = math.cos(a), math.sin(a)
    vx, vy = -uy, ux
    x1, y1, x2, y2 = seg
    mx, my = (x1 + x2) / 2 - cx, (y1 + y2) / 2 - cy
    dx, dy = (x2 - x1) / 2, (y2 - y1) / 2
    if abs(ux * mx + uy * my) > w / 2 + abs(ux * dx + uy * dy) + 0.001: return False
    if abs(vx * mx + vy * my) > h / 2 + abs(vx * dx + vy * dy) + 0.001: return False
    L = math.hypot(dx, dy)
    if L < 0.001: return False
    nx, ny = -dy / L, dx / L
    r = abs(nx * ux + ny * uy) * w / 2 + abs(nx * vx + ny * vy) * h / 2
    return abs(nx * mx + ny * my) <= r + 0.001

def seg_rect_bbox(rect):
    cx, cy, a, w, h = rect
    ux, uy = math.cos(a), math.sin(a)
    vx, vy = -uy, ux
    hx = abs(ux) * w / 2 + abs(vx) * h / 2
    hy = abs(uy) * w / 2 + abs(vy) * h / 2
    return (cx - hx, cy - hy, cx + hx, cy + hy, w, h)

def analyze(viewname, names, labels):
    v = [x for x in d if x['view'] == viewname][0]
    dims = {x['name'].split('@')[0]: x for x in v['dims']}
    for nm in names:
        dim = dims[nm]
        print('====', viewname, nm, 'text', repr(dim['text']), 'value', dim['value'], 'offset', dim['offset'])
        # reconstruct anchor from old cx, cy: cx = ax + cos(a)*w/2, cy = ay + sin(a)*w/2
        for t in dim['texts']:
            a = t['angle']; w = t['w']; h = t['h']
            ax = t['cx'] - math.cos(a) * w / 2
            ay = t['cy'] - math.sin(a) * w / 2
            ux, uy = math.cos(a), math.sin(a); vx, vy = -uy, ux
            normal = h * 0.72
            cx = ax + ux * w / 2 + vx * normal
            cy = ay + uy * w / 2 + vy * normal
            rect = (cx, cy, a, w, h)
            label = labels.get(nm, dim['text'] or (dim['value'].split('.')[0] if dim['value'] else ''))
            rect = trim_ink(rect, label)
            core = shrink(rect, 0.04 * h, 0.115 * h)
            fullb = seg_rect_bbox((cx, cy, a, w, h))
            trimb = seg_rect_bbox(rect)
            coreb = seg_rect_bbox(core)
            print('  anchor', round(ax, 2), round(ay, 2), 'angle', round(math.degrees(a), 1), 'w,h', round(w, 2), round(h, 2), 'label', repr(label))
            print('  full box x %.2f..%.2f y %.2f..%.2f' % (fullb[0], fullb[2], fullb[1], fullb[3]))
            print('  trim box x %.2f..%.2f y %.2f..%.2f' % (trimb[0], trimb[2], trimb[1], trimb[3]))
            print('  core box x %.2f..%.2f y %.2f..%.2f' % (coreb[0], coreb[2], coreb[1], coreb[3]))
            for on, od in dims.items():
                if on == nm: continue
                for ln in od['lines']:
                    if hits(fullb_rect := (cx, cy, a, w, h), ln):
                        tag = 'FULL'
                    elif hits(rect, ln):
                        tag = 'TRIM'
                    elif hits(core, ln):
                        tag = 'CORE'
                    else:
                        continue
                    print('   hit[%s] by %s %s' % (tag, on, [round(x, 2) for x in ln]))

analyze('工程图视图12', ['RD6', 'RD9', 'RD4', 'RD10'], {})
analyze('局部视图 II (1 : 2)', ['RD19', 'RD22'], {})
