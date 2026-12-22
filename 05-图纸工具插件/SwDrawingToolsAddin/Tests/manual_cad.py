import json,csv,shutil,sys,os
from pathlib import Path
import win32com.client as c
import pythoncom
from win32com.client import VARIANT
root=Path(__file__).resolve().parents[1]
out=Path(sys.argv[2]).resolve() if len(sys.argv)>2 else root/'workspace/v3'
profile=json.loads((Path(os.environ['LOCALAPPDATA'])/'SwDrawingToolsAddin/config/dwg-style-profile.json').read_text('utf-8-sig'))
app=c.GetActiveObject('AutoCAD.Application')
old=app.ActiveDocument if app.Documents.Count else None
src=Path(sys.argv[1]).resolve()
test=out/'手动标注验收.dwg'
assert all(x.FullName.lower()!=str(test).lower() for x in app.Documents)
shutil.copyfile(src,test)
d=app.Documents.Open(str(test))
rows=[]
def check(group,name,want,got):
    ok=want==got or str(want).lower()==str(got).lower()
    rows.append([group,name,want,got,'通过' if ok else '失败'])
def pt(x,y):return VARIANT(pythoncom.VT_ARRAY|pythoncom.VT_R8,[x,y,0.])
def command(cmd):
    n=m.Count
    d.SendCommand(cmd+'\n')
    assert m.Count==n+1,(cmd,n,m.Count)
    return c.dynamic.Dispatch(m.Item(n)._oleobj_)
try:
    m=d.ModelSpace
    for k,v in dict(CECOLOR='BYLAYER',DIMLAYER='08标注层',DIMSTYLE='线性标注',DIMTXT=3.5,DIMASZ=3.,DIMGAP=1.,DIMCLRD=256,DIMCLRE=256,DIMCLRT=2,DIMSCALE=5.).items():
        check('默认',k,v,d.GetVariable(k))
    for i,r in enumerate(profile['layers']):
        name=r['name']
        l=d.Layers.Item(name)
        d.ActiveLayer=l
        y=10000+i*150
        check(name,'层属性', (r['color'],r['linetype'],round(r['lineweight']*100)),(l.color,l.Linetype,l.Lineweight))
        line=command(f'_.LINE _non 10000,{y} _non 10200,{y}\n')
        check(name,'新线',(name,256,'ByLayer',-1),(line.Layer,line.color,line.Linetype,line.Lineweight))
        dim=command(f'_.DIMLINEAR _non 10000,{y} _non 10200,{y} _non 10100,{y+60}')
        check(name,'新尺寸',('08标注层','线性标注',200.,3.5,3.,1.,256,256,2),(dim.Layer,dim.StyleName,dim.Measurement,dim.TextHeight,dim.ArrowheadSize,dim.TextGap,dim.DimensionLineColor,dim.ExtensionLineColor,dim.TextColor))
    t=profile['template_styles']
    d.ActiveLayer=d.Layers.Item('11文本层')
    for i,s in enumerate(t['text_styles']):
        name=s['name']
        d.ActiveTextStyle=d.TextStyles.Item(name)
        a=m.AddText('ABC123',pt(10400,10000+i*150),17.5)
        check('文字',name,(name,'11文本层',256),(a.StyleName,a.Layer,a.color))
    d.ActiveLayer=d.Layers.Item('08标注层')
    for i,s in enumerate(t['dim_styles']):
        name=s['name']
        d.ActiveDimStyle=d.DimStyles.Item(name)
        y=10000+i*150
        a=command(f'_.DIMLINEAR _non 11000,{y} _non 11200,{y} _non 11100,{y+60}')
        # AutoCAD resolves the linear child of a dimension style family.
        s=next((x for x in t['dim_styles'] if x['name']==name+'$0'),s)
        check('标注',name,(s['name'],'08标注层',200.),(a.StyleName,a.Layer,a.Measurement))
        if 'dimasz' in s:check(name,'箭头与间距',(s['dimasz'],s['dimgap']),(a.ArrowheadSize,a.TextGap))
    d.ActiveDimStyle=d.DimStyles.Item('线性标注')
    d.ActiveTextStyle=d.TextStyles.Item('Standard')
    for k in ['DIMTXT','DIMCLRD','DIMCLRE','DIMCLRT']:
        check('切回默认',k,{'DIMTXT':3.5,'DIMCLRD':256,'DIMCLRE':256,'DIMCLRT':2}[k],d.GetVariable(k))
    for i,(key,fn) in enumerate([('半径标注',m.AddDimRadial),('直径标注',m.AddDimDiametric)]):
        d.ActiveDimStyle=d.DimStyles.Item(key)
        y=10500+i*400
        a=c.dynamic.Dispatch(fn(pt(12000,y),pt(12100,y),50.)._oleobj_)
        check(key,'专用尺寸',(key,100.,3.,1.),(a.StyleName,a.Measurement,a.ArrowheadSize,a.TextGap))
    d.ActiveDimStyle=d.DimStyles.Item('角度标注')
    a=c.dynamic.Dispatch(m.AddDimAngular(pt(12000,11500),pt(12100,11500),pt(12000,11600),pt(12080,11580))._oleobj_)
    check('角度标注','专用尺寸',('角度标注',90.,3.,1.),(a.StyleName,round(a.Measurement*180/3.141592653589793,5),a.ArrowheadSize,a.TextGap))
    d.ActiveDimStyle=d.DimStyles.Item('线性标注')
    d.ActiveLayer=d.Layers.Item('09参考引线层')
    leader=m.AddLeader(VARIANT(pythoncom.VT_ARRAY|pythoncom.VT_R8,[13000.,10000.,0.,13100.,10100.,0.,13200.,10100.,0.]),None,1)
    check('09参考引线层','引线',('09参考引线层',256,'ByLayer'),(leader.Layer,leader.color,leader.Linetype))
    d.ActiveLayer=d.Layers.Item('10剖面线层')
    circle=m.AddCircle(pt(13000,10500),100.)
    hatch=m.AddHatch(1,'ANSI31',True)
    hatch.AppendOuterLoop(VARIANT(pythoncom.VT_ARRAY|pythoncom.VT_DISPATCH,[circle]))
    hatch.Evaluate()
    check('10剖面线层','填充',('10剖面线层',256,'ANSI31'),(hatch.Layer,hatch.color,hatch.PatternName))
    d.ActiveLayer=d.Layers.Item('12文本粗线层')
    txt=m.AddMText(pt(13000,11000),500.,'文字校验 ABC 123')
    check('12文本粗线层','多行文字',('12文本粗线层','Standard',256),(txt.Layer,txt.StyleName,txt.color))
    d.ActiveLayer=d.Layers.Item('08标注层')
    d.Save()
finally:
    with (out/'验收.csv').open('w',encoding='utf-8-sig',newline='') as f:
        w=csv.writer(f);w.writerow(['分组','项目','预期','实际','结论']);w.writerows(rows)
    d.Close(False)
    if old is not None: old.Activate()
    print(len(rows),sum(r[-1]=='失败' for r in rows))





