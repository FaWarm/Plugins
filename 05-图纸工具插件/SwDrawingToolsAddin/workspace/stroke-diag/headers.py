import os, glob, importlib.util, win32com.client, collections
GEN = glob.glob(os.path.join(os.environ.get('TEMP', r'C:\Users\yujia\AppData\Local\Temp'), 'gen_py', '3.13', '*.py'))[0]
spec = importlib.util.spec_from_file_location('swtypelib', GEN); mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)
sw = win32com.client.GetActiveObject('SldWorks.Application'); raw = sw.ActiveDoc
d = mod.IDrawingDoc(raw._oleobj_); vps = d.GetViews(); vps = vps[0] if len(vps) == 1 else vps
v = [mod.IView(x._oleobj_) for x in vps if mod.IView(x._oleobj_).Name == '工程图视图11'][0]
b = list(v.GetPolylines7(0)[1])
mt = list(v.ModelToViewTransform.ArrayData)
n = len(b); i = 0; polys = []
while i < n:
    if n - i < 9 or (b[i] == 0 and b[i+1] == 0 and b[i+8] == 0): break
    size = 0 if b[i] == 0 else int(b[i+1])
    hdr = tuple(round(x, 3) for x in b[i:i+8])
    i += size + 8
    cnt = int(b[i]); i += 1
    pts = []
    for j in range(cnt):
        x, y, z = b[i+3*j], b[i+3*j+1], b[i+3*j+2]
        sc = mt[12]
        px = (x*mt[0] + y*mt[3] + z*mt[6])*sc + mt[9]
        py = (x*mt[1] + y*mt[4] + z*mt[7])*sc + mt[10]
        pts.append((px*1000, py*1000))
    i += cnt * 3
    polys.append((hdr, pts))
print('polys', len(polys), 'headers', collections.Counter(p[0] for p in polys).most_common(10))
for hdr, pts in polys:
    ys = [p[1] for p in pts]; xs = [p[0] for p in pts]
    if max(ys) > 769.6 and min(ys) < 769.8 and max(xs) - min(xs) > 50:
        print('target hdr', hdr, 'npts', len(pts), 'bbox', round(min(xs), 1), round(max(xs), 1), round(min(ys), 1), round(max(ys), 1), 'firstpts', [(round(x, 1), round(y, 1)) for x, y in pts[:3]])
print('long horizontal polys:')
for hdr, pts in polys:
    ys = [p[1] for p in pts]; xs = [p[0] for p in pts]
    if len(pts) >= 2 and max(ys) - min(ys) < 0.1 and max(xs) - min(xs) > 40:
        print(' hdr', hdr, 'y', round(ys[0], 2), 'x', round(min(xs), 1), round(max(xs), 1), 'n', len(pts))
