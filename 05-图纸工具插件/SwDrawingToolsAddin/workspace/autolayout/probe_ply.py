import os, sys, time, shutil
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
import diag, win32com.client
from collections import Counter
src = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag\orig.slddrw'
tmp = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ply_probe4.slddrw')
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
    if nm not in ('剖面视图 A-A', '工程图视图11'):
        continue
    for filt in (0, 1):
        vals = [float(x) for x in v.GetPolylines7(filt)[1]]
        n = len(vals)
        i = 0
        recs = []
        segs = 0
        brk = None
        while i < n:
            if n - i < 9 or (vals[i] == 0 and vals[i+1] == 0 and vals[i+8] == 0):
                brk = ('zerohead', i, [round(x, 4) for x in vals[i:i+9]])
                break
            start = i
            size = 0 if vals[i] == 0 else int(vals[i+1])
            if size < 0 or size > n - i - 9:
                brk = ('size', i, vals[i:i+6])
                break
            i += size + 8
            count = int(vals[i])
            i += 1
            recs.append((int(vals[start]), size, count, vals[start+2]))
            if count != int(vals[i-1]) or count < 0 or count > (n - i) // 3:
                brk = ('count', i-1, count, [round(x, 3) for x in vals[i-3:i+2]])
                break
            segs += max(0, count - 1)
            i += count * 3
        print(nm, 'filt', filt, 'n', n, 'recs', len(recs), 'segs', segs, 'end i', i, 'brk', brk)
        print('  types', Counter(r[0] for r in recs).most_common(6))
        print('  sizes', Counter(r[1] for r in recs).most_common(6))
        print('  counts', Counter(r[2] for r in recs).most_common(8))
sw.CloseDoc(tmp)
