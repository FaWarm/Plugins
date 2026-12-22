from pathlib import Path
import win32com.client as c,pythoncom as p
from win32com.client import VARIANT as V
from collections import Counter
import shutil
root=Path(__file__).resolve().parents[1]/'workspace'
out=root/'v3'
app=c.GetActiveObject('AutoCAD.Application')
old=app.ActiveDocument
def dims(d):
    s=d.SelectionSets.Add('SWTestDim')
    s.Select(5,None,None,V(p.VT_ARRAY|p.VT_I2,[0]),V(p.VT_ARRAY|p.VT_VARIANT,['DIMENSION']))
    a=[c.dynamic.Dispatch(x._oleobj_) for x in s]
    s.Delete()
    return a
import ezdxf,uuid
def sig(d):
    file=out/(uuid.uuid4().hex+'.dxf')
    d.SaveAs(str(file),61)
    doc=ezdxf.readfile(file)
    return Counter((x.dxf.dimstyle,round(float(x.get_measurement()),5),x.dxf.text,x.dxf.layer,x.dimtype) for x in doc.modelspace().query('DIMENSION'))
src=app.Documents.Open(str(out/'ManualTest.dwg'),False)
dst=None
try:
    expected=sig(src)
    objects=dims(src)
    dst=app.Documents.Open(str(out/'target1.dwg'),False)
    before=sig(dst)
    defaults=lambda:tuple(dst.GetVariable(k) for k in 'DIMSTYLE DIMSCALE DIMTXT DIMASZ DIMGAP'.split())
    pre=defaults()
    src.CopyObjects(V(p.VT_ARRAY|p.VT_DISPATCH,objects),dst.ModelSpace)
    dst.Regen(1)
    after=sig(dst)
    print(len(objects),sum(before.values()),sum(after.values()),pre,defaults(),sum((expected+before-after).values()),flush=True)
    print(list((expected+before-after).items())[:2],list((after-before-expected).items())[:2])
    assert expected and before and after==before+expected and pre==defaults()
    dst.SaveAs(str(out/'跨图复制1.dwg'),64)
    print('PASS')
finally:
    if dst is not None:dst.Close(False)
    src.Close(False)
    old.Activate()




