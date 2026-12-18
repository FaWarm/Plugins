import os, sys, time, json, shutil
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
import diag, win32com.client
sys.stdout.reconfigure(encoding='utf-8')
src = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag\orig.slddrw'
tmp = os.path.join(os.path.dirname(__file__), 'xform_probe.slddrw')
shutil.copyfile(src, tmp)
sw = win32com.client.GetActiveObject('SldWorks.Application')
doc = sw.OpenDoc6(tmp, 3, 1, '', 0, 0)
time.sleep(1.0)
raw = sw.ActiveDoc
d = diag.mod.IDrawingDoc(raw._oleobj_)
vps = d.GetViews()
if len(vps) == 1 and isinstance(vps[0], tuple):
    vps = vps[0]
def bb(segs):
    if not segs: return None
    xs=[a for s in segs for a in (s[0],s[2])]; ys=[a for s in segs for a in (s[1],s[3])]
    return [round(min(xs),1), round(min(ys),1), round(max(xs),1), round(max(ys),1)]
for vp in vps:
    v = diag.mod.IView(vp._oleobj_)
    try: name = v.Name
    except Exception: continue
    try: dims = v.GetDisplayDimensions()
    except Exception: dims = None
    if not dims: continue
    outl = [round(x*1000,1) for x in v.GetOutline()]
    info = {'view': name, 'outline': outl}
    for meth in ('GetXform', 'GetViewXform', 'ModelToViewTransform'):
        try:
            obj = getattr(v, meth)
            if callable(obj): obj = obj()
            arr = [round(x,5) for x in obj] if obj is not None else None
            info[meth] = arr
        except Exception as e:
            info[meth] = 'ERR:' + str(e)[:80]
    try:
        p = v.GetPosition()
        info['pos'] = [round(x*1000,1) for x in p]
    except Exception as e:
        info['pos'] = 'ERR'
    try:
        pol = v.GetPolylines7(0)
        for key in ('ModelToViewTransform', 'GetXform', 'GetViewXform'):
            tr = info.get(key)
            if isinstance(tr, list) and len(tr) >= 13:
                segs = diag.parse_polylines(pol[1], tr)
                info['bb_' + key] = bb(segs)
    except Exception as e:
        info['polerr'] = str(e)
    print(json.dumps(info, ensure_ascii=False))
try: sw.CloseDoc(tmp)
except Exception: pass
