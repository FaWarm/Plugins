import os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import diag, win32com.client

path = os.path.abspath(sys.argv[1])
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
        nm = '?'
    if nm != '剖面视图 C-C':
        continue
    members = [m for m in dir(v) if not m.startswith('_')]
    print('IView members:', ', '.join(members))
    for prop in ('Visible', 'IsVisible', 'Hidden', 'Layer', 'LayerName', 'Show', 'Scale', 'ScaleRatio', 'DisplayMode', 'Style'):
        try:
            print(prop, '=', getattr(v, prop))
        except Exception as e:
            print(prop, 'ERR', type(e).__name__)
    # view-specific display data?
    try:
        dd2 = v.GetDisplayData()
        print('view display data', dd2)
    except Exception as e:
        print('GetDisplayData ERR', e)
sw.CloseDoc(path)
