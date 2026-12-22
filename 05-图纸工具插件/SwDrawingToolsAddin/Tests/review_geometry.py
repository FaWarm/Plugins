import csv, math, html
from collections import defaultdict,Counter
from itertools import product
from pathlib import Path

root=Path(__file__).resolve().parents[1]/'workspace'
out=root/'followup2'
data=defaultdict(list)
views=defaultdict(set)
for row in (out/'geometry.tsv').read_text(encoding='utf-8-sig').splitlines():
    v,n,k,*p=row.split('\t')
    data[v,n,k].append(tuple(map(float,p)))
    if n: views[v].add(n)

def local(s, box):
    x,y,a,w,h,_=box
    c,d=math.cos(a),math.sin(a)
    u,v,X,Y=s
    return ((u-x)*c+(v-y)*d,(v-y)*c-(u-x)*d,(X-x)*c+(Y-y)*d,(Y-y)*c-(X-x)*d)

def clip(s,w,h):
    x,y,X,Y=s
    lo,hi=0.,1.
    for origin,delta,limit in [(x,X-x,w),(y,Y-y,h)]:
        if abs(delta)<1e-12:
            if abs(origin)>=limit:return False
        else:
            a,b=sorted(((-limit-origin)/delta,(limit-origin)/delta))
            lo,hi=max(lo,a),min(hi,b)
            if lo>=hi:return False
    return True

def pair(s,t,rule):
    x,y,X,Y=s
    u,v,U,V=t
    a,b=X-x,Y-y
    c,d=U-u,V-v
    l,m=math.hypot(a,b),math.hypot(c,d)
    if min(l,m)<.001:return False
    det=a*d-b*c
    if rule=='D02':
        if abs(det)<1e-10:return False
        i=((u-x)*d-(v-y)*c)/det
        j=((u-x)*b-(v-y)*a)/det
        return .02/l<i<1-.02/l and .02/m<j<1-.02/m
    if abs(det/l/m)>=.02:return False
    gap=abs((u-x)*b-(v-y)*a)/l
    p,q=sorted((((u-x)*a+(v-y)*b)/l,((U-x)*a+(V-y)*b)/l))
    return .05<gap<4.999 and min(q,l)-max(p,0)>=.1

def evidence(v,names,rule):
    p=data[v,'','P']
    boxes=data[v,names[0],'T']
    near=[]
    if rule=='D05':
        if not p or not boxes or any(not r[-1] for r in boxes):return None,boxes,[],[]
        near=[s for s in p if any(clip(local(s,r),r[3]/2+8,r[4]/2+8) for r in boxes)]
        hits=[s for s in near if any(clip(local(s,r),r[3]/2,r[4]/2) for r in boxes)]
        return bool(hits),boxes,near,hits
    l,r=([*data[v,n,'L'],*data[v,n,'A']] for n in names)
    if not l or not r:return None,[],l+r,[]
    hits=[s for st in product(l,r) if pair(*st,rule) for s in st]
    return bool(hits),[],l+r,hits

def render(filename,boxes,lines,hits):
    pos=[(r[0]-r[3],r[1]-r[4]) for r in boxes]+[(r[0]+r[3],r[1]+r[4]) for r in boxes]
    focus=hits or lines
    if not boxes:pos.extend((s[i],s[i+1]) for s in focus for i in (0,2))
    if not pos:return
    x=min(p[0] for p in pos)-3
    y=max(p[1] for p in pos)+3
    w=max(p[0] for p in pos)-x+3
    h=y-min(p[1] for p in pos)+3
    t=[f'<svg xmlns="http://www.w3.org/2000/svg" width="640" height="290" viewBox="{x:g} {-y:g} {w:g} {h:g}">']
    for group,color in [(lines,'#536678'),(hits,'#e43535')]:
        for a,b,c,d in group:t.append(f'<path d="M {a:g} {-b:g} L {c:g} {-d:g}" stroke="{color}" fill="none" vector-effect="non-scaling-stroke"/>')
    for a,b,c,d,e,_ in boxes:
        t.append(f'<rect x="{a-d/2:g}" y="{-b-e/2:g}" width="{d:g}" height="{e:g}" transform="rotate({-math.degrees(c):g} {a:g} {-b:g})" fill="#efc13166" stroke="#685000" vector-effect="non-scaling-stroke"/>')
    (out/filename).write_text(''.join(t)+'</svg>',encoding='utf8')

with (root/'followup/标注抽查.csv').open(encoding='utf-8-sig') as f:rows=list(csv.reader(f))
known=set()
index=['<meta charset=utf-8><h1>标注局部几何</h1><p>黄框为文字范围，红线为触发几何。坐标取自 SolidWorks，判定由独立脚本计算。</p>']
counts=Counter()
for i,row in enumerate(rows[1:],1):
    if row[0]!='实图' or row[1] not in ('D02','D03','D05'):continue
    rule,v,n=row[1:4]
    names=n.split(' / ')
    known.add((v,rule,tuple(sorted(names))))
    state,boxes,lines,hits=evidence(v,names,rule)
    result={True:'命中',False:'待确认差异',None:'无法判断'}[state]
    name=f'case-{i:02}.svg'
    render(name,boxes,lines,hits)
    row.extend([result,name if (out/name).exists() else ''])
    index.append(f'<h2>{i} {html.escape(" ".join([rule,v,n,result]))}</h2>')
    if (out/name).exists():index.append(f'<img src="{name}">')
    counts[rule,result]+=1
rows[0].extend(['独立几何复核','局部图'])
for row in rows[1:]:
    row.extend(['']*(len(rows[0])-len(row)))
with (out/'逐项复核.csv').open('w',encoding='utf-8-sig',newline='') as f:csv.writer(f).writerows(rows)
(out/'index.html').write_text('\n'.join(index),encoding='utf8')
print(counts)
# Survey unreported candidates across every view with available geometry.
from itertools import combinations
from math import hypot
suspects=[]
for v,names in views.items():
    for n in sorted(names):
        if (v,'D05',(n,)) not in known:
            state,boxes,lines,hits=evidence(v,[n],'D05')
            if state:suspects.append((v,'D05',n,boxes,lines,hits))
    for a,b in combinations(sorted(names),2):
        for rule in ('D02','D03'):
            if (v,rule,(a,b)) in known:continue
            if rule=='D03':
                left,right=data[v,a,'L'],data[v,b,'L']
                hits=[s for st in product(left,right) if pair(*st,rule) for s in st]
                if hits:suspects.append((v,rule,a+' / '+b,[],left+right,hits))
            else:
                state,boxes,lines,hits=evidence(v,[a,b],rule)
                if state:suspects.append((v,rule,a+' / '+b,boxes,lines,hits))
with (out/'漏报候选.csv').open('w',encoding='utf-8-sig',newline='') as f:
    writer=csv.writer(f)
    writer.writerow(['视图','规则','对象','局部图'])
    for i,(v,rule,n,boxes,lines,hits) in enumerate(suspects,1):
        name=f'candidate-{i:02}.svg'
        render(name,boxes,lines,hits)
        writer.writerow([v,rule,n,name])
print('Unreported',Counter(row[1] for row in suspects))

