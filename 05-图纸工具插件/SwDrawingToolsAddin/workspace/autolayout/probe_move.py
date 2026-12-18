import os, sys, time
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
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

def dump(d, ann, tag):
    data = d.GetDisplayData()
    pos = ann.GetPosition()
    print(tag, 'annpos', round(pos[0]*1000, 2), round(pos[1]*1000, 2))
    nt = data.GetTextCount
    nt = nt() if callable(nt) else nt
    for i in range(nt):
        p = data.GetTextPositionAtIndex(i)
        print('   text', i, 'pos', round(p[0]*1000, 2), round(p[1]*1000, 2),
              'ang', round(data.GetTextAngleAtIndex(i), 3),
              'w', round(data.GetTextInBoxWidthAtIndex(i)*1000, 2),
              repr(data.GetTextAtIndex(i)))
    nl = data.GetLineCount
    nl = nl() if callable(nl) else nl
    lines = []
    for i in range(nl):
        l = data.GetLineAtIndex3(i)
        lines.append([round(l[k]*1000, 2) for k in (4, 5, 7, 8)])
    print('   lines', nl, lines)

found = []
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
        dims = dims[0]
    for dp in dims:
        try:
            d = diag.mod.IDisplayDimension(dp._oleobj_) if hasattr(dp, '_oleobj_') else dp
            ann = diag.mod.IAnnotation(d.GetAnnotation()._oleobj_)
            nm = diag.dd_name(d).split('@')[0]
        except Exception:
            continue
        if nm in wanted:
            found.append((vn, nm, d, ann))

for vn, nm, d, ann in found:
    print('==', vn, nm, 'type', d.GetType(), 'name', d.GetNameForSelection())
    pos = ann.GetPosition()
    x0, y0 = pos[0], pos[1]
    dump(d, ann, 'BEFORE')
    ok = ann.SetPosition2(x0 + 5/1000.0, y0, pos[2])
    print('move +5mm X ok', ok)
    dump(d, ann, 'AFTER X+5')
    ann.SetPosition2(x0, y0, pos[2])
    dump(d, ann, 'BACK')
    ok = ann.SetPosition2(x0, y0 + 5/1000.0, pos[2])
    print('move +5mm Y ok', ok)
    dump(d, ann, 'AFTER Y+5')
    ann.SetPosition2(x0, y0, pos[2])
sw.CloseDoc(path)
