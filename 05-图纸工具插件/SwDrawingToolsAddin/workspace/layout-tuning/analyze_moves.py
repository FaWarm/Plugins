import re

p = 'workspace/layout-tuning/huazuo-probe.txt'
lines = open(p, encoding='utf-8', errors='replace').read().splitlines()
views = []
cur = None
for line in lines:
    if line.startswith('VIEW '):
        cur = {'name': line[5:], 'outline': None, 'dims': []}
        views.append(cur)
    elif cur is not None and line.strip().startswith('outline len='):
        nums = re.findall(r'-?\d+\.\d+|-?\d+', line[line.index('[') + 1:line.index(']')])
        cur['outline'] = [float(x) for x in nums]
    elif cur is not None and line.strip().startswith('[') and 'type=' in line:
        m = re.match(r'\s*\[(\d+)\] type=(\d+)', line)
        if m:
            cur['dims'].append({'idx': int(m.group(1)), 'type': int(m.group(2)), 'pos': None})
    elif cur is not None and line.strip().startswith('pos len=') and cur['dims']:
        nums = re.findall(r'-?\d+\.\d+|-?\d+', line[line.index('[') + 1:line.index(']')])
        cur['dims'][-1]['pos'] = [float(x) for x in nums]


def classify(item, left, bottom, right, top):
    x, y = item['x'], item['y']
    mx, my = (left + right) / 2, (bottom + top) / 2
    near_x = min(abs(x - left), abs(right - x))
    near_y = min(abs(y - bottom), abs(top - y))
    vertical = near_x <= near_y or abs(x - mx) > abs(y - my) * 1.25
    if vertical:
        return 'R' if x >= mx else 'L'
    return 'U' if y >= my else 'D'


def half_w(item, h):
    return h / 2 if item['side'] in ('L', 'R') else max(item['w'], h) / 2


def half_h(item, h):
    return max(item['w'], h) / 2 if item['side'] in ('L', 'R') else h / 2


margin, gap, row_gap, h = 8, 4, 6, 3.5
step = max(row_gap, h + gap)
moves = []
for view_index, view in enumerate(views):
    outline = view['outline']
    if not outline or not view['dims']:
        continue
    if len(outline) >= 6:
        left, bottom, right, top = outline[0] * 1000, outline[1] * 1000, outline[3] * 1000, outline[4] * 1000
    else:
        left, bottom, right, top = outline[0] * 1000, outline[1] * 1000, outline[2] * 1000, outline[3] * 1000
    mx, my = (left + right) / 2, (bottom + top) / 2
    items = []
    for dim in view['dims']:
        if dim['type'] != 2 or not dim['pos']:
            continue
        item = {
            'idx': dim['idx'],
            'x': dim['pos'][0] * 1000,
            'y': dim['pos'][1] * 1000,
            'w': h * 3,
        }
        item['ox'], item['oy'] = item['x'], item['y']
        item['nx'], item['ny'] = item['x'], item['y']
        item['side'] = classify(item, left, bottom, right, top)
        items.append(item)
    for _ in range(max(50, len(items) * 12)):
        changed = False
        for i, a in enumerate(items):
            for b in items[i + 1:]:
                overlap_x = min(a['nx'] + half_w(a, h), b['nx'] + half_w(b, h)) - max(a['nx'] - half_w(a, h), b['nx'] - half_w(b, h))
                overlap_y = min(a['ny'] + half_h(a, h), b['ny'] + half_h(b, h)) - max(a['ny'] - half_h(a, h), b['ny'] - half_h(b, h))
                need_x = 0.8 * min(2 * half_w(a, h), 2 * half_w(b, h))
                need_y = 0.8 * min(2 * half_h(a, h), 2 * half_h(b, h))
                if overlap_x > need_x and overlap_y > need_y:
                    oa = abs(a['nx'] - mx) if a['side'] in ('L', 'R') else abs(a['ny'] - my)
                    ob = abs(b['nx'] - mx) if b['side'] in ('L', 'R') else abs(b['ny'] - my)
                    mover = a if abs(oa - ob) > 0.2 else (a if a['idx'] > b['idx'] else b)
                    other = b if mover is a else a
                    if mover['side'] in ('L', 'R'):
                        sign = 1 if mover['side'] == 'R' else -1
                        need = half_w(mover, h) + half_w(other, h) + gap - abs(mover['nx'] - other['nx']) + 0.1
                        mover['nx'] += sign * max(need, step * 0.25)
                    else:
                        sign = 1 if mover['side'] == 'U' else -1
                        need = half_h(mover, h) + half_h(other, h) + gap - abs(mover['ny'] - other['ny']) + 0.1
                        mover['ny'] += sign * max(need, step * 0.25)
                    changed = True
                    break
            if changed:
                break
        if not changed:
            break
    for item in items:
        if abs(item['nx'] - item['ox']) > 0.2 or abs(item['ny'] - item['oy']) > 0.2:
            moves.append((view_index, view['name'][-12:], item['idx'], item['side'],
                          round(item['ox'], 1), round(item['oy'], 1),
                          round(item['nx'], 1), round(item['ny'], 1)))

print('moves', len(moves))
for move in moves[:120]:
    print(move)
