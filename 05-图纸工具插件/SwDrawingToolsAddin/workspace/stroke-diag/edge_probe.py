import os, sys, win32com.client
sys.path.insert(0, '.')
import diag

sw = win32com.client.GetActiveObject('SldWorks.Application'); raw = sw.ActiveDoc
doc = diag.mod.IModelDoc2(raw._oleobj_)
v = diag.get_view('', '工程图视图11')
sm = diag.mod.ISelectionMgr(raw.SelectionManager._oleobj_)
r = v.GetPolylines7(0)
objs, b = r[0], list(r[1])
mt = list(v.ModelToViewTransform.ArrayData)
n = len(b); i = 0; polys = []
while i < n:
    if n - i < 9: break
    size = 0 if b[i] == 0 else int(b[i+1])
    i += size + 8
    cnt = int(b[i]); i += 1
    pts = []
    for j in range(cnt):
        x, y, z = b[i+3*j], b[i+3*j+1], b[i+3*j+2]
        sc = mt[12]
        px = (x*mt[0] + y*mt[3] + z*mt[6])*sc + mt[9]
        py = (x*mt[1] + y*mt[4] + z*mt[7])*sc + mt[10]
        pts.append((px*1000, py*1000))
    i += cnt*3
    polys.append(pts)
print('polys', len(polys), 'objs', len(objs))
target = None
for k, pts in enumerate(polys):
    xs = [p[0] for p in pts]; ys = [p[1] for p in pts]
    if len(pts) == 2 and abs(ys[0]-769.68) < 0.01 and abs(ys[1]-769.68) < 0.01 and min(xs) < 430 and max(xs) > 570:
        target = k
        print('target idx', k, pts, str(objs[k])[:70])
# also find a clearly visible dim line segment: RD28's (430.61,621.68)-(430.61,591.68) vertical at x=430.61
tvis = None
for k, pts in enumerate(polys):
    xs = [p[0] for p in pts]; ys = [p[1] for p in pts]
    if len(pts) == 2 and abs(xs[0]-430.61) < 0.01 and abs(xs[1]-430.61) < 0.01 and min(ys) < 592 and max(ys) > 621:
        tvis = k
        print('cand visible idx', k, pts)
if target is not None:
    o = objs[target]
    ent = diag.mod.IEntity(o._oleobj_)
    doc.ClearSelection2(True)
    try:
        ok = ent.Select4(False, None)
        cnt = sm.GetSelectedObjectCount2(-1)
        print('Select4', ok, 'count', cnt)
        for q in range(1, cnt+1):
            print('  sel', sm.GetSelectedObjectType3(q, -1), sm.GetSelectedObject6(q, -1))
    except Exception as e:
        print('Select4 ERR', e)
    doc.ClearSelection2(True)
    try:
        ok = v.SelectEntity(o, False)
        cnt = sm.GetSelectedObjectCount2(-1)
        print('View.SelectEntity', ok, 'count', cnt)
        for q in range(1, cnt+1):
            print('  sel', sm.GetSelectedObjectType3(q, -1), sm.GetSelectedObject6(q, -1))
    except Exception as e:
        print('SelectEntity ERR', e)
if tvis is not None:
    o = objs[tvis]
    doc.ClearSelection2(True)
    try:
        ok = diag.mod.IEntity(o._oleobj_).Select4(False, None)
        cnt = sm.GetSelectedObjectCount2(-1)
        print('VIS Select4', ok, 'count', cnt)
        for q in range(1, cnt+1):
            print('  sel', sm.GetSelectedObjectType3(q, -1), sm.GetSelectedObject6(q, -1))
    except Exception as e:
        print('VIS Select4 ERR', e)
doc.ClearSelection2(True)
