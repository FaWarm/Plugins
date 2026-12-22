# -*- coding: utf-8 -*-
import io, math
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\diag-vertical-dims.txt'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


def vec(p):
    try:
        return (float(p[0]), float(p[1]), float(p[2]))
    except Exception:
        return (0.0, 0.0, 0.0)


pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
doc = acad.ActiveDocument
log('DOC', doc.FullName)
ms = doc.ModelSpace
# 找出所有带文字替代的尺寸，尤其含 = / 540 / 600 / 670 / 9 x 60 / 12 x 50
keys = ['540', '600', '670', '9 x 60', '9×60', '12 x 50', '12×50', '=', '%%c']
for i in range(ms.Count):
    e = ms.Item(i)
    try:
        en = e.EntityName
    except Exception:
        continue
    if 'Dimension' not in en:
        continue
    try:
        ov = e.TextOverride
    except Exception:
        ov = ''
    try:
        meas = e.Measurement
    except Exception:
        meas = -1
    if not ov and not any(str(int(meas)) in k or k in str(meas) for k in ['540', '600', '670']):
        continue
    try:
        p = vec(e.InsertionPoint)
    except Exception:
        p = (0, 0, 0)
    try:
        tp = vec(e.TextPosition)
    except Exception:
        tp = None
    try:
        rt = e.TextRotation
    except Exception:
        rt = -1
    log('DIM', i, en, 'meas=' + str(round(meas, 2)), 'override=' + repr(ov),
        'ins=' + str(tuple(round(x, 1) for x in p)), 'textpos=' + str(tp), 'rot=' + str(rt),
        'layer=' + str(getattr(e, 'Layer', '?')))
print('DONE', OUT)
