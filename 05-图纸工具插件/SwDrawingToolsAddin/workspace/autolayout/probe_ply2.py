import os, sys, time, shutil
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
import diag, win32com.client
src = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag\orig.slddrw'
tmp = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ply_probe5.slddrw')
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
    if nm not in ('剖面视图 A-A', '工程图视图11', '工程图视图13', '工程图视图26', '剖面视图 H-H', '剖面视图 B-B'):
        continue
    for filt in (0, 1):
        vals = [float(x) for x in v.GetPolylines7(filt)[1]]
        n = len(vals); i = 0
        pts = []
        while i < n:
            if n - i < 9 or (vals[i] == 0 and vals[i+1] == 0 and vals[i+8] == 0):
                break
            size = 0 if vals[i] == 0 else int(vals[i+1])
            i += size + 8
            count = int(vals[i]); i += 1
            if count < 0 or count > (n - i) // 3:
                break
            for j in range(count):
                k = i + j*3
                if k + 2 < n:
                    pts.append((vals[k], vals[k+1], vals[k+2]))
            i += count * 3
        xs=[p[0] for p in pts]; ys=[p[1] for p in pts]; zs=[p[2] for p in pts]
        print(nm, 'f', filt, 'npts', len(pts), 'rawX', round(min(xs),3), round(max(xs),3),
              'rawY', round(min(ys),3), round(max(ys),3), 'rawZ', round(min(zs),3), round(max(zs),3))
sw.CloseDoc(tmp)
