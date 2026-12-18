import os, sys, time, win32com.client
sys.path.insert(0, '.')
import diag

sw = win32com.client.GetActiveObject('SldWorks.Application')
raw = sw.ActiveDoc
v = diag.get_view('', '工程图视图11')
def info(r):
    if isinstance(r, tuple):
        return 'tuple(%d): %s' % (len(r), [ (type(x).__name__, len(x) if hasattr(x, '__len__') else x) for x in r[:3] ])
    if hasattr(r, '__len__'):
        return '%s(%d)' % (type(r).__name__, len(r))
    return str(r)
for fn, args in [('GetPolylines7', (0,)), ('GetPolyLinesAndCurves', (0,)), ('GetPolylineCount5', (0,)), ('GetLines4', (0,)), ('GetArcs4', (0,)), ('GetPolyLineCount', (0,))]:
    if hasattr(v, fn):
        try:
            r = getattr(v, fn)(*args)
            out = info(r)
            if fn == 'GetPolyLinesAndCurves':
                out += ' first24=' + str([round(x, 3) for x in list(r)[:24]])
                # count type markers: occurrences where pattern [0,0,0,0,-1,1,-1,0] starts
                arr = list(r)
                cnt = 0
                for i in range(len(arr) - 7):
                    if arr[i] == 0 and arr[i+1] == 2.0 and arr[i+2] == 0 and arr[i+3] == 0:
                        cnt += 1
                out += ' markers0,2,0,0=%d' % cnt
            print(fn, out)
        except Exception as e:
            print(fn, 'ERR', str(e)[:120])
