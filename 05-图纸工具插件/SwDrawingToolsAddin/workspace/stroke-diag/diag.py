import os, sys, glob, importlib.util, json, math
import win32com.client, pythoncom

GEN = glob.glob(os.path.join(os.environ.get('TEMP', r'C:\Users\yujia\AppData\Local\Temp'), 'gen_py', '3.13', '*.py'))[0]
spec = importlib.util.spec_from_file_location('swtypelib', GEN)
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)

def get_view(path, name='工程图视图11'):
    sw = win32com.client.GetActiveObject('SldWorks.Application')
    raw = sw.ActiveDoc
    if raw is None:
        return None
    d = mod.IDrawingDoc(raw._oleobj_)
    vps = d.GetViews()
    if len(vps) == 1 and isinstance(vps[0], tuple):
        vps = vps[0]
    for vp in vps:
        v = mod.IView(vp._oleobj_)
        if v.Name == name:
            return v
    return None

def plain(x):
    if isinstance(x, tuple):
        return [plain(y) for y in x]
    if isinstance(x, list):
        return [plain(y) for y in x]
    try:
        if isinstance(x, (int, float, str)) or x is None:
            return x
        return float(x)
    except Exception:
        return str(x)

def parse_polylines(data, matrix=None):
    segs = []
    if data is None:
        return segs
    if isinstance(data, tuple):
        data = list(data)
    # skip leading non-numeric wrappers if any
    vals = []
    for x in data:
        try:
            vals.append(float(x))
        except Exception:
            vals.append(0.0)
    i = 0
    n = len(vals)
    # replicate LayoutSpace.ReadPolylines with SW 2022 padding handling
    while i < n:
        if n - i < 9 or (vals[i] == 0 and vals[i+1] == 0 and vals[i+8] == 0):
            if any(vals[k] != 0 for k in range(i, n)):
                break
            break
        size = 0 if vals[i] == 0 else int(vals[i+1])
        if size < 0 or size > n - i - 9:
            break
        i += size + 8
        count = int(vals[i]); i += 1
        if count != int(vals[i-1]) or count < 0 or count > (n - i) // 3:
            break
        for j in range(1, count):
            k = i + j * 3
            x, y = vals[k-3], vals[k-2]
            dx, dy = vals[k] - x, vals[k+1] - y
            if matrix is not None:
                z = vals[k-1]; dz = vals[k+2] - z; scale = matrix[12]
                px = (x*matrix[0] + y*matrix[3] + z*matrix[6])*scale + matrix[9]
                vx = (dx*matrix[0] + dy*matrix[3] + dz*matrix[6])*scale
                y = (x*matrix[1] + y*matrix[4] + z*matrix[7])*scale + matrix[10]
                dy = (dx*matrix[1] + dy*matrix[4] + dz*matrix[7])*scale
                x, dx = px, vx
            if dx != 0 or dy != 0:
                segs.append((x*1000.0, y*1000.0, (x+dx)*1000.0, (y+dy)*1000.0))
        i += count * 3
    return segs

def seg_hits_rect(seg, cx, cy, halfw, halfh, angle=0.0):
    # oriented rect (angle) vs segment, endpoint contact excluded via eps in TextRect.Hits
    x1, y1, x2, y2 = seg
    ca, sa = math.cos(angle), math.sin(angle)
    ux, uy = ca, sa
    vx, vy = -sa, ca
    mx, my = (x1+x2)/2 - cx, (y1+y2)/2 - cy
    dx, dy = (x2-x1)/2, (y2-y1)/2
    eps = 0.001
    w = halfw*2; h = halfh*2
    if abs(ux*mx + uy*my) > w/2 + abs(ux*dx + uy*dy) + eps: return False
    if abs(vx*mx + vy*my) > h/2 + abs(vx*dx + vy*dy) + eps: return False
    ln = math.hypot(dx, dy)
    if ln < eps: return False
    nx, ny = -dy/ln, dx/ln
    radius = abs(nx*ux + ny*uy)*w/2 + abs(nx*vx + ny*vy)*h/2
    return abs(nx*mx + ny*my) <= radius + eps

def estimate_width(text, h):
    s = (text or '').strip()
    if len(s) == 0:
        return h * 3
    return max(h * 2, len(s) * h * 0.62)

def side_of(x, y, outline):
    l, b, r, t = outline
    dx = x - (l + r) / 2; dy = y - (b + t) / 2
    nearx = min(abs(x - l), abs(r - x)); neary = min(abs(y - b), abs(t - y))
    vertical = nearx <= neary or abs(dx) > abs(dy) * 1.25
    if vertical:
        return '右' if x >= (l + r) / 2 else '左'
    return '上' if y >= (b + t) / 2 else '下'

def dim_text(dd):
    out = ''
    for part in [2, 3, 4, 5]:
        try:
            t = dd.GetText(part)
            if t: out += t
        except Exception:
            pass
    return out.strip()

def dd_name(dd):
    try:
        n = dd.GetNameForSelection()
        if n: return n
    except Exception:
        pass
    return '?'

def main():
    name = sys.argv[1] if len(sys.argv) > 1 else '工程图视图11'
    outpath = sys.argv[2] if len(sys.argv) > 2 else None
    v = get_view('', name)
    if v is None:
        print('view not found'); return
    outline_raw = v.GetOutline()
    outline = [x*1000.0 for x in outline_raw]
    mt = v.ModelToViewTransform
    matrix = list(mt.ArrayData) if mt is not None else None
    pol = v.GetPolylines7(0)
    proj = parse_polylines(pol[1], matrix)
    dims = v.GetDisplayDimensions()
    rows = []
    for dp in dims:
        dd = mod.IDisplayDimension(dp._oleobj_)
        ann = mod.IAnnotation(dd.GetAnnotation()._oleobj_)
        pos = ann.GetPosition()
        x, y = pos[0]*1000.0, pos[1]*1000.0
        text = dim_text(dd)
        try: tname = dd.Type2
        except Exception: tname = -1
        try: hidden = ann.Visible != 1
        except Exception: hidden = None
        try: offset = bool(dd.OffsetText)
        except Exception: offset = None
        wEst = estimate_width(text, 3.5)
        side = side_of(x, y, outline)
        data = dd.GetDisplayData()
        if data is None:
            try: data = dd.IGetDisplayData()
            except Exception: pass
        # data may be wrapped tuple
        texts = []; lines = []; arcs = []
        if data is not None:
            if isinstance(data, tuple):
                # locate variant element
                cand = [z for z in data if z is not None]
                data = cand[0] if cand else None
            if data is not None:
                try:
                    nt0 = data.GetTextCount
                    nt = nt0() if callable(nt0) else nt0
                    for i in range(int(nt)):
                        tp = data.GetTextPositionAtIndex(i)
                        ang = data.GetTextAngleAtIndex(i)
                        h = data.GetTextHeightAtIndex(i)*1000.0
                        w = data.GetTextInBoxWidthAtIndex(i)*1000.0
                        texts.append({'pos':[tp[0]*1000.0, tp[1]*1000.0], 'angle':ang, 'h':h, 'w':w,
                                      'cx':tp[0]*1000.0 + math.cos(ang)*w/2,
                                      'cy':tp[1]*1000.0 + math.sin(ang)*w/2})
                except Exception as e:
                    texts_err = str(e)
                try:
                    nl0 = data.GetLineCount
                    nl = nl0() if callable(nl0) else nl0
                    for i in range(int(nl)):
                        ln = data.GetLineAtIndex3(i)
                        lines.append([ln[4]*1000.0, ln[5]*1000.0, ln[7]*1000.0, ln[8]*1000.0])
                except Exception: pass
                try:
                    na0 = data.GetArcCount
                    na = na0() if callable(na0) else na0
                    for i in range(int(na)):
                        ar = data.GetArcAtIndex(i)
                        arcs.append([ar[7]*1000.0, ar[8]*1000.0, ar[4]*1000.0, ar[5]*1000.0])
                except Exception: pass
        # evaluate hits
        text_info = []
        for t in texts:
            hw = t['w']/2; hh = t['h']/2
            hits = [s for s in proj if seg_hits_rect(s, t['cx'], t['cy'], hw, hh, t['angle'])]
            text_info.append({'cx':t['cx'],'cy':t['cy'],'angle':t['angle'],'w':t['w'],'h':t['h'],'proj_hits':len(hits),'hit_segs':hits[:6]})
        # estimated box per C#: HitsLine(x,y,w*.75,h*.75) with half sizes
        if side in ('左','右'):
            hw = 3.5/2; hh = max(wEst, 3.5)/2
        else:
            hw = max(wEst, 3.5)/2; hh = 3.5/2
        est_hits = [s for s in proj if seg_hits_rect(s, x, y, hw*0.75, hh*0.75, 0.0)]
        # lines/arcs that hit actual texts (own dim lines)
        own_line_hits = []
        for ln in lines:
            s = (ln[0], ln[1], ln[2], ln[3])
            for t in text_info:
                if seg_hits_rect(s, t['cx'], t['cy'], t['w']/2, t['h']/2, t['angle']):
                    own_line_hits.append(ln); break
        rows.append({'name': dd_name(dd), 'text': text, 'type': tname, 'x': x, 'y': y, 'visible': not hidden,
                     'offset': offset, 'wEst': wEst, 'side': side, 'texts': text_info,
                     'est_hits': len(est_hits), 'est_segs': est_hits[:6], 'own_line_hits': own_line_hits,
                     'nlines': len(lines), 'lines': lines, 'narcs': len(arcs), 'arcs': arcs})
    res = {'view': name, 'outline': outline, 'proj_count': len(proj), 'proj': proj, 'dims': rows}
    if outpath:
        json.dump(res, open(outpath, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
        print('written', outpath, 'dims', len(rows), 'proj', len(proj))
    else:
        print(json.dumps(res, ensure_ascii=False)[:2000])

if __name__ == '__main__':
    main()
