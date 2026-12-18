import json, sys, math
sys.stdout.reconfigure(encoding='utf-8')
d = json.load(open(sys.argv[1], encoding='utf-8'))
for v in d:
    p = v.get('proj') or []
    if not p:
        print(v['view'], 'no proj', 'dims', len(v['dims']))
        continue
    xs = [a for seg in p for a in (seg[0], seg[2])]
    ys = [a for seg in p for a in (seg[1], seg[3])]
    tx = []
    ty = []
    for dim in v['dims']:
        for t in dim.get('texts') or []:
            tx.append(t['cx']); ty.append(t['cy'])
    print(v['view'], 'body', round(min(xs),1), round(min(ys),1), round(max(xs),1), round(max(ys),1),
          'outline', [round(a,1) for a in v.get('outline',[])],
          'texts', (round(min(tx),1), round(max(tx),1), round(min(ty),1), round(max(ty),1)) if tx else None,
          'dims', len(v['dims']), 'segs', len(p))
