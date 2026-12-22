# -*- coding: utf-8 -*-
import sys, os, collections
import win32com.client as w

try:
    app = w.GetActiveObject('AutoCAD.Application')
    print('Attached AutoCAD', app.Version)
except Exception as e:
    print('No active AutoCAD:', e)
    app = w.Dispatch('AutoCAD.Application')
    print('Started AutoCAD', app.Version)

files = sys.argv[1:]
for path in files:
    print('====', path)
    doc = app.Documents.Open(os.path.abspath(path), True)
    try:
        ms = doc.ModelSpace
        total = ms.Count
        regimes = {'DETAIL-I': (4600, 2750, 5920, 3750), 'DETAIL-II': (4600, 1400, 5920, 2400)}
        hits = {k: collections.Counter() for k in regimes}
        allc = collections.Counter()
        for i in range(total):
            e = ms.Item(i)
            name = e.ObjectName
            layer = e.Layer
            allc[name] += 1
            try:
                mn, mx = e.GetBoundingBox()
                b = (mn[0], mn[1], mx[0], mx[1])
            except Exception:
                continue
            cx = (b[0] + b[2]) / 2.0
            cy = (b[1] + b[3]) / 2.0
            for k, (x0, y0, x1, y1) in regimes.items():
                if x0 <= cx <= x1 and y0 <= cy <= y1:
                    hits[k][(name, layer)] += 1
        print('total', total, dict(allc.most_common(12)))
        for k in regimes:
            print(' ', k, sum(hits[k].values()), dict(hits[k].most_common(10)))
        # blocks named SW_BROKEN
        for i in range(doc.Blocks.Count):
            blk = doc.Blocks.Item(i)
            if 'BROKEN' in blk.Name.upper():
                print('  BLOCK', blk.Name, 'count', blk.Count)
                for j in range(blk.Count):
                    be = blk.Item(j)
                    print('    ', be.ObjectName, be.Layer)
    finally:
        try:
            doc.Close(False)
        except Exception as e:
            print('close err', e)
