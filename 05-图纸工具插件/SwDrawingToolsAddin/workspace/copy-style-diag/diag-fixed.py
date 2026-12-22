# -*- coding: utf-8 -*-
import io
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\diag-fixed.txt'
DWG = r'C:\Users\admin\AppData\Local\Temp\acadsharp-smoke-bb034d2fc6604323bf5ca2b63a43f808.dwg'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
try:
    acad.Visible = True
except Exception:
    pass
doc = acad.Documents.Open(DWG)
ms = doc.ModelSpace
log('TOTAL', ms.Count)
for i in range(ms.Count):
    e = ms.Item(i)
    try:
        en = e.EntityName
    except Exception:
        continue
    if en not in ('AcDbMText', 'AcDbText'):
        continue
    try:
        t = e.TextString
    except Exception:
        t = ''
    if any(k in t for k in ('锥销', '配作', '8深', '%%c', '13 -', '20-M8', '20 - M8')):
        try:
            ins = e.InsertionPoint
        except Exception:
            ins = '?'
        try:
            st = e.StyleName
        except Exception:
            st = '?'
        log('TXT', i, 'ins=' + str(ins), 'style=' + str(st), 'txt=' + repr(t))
doc.Close(False)
print('DONE', OUT)
