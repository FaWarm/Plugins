import os, sys, time, glob, win32com.client
sys.path.insert(0, '.')
import diag

sw = win32com.client.GetActiveObject('SldWorks.Application')
cur = diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_).GetPathName()
print('cur', cur)
v = diag.get_view('', '工程图视图11')
try:
    ref = v.ReferencedDocument
    print('active-copy ref doc', ref)
except Exception as e:
    print('ref err', str(e)[:100])
cands = glob.glob(r'C:\Users\yujia\Desktop\**\*CJ03000218*\*.slddrw', recursive=True) + glob.glob(r'C:\Users\yujia\Desktop\**\CJ03000218*.slddrw', recursive=True)
print('desktop cands', cands[:5])
for path in cands[:1]:
    try:
        doc = sw.OpenDoc6(path, 3, 1, '', 0, 0)
        print('opened', doc is not None, path)
        time.sleep(1.0)
        d = diag.mod.IDrawingDoc(sw.ActiveDoc._oleobj_)
        vps = d.GetViews()
        if len(vps) == 1 and isinstance(vps[0], tuple):
            vps = vps[0]
        for vp in vps[:4]:
            vv = diag.mod.IView(vp._oleobj_)
            try:
                nm = vv.Name
            except Exception:
                nm = '?'
            try:
                print('  ', nm, 'viscomp', vv.GetVisibleComponentCount(), 'mode', vv.GetDisplayMode2())
            except Exception as e:
                print('  ', nm, 'ERR', str(e)[:80])
        sw.CloseDoc(path)
        time.sleep(1.0)
        print('after close cur', diag.mod.IModelDoc2(sw.ActiveDoc._oleobj_).GetPathName())
    except Exception as e:
        print('open err', str(e)[:150])
