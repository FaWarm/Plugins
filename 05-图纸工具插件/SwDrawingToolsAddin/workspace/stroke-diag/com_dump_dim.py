import os, sys, time, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client
sys.stdout.reconfigure(encoding='utf-8')

path = os.path.abspath(sys.argv[1])
wanted = sys.argv[2:]
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
time.sleep(1.0)
dd = diag.mod.IDrawingDoc(sw.ActiveDoc._oleobj_)
vps = dd.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]
for vp in vps:
    v = diag.mod.IView(vp._oleobj_)
    try:
        vn = v.Name
    except Exception:
        continue
    dims = v.GetDisplayDimensions()
    if not dims:
        continue
    if len(dims) == 1 and isinstance(dims[0], tuple):
        pass
    for dp in dims:
        try:
            d = diag.mod.IDisplayDimension(dp._oleobj_) if hasattr(dp, '_oleobj_') else dp
            ann = diag.mod.IAnnotation(d.GetAnnotation()._oleobj_)
            nm = diag.dd_name(d).split('@')[0]
        except Exception:
            continue
        vf = os.environ.get('SW_VIEW_FILTER')
        if vf and vf not in vn:
            continue
        if nm not in wanted:
            continue
        dd2 = d.GetDisplayData()
        nt = dd2.GetTextCount
        nt = nt() if callable(nt) else nt
        nl = dd2.GetLineCount
        nl = nl() if callable(nl) else nl
        pos0 = ann.GetPosition()
        print('DIM', vn, nm, 'annpos', round(pos0[0]*1000,3), round(pos0[1]*1000,3), 'texts', nt, 'lines', nl)
        for i in range(nt):
            pos = dd2.GetTextPositionAtIndex(i)
            print('   text', i, 'pos', round(pos[0]*1000, 3), round(pos[1]*1000, 3),
                  'ang', round(dd2.GetTextAngleAtIndex(i), 4),
                  'w', round(dd2.GetTextInBoxWidthAtIndex(i)*1000, 3),
                  'h', round(dd2.GetTextHeightAtIndex(i)*1000, 3),
                  'label', repr(dd2.GetTextAtIndex(i)))
        for i in range(nl):
            ln = dd2.GetLineAtIndex3(i)
            print('   line', i, [round(ln[k]*1000, 3) for k in (4, 5, 7, 8)])
sw.CloseDoc(path)
