import os, sys, time, shutil
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
import diag, win32com.client
src = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag\orig.slddrw'
tmp = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'newbounds.slddrw')
shutil.copyfile(src, tmp)
sw = win32com.client.GetActiveObject('SldWorks.Application')
sw.OpenDoc6(tmp, 3, 1, '', 0, 0)
time.sleep(1)
raw = sw.ActiveDoc
d = diag.mod.IDrawingDoc(raw._oleobj_)
vps = d.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]
for vp in vps:
    v = diag.mod.IView(vp._oleobj_)
    try:
        nm = v.Name
    except Exception:
        continue
    dims = v.GetDisplayDimensions()
    if not dims:
        continue
    outl = [x*1000 for x in v.GetOutline()]
    xf = list(v.GetXform())
    cx, cy, sc = xf[0]*1000, xf[1]*1000, xf[2]
    # raw points via parser with matrix None (in mm)
    pol = v.GetPolylines7(1)
    segs = diag.parse_polylines(pol[1], None) if pol else []
    if segs:
        xs = [a*sc+cx for s in segs for a in (s[0], s[2])]
        ys = [b*sc+cy for s in segs for b in (s[1], s[3])]
        nb = [round(min(xs),1), round(min(ys),1), round(max(xs),1), round(max(ys),1)]
    else:
        nb = None
    inside = (nb is not None and nb[0] >= outl[0]-2 and nb[1] >= outl[1]-2 and
              nb[2] <= outl[2]+2 and nb[3] <= outl[3]+2)
    print(nm[:14], 'outl', [round(x,1) for x in outl], 'xc', round(cx,1), round(cy,1), round(sc,3),
          'new', nb, 'inside', inside)
sw.CloseDoc(tmp)
