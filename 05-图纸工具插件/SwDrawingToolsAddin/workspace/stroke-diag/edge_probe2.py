import os, sys, win32com.client
sys.path.insert(0, '.')
import diag

sw = win32com.client.GetActiveObject('SldWorks.Application'); raw = sw.ActiveDoc
v = diag.get_view('', '工程图视图11')
objs = v.GetPolylines7(0)[0]
for k in (105, 119, 0):
    o = objs[k]
    print('== idx', k)
    attrs = ['GetType', 'GetStartVertex', 'GetEndVertex', 'GetCurve', 'GetView', 'GetID', 'GetName', 'Visible', 'GetComponent', 'GetDrawingComponent']
    for attr in attrs:
        try:
            val = getattr(o, attr)
            if callable(val):
                try:
                    val = val()
                except Exception as e:
                    val = 'CALLERR ' + str(e)[:70]
            print('  attr', attr, '=', str(val)[:110])
        except Exception as e:
            pass
    try:
        ent = diag.mod.IEntity(o._oleobj_)
        print('  IEntity type', ent.GetType())
        try:
            print('  IsParametric?')
        except Exception:
            pass
    except Exception as e:
        print('  IEntity wrap err', str(e)[:80])
