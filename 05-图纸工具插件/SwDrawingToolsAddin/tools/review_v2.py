from pathlib import Path
import csv, collections, html
from PIL import Image
root=Path(__file__).resolve().parents[1]
out=root/'workspace/v2'
base=root/'workspace/round2'
files=set(base.rglob('*.png'))
groups=[]
def pair(*names):
    paths=[base/(n+'.png') for n in names]
    if all(p in files for p in paths):
        groups.append(paths)
        files.difference_update(paths)
for k in ['title','note1','note2']:
    pair('compare/sw_'+k,'compare/dg_'+k,'compare/cmp_'+k)
    pair('fontfix/fixed_'+k,'fontfix/fontfix_'+k)
    pair('fontfix/probe_raw_'+k,'fontfix/probe_fix_'+k)
for k in ['title','tech','full']:
    pair('fixed/fixed_pdf_'+k,'fixed/fixed_'+k)
pair('v10_bug_before_fix','v10_fix_before_edit','v10_fix_after_edit')
pair('v13_bug_before_fix','v13_fix_view','v14_fix_view')
s=['<meta charset=utf-8><style>body{background:#eee;font:16px sans-serif}section{display:flex;margin-bottom:20px}a{width:33%;padding:6px}img{width:100%}</style><h1>历史截图对照</h1>']
with (out/'images.csv').open('w',encoding='utf-8-sig',newline='') as f:
    w=csv.writer(f)
    w.writerow(['组','路径','宽','高'])
    for i,g in enumerate(groups+[[p] for p in sorted(files)],1):
        if len(g)==1 and i==len(groups)+1:s.append('<h2>其他历史截图（未配对）</h2>')
        s.append('<section>')
        for p in g:
            try: Image.open(p).verify()
            except OSError:
                print(p.name,p.stat().st_size)
                w.writerow([i,p.relative_to(base),'解码失败',''])
                continue
            with Image.open(p) as im:
                im.load()
                w.writerow([i,p.relative_to(base),*im.size])
            u=html.escape('../round2/'+p.relative_to(base).as_posix())
            s.append(f'<a href="{u}">{u[10:]}<img loading=lazy src="{u}"></a>')
        s.append('</section>')
(out/'index.html').write_text(''.join(s),encoding='utf8')
print(len(groups),len(files))
with (root/'workspace/p1-b/manual-sample.csv').open(encoding='utf-8-sig') as f:
    rows=list(csv.reader(f))[1:]
counts=collections.Counter()
for r in rows:
    a,b=r[4].strip(),r[7].strip()
    result={'':'待标注','无法判断':'无法判断','是':'命中' if a=='是' else '漏报','否':'误报' if a=='是' else '正确排除'}[b]
    counts[r[0],r[1],result]+=1
with (out/'manual-summary.csv').open('w',encoding='utf-8-sig',newline='') as f:
    w=csv.writer(f)
    w.writerow(['来源','规则','判定','数量'])
    for k,v in sorted(counts.items()):w.writerow([*k,v])
print(len(rows))


import re
sample=out/'Retest.SLDDRW'
def read(probe):
    return Path(str(sample)+'.'+probe+'Probe.txt').read_text(encoding='utf-8-sig')
actual=collections.Counter()
for line in read('RegionScan').splitlines():
    if line.startswith('VIEW '):
        view=line[5:].split(' type=')[0]
    if line.startswith('  OUTSIDE '):
        actual.update((view,x) for x in line.strip()[8:].split(','))
expected=collections.Counter(re.findall(r'^\[W\] D07 (.*?) \| (.*?) \|',read('Check'),re.M))
assert expected and actual==expected,(actual-expected,expected-actual)
assert '工程图视图11 type=7 跨框' in read('RegionScan')
assert 0<sum(n for (v,x),n in actual.items() if v=='工程图视图11')<71
print('PASS',sum(actual.values()),collections.Counter(v for v,x in actual.elements()))
