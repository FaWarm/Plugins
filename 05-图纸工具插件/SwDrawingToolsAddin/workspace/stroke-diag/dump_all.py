import os, sys, json
sys.path.insert(0, os.path.dirname(__file__))
import diag
import win32com.client

sw = win32com.client.GetActiveObject('SldWorks.Application')
raw = sw.ActiveDoc
d = diag.mod.IDrawingDoc(raw._oleobj_)
vps = d.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]

out = []
for idx, vp in enumerate(vps):
    v = diag.mod.IView(vp._oleobj_)
    try:
        name = v.Name
    except Exception:
        name = 'view%d' % idx
    dims = v.GetDisplayDimensions()
    if not dims:
        continue
    outline = [x*1000.0 for x in v.GetOutline()]
    mt = v.ModelToViewTransform
    matrix = list(mt.ArrayData) if mt is not None else None
    pol = v.GetPolylines7(0)
    proj = diag.parse_polylines(pol[1], matrix)
    rows = []
    for dp in dims:
        dd = diag.mod.IDisplayDimension(dp._oleobj_)
        ann = diag.mod.IAnnotation(dd.GetAnnotation()._oleobj_)
        pos = ann.GetPosition()
        x, y = pos[0]*1000.0, pos[1]*1000.0
        text = diag.dim_text(dd)
        try: val = str(dd.GetDimension2(0))
        except Exception: val = '?'
        try: hidden = ann.Visible != 1
        except Exception: hidden = None
        try: offset = bool(dd.OffsetText)
        except Exception: offset = None
        try: tname = dd.Type2
        except Exception: tname = -1
        wEst = diag.estimate_width(text, 3.5)
        side = diag.side_of(x, y, outline)
        data = dd.GetDisplayData()
        texts = []; lines = []
        if data is not None:
            try:
                nt0 = data.GetTextCount; nt = int(nt0() if callable(nt0) else nt0)
                for i in range(nt):
                    tp = data.GetTextPositionAtIndex(i); ang = data.GetTextAngleAtIndex(i)
                    h = data.GetTextHeightAtIndex(i)*1000.0; w = data.GetTextInBoxWidthAtIndex(i)*1000.0
                    cx = tp[0]*1000.0 + diag.math.cos(ang)*w/2; cy = tp[1]*1000.0 + diag.math.sin(ang)*w/2
                    hits = [s for s in proj if diag.seg_hits_rect(s, cx, cy, w/2, h/2, ang)]
                    texts.append({'cx':cx,'cy':cy,'angle':ang,'w':w,'h':h,'proj_hits':len(hits),'hit_segs':hits[:4]})
            except Exception: pass
            try:
                nl0 = data.GetLineCount; nl = int(nl0() if callable(nl0) else nl0)
                for i in range(nl):
                    ln = data.GetLineAtIndex3(i)
                    lines.append([ln[4]*1000.0, ln[5]*1000.0, ln[7]*1000.0, ln[8]*1000.0])
            except Exception: pass
        if side in ('左','右'):
            hw = 3.5/2; hh = max(wEst, 3.5)/2
        else:
            hw = max(wEst, 3.5)/2; hh = 3.5/2
        est = [s for s in proj if diag.seg_hits_rect(s, x, y, hw*0.75, hh*0.75, 0.0)]
        own = []
        for ln in lines:
            s = (ln[0], ln[1], ln[2], ln[3])
            for t in texts:
                if diag.seg_hits_rect(s, t['cx'], t['cy'], t['w']/2, t['h']/2, t['angle']):
                    own.append(ln); break
        rows.append({'name':diag.dd_name(dd),'text':text,'value':val,'type':tname,'x':x,'y':y,
                     'visible':not hidden,'offset':offset,'wEst':wEst,'side':side,'texts':texts,
                     'est_hits':len(est),'est_segs':est[:4],'own_line_hits':own,'lines':lines})
    out.append({'view':name,'outline':outline,'proj_count':len(proj),'proj':proj,'dims':rows})
    print('dumped', name, len(rows), 'proj', len(proj))

json.dump(out, open(os.path.join(os.path.dirname(__file__), 'all.json'), 'w', encoding='utf-8'), ensure_ascii=False)
print('total views', len(out), 'dims', sum(len(v['dims']) for v in out))
