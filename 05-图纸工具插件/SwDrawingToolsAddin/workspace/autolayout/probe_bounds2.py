import os, sys, time, json, shutil
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
import diag, win32com.client
sys.stdout.reconfigure(encoding='utf-8')
src = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag\orig.slddrw'
tmp = os.path.join(os.path.dirname(__file__), 'bounds_probe.slddrw')
if os.path.exists(tmp):
    try: os.remove(tmp)
    except Exception:
        try:
            sw0 = win32com.client.GetActiveObject('SldWorks.Application')
            sw0.CloseDoc(tmp)
            os.remove(tmp)
        except Exception: pass
shutil.copyfile(src, tmp)
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(tmp, 3, 1, '', 0, 0)
time.sleep(1.0)
if doc is None:
    print('OPEN FAILED'); sys.exit(1)
raw = sw.ActiveDoc
d = diag.mod.IDrawingDoc(raw._oleobj_)
vps = d.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]
out = []
for idx, vp in enumerate(vps):
    v = diag.mod.IView(vp._oleobj_)
    try: name = v.Name
    except Exception: name = 'view%d' % idx
    try:
        dims = v.GetDisplayDimensions()
        nd = len(dims) if dims else 0
    except Exception:
        nd = 0
    if nd == 0:
        continue
    outl = [x*1000.0 for x in v.GetOutline()]
    mt = v.ModelToViewTransform
    matrix = list(mt.ArrayData) if mt is not None else None
    pol = v.GetPolylines7(0)
    raw_segs = diag.parse_polylines(pol[1], None) if pol else []
    tr_segs = diag.parse_polylines(pol[1], matrix) if (pol and matrix) else []
    def bb(segs):
        if not segs: return None
        xs=[a for s in segs for a in (s[0],s[2])]; ys=[a for s in segs for a in (s[1],s[3])]
        return [round(min(xs),1), round(min(ys),1), round(max(xs),1), round(max(ys),1)]
    # also polylines with other filter values
    filt = {}
    for f in (0,1,2):
        try:
            p2 = v.GetPolylines7(f)
            s2 = diag.parse_polylines(p2[1], matrix) if p2 else []
            filt[f] = {'n': len(s2), 'bb': bb(s2)}
        except Exception as e:
            filt[f] = str(e)
    row = {'view': name, 'outline': [round(x,1) for x in outl],
           'matrix': [round(x,4) for x in matrix] if matrix else None,
           'raw': {'n': len(raw_segs), 'bb': bb(raw_segs)},
           'tr': {'n': len(tr_segs), 'bb': bb(tr_segs)},
           'filters': filt}
    out.append(row)
    print('==', name)
    print('  outline', row['outline'])
    print('  matrix', row['matrix'])
    print('  raw', row['raw'])
    print('  tr ', row['tr'])
    print('  filters', filt)
    try:
        pos = v.GetPosition()
        print('  pos', [round(x*1000,1) for x in pos])
    except Exception as e:
        print('  pos err', e)
print('TOTAL', len(out))
json.dump(out, open(os.path.join(os.path.dirname(__file__), 'bounds_check.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
try: sw.CloseDoc(tmp)
except Exception as e: print('close err', e)
