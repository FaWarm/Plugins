# -*- coding: utf-8 -*-
import io
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\diag-mtextstyle.txt'
FILES = [
    ('CURRENT', r'C:\Users\admin\Desktop\test\CJ03000218滑座.dwg'),
    ('NOFREEZE', r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\export-horizontal\CJ03000218滑座-水平文字.dwg'),
]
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
for tag, path in FILES:
    log('=====', tag)
    try:
        doc = acad.Documents.Open(path)
    except Exception as ex:
        log('OPEN_ERR', repr(ex))
        continue
    ms = doc.ModelSpace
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
        if '%%c' in t or '锥销' in t or '配作' in t or '8深' in t:
            try:
                st = e.StyleName
            except Exception:
                st = '?'
            try:
                ins = e.InsertionPoint
            except Exception:
                ins = '?'
            log('  TXT', i, 'style=' + str(st), 'ins=' + str(ins), 'txt=' + repr(t))
    doc.Close(False)
print('DONE', OUT)
