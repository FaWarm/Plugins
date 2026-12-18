import json, math, sys
sys.path.insert(0, '.')
import diag

def corrected(t):
    a = t['angle']
    return (t['cx'] - math.sin(a) * t['h'] / 2, t['cy'] + math.cos(a) * t['h'] / 2)

def segs_of(d):
    return [tuple([d['x'], d['y'], d['x'] + 0.0, d['y']])]

data = json.load(open('orig_all.json', encoding='utf-8'))
# 1) overlapping text pairs using actual rects (corrected)
print('== actual text overlaps (ratio>=0.25) not caught by old estimate boxes')
for vi in data:
    dims = [d for d in vi['dims'] if d['visible']]
    for i in range(len(dims)):
        for j in range(i + 1, len(dims)):
            da, db = dims[i], dims[j]
            best = 0
            for ta in da['texts']:
                for tb in db['texts']:
                    ca = corrected(ta); cb = corrected(tb)
                    ra = (ca[0], ca[1], ta['angle'], ta['w'], ta['h'])
                    rb = (cb[0], cb[1], tb['angle'], tb['w'], tb['h'])
                    ratio = diag.seg_hits_rect  # placeholder
                    # use simple SAT overlap ratio via polygon clipping not needed: approximate AABB ratio
                    def box(r):
                        cx, cy, ang, w, h = r
                        hx = abs(math.cos(ang)) * w / 2 + abs(math.sin(ang)) * h / 2
                        hy = abs(math.sin(ang)) * w / 2 + abs(math.cos(ang)) * h / 2
                        return (cx - hx, cy - hy, cx + hx, cy + hy)
                    A = box(ra); B = box(rb)
                    ox = min(A[2], B[2]) - max(A[0], B[0]); oy = min(A[3], B[3]) - max(A[1], B[1])
                    if ox > 0 and oy > 0:
                        # use actual oriented overlap? approximate min ratio
                        minw = min(A[2] - A[0], B[2] - B[0]); minh = min(A[3] - A[1], B[3] - B[1])
                        val = min(ox / minw, oy / minh)
                        best = max(best, val)
            if best >= 0.25:
                print('%s %s(%s) / %s(%s): actualAABBoverlap=%.2f pos=(%.1f,%.1f)/(%.1f,%.1f) wEst=%.1f/%.1f' % (
                    vi['view'], da['name'].split('@')[0], da['text'][:12], db['name'].split('@')[0], db['text'][:12],
                    best, da['x'], da['y'], db['x'], db['y'], da['wEst'], db['wEst']))
