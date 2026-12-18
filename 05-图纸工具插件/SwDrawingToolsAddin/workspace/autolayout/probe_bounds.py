import os, sys, time, math
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
import diag, win32com.client
sys.stdout.reconfigure(encoding='utf-8')
path = os.path.abspath(sys.argv[1])
wanted = sys.argv[2:] if len(sys.argv) > 2 else []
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
        nm = v.Name
    except Exception:
        continue
    if wanted and not any(w in nm for w in wanted):
        continue
    try:
        outl = [round(x*1000,1) for x in v.GetOutline()]
    except Exception as e:
        outl = str(e)
    try:
        pos = v.GetPosition()
    except Exception:
        try: pos = v.Position
        except Exception: pos = None
    try:
        tr = v.ModelToViewTransform
        tr = [round(x,4) for x in tr] if tr else None
    except Exception as e:
        tr = str(e)
    # polylines via raw data parse
    bounds = None
    try:
        data = v.GetPolylines7(2)  # swCrossHatchExclude = 2? use diag helper
    except Exception as e:
        data = None
    print('==', nm, 'outline', outl, 'pos', [round(x*1000,1) for x in pos] if pos else None)
    print('   transform', tr)
    try:
        trdata = v.Transform
        print('   view transform', [round(x,4) for x in trdata] if trdata else None)
    except Exception as e:
        print('   view transform err', e)
sw.CloseDoc(path)
