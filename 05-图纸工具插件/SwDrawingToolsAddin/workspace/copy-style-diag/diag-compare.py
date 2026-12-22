# -*- coding: utf-8 -*-
import io, math
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\diag-compare.txt'
DWGS = [
    ('NO_PROCESS_BAK', r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\bak-noprocess.dwg'),
    ('HORIZONTAL_NOFREEZE', r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\export-horizontal\CJ03000218滑座-水平文字.dwg'),
    ('CURRENT_FREEZE', r'C:\Users\admin\Desktop\test\CJ03000218滑座.dwg'),
]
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
try:
    acad.Visible = True
except Exception:
    pass

KEYS = ['锥销', '配作', '13 - M6', '20-M8', '8深 16', '%%c', '13-M6', '20 - M8']
for tag, path in DWGS:
    log('=====', tag)
    try:
        doc = acad.Documents.Open(path)
    except Exception as ex:
        log('OPEN_ERR', repr(ex))
        continue
    ms = doc.ModelSpace
    # 文字：找说明类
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
        if not any(k.replace(' ', '') in t.replace(' ', '') for k in KEYS):
            continue
        try:
            p = vec(e.InsertionPoint)
        except Exception:
            p = (0, 0, 0)
        # 只看中间区域
        if not (2000 < p[0] < 2700 and 3700 < p[1] < 4000):
            continue
        log('  TXT', i, 'ins=' + str(tuple(round(x, 1) for x in p)), 'txt=' + repr(t), 'layer=' + str(getattr(e, 'Layer', '?')))
    # 尺寸实体：带说明文字的
    for i in range(ms.Count):
        e = ms.Item(i)
        try:
            en = e.EntityName
        except Exception:
            continue
        if 'Dimension' not in en and en != 'AcDbLeader':
            continue
        try:
            ov = e.TextOverride
        except Exception:
            ov = ''
        if not ov or not any(k.replace(' ', '') in ov.replace(' ', '') for k in KEYS):
            continue
        try:
            p = vec(e.InsertionPoint)
        except Exception:
            p = (0, 0, 0)
        log('  DIM', i, en, 'ins=' + str(tuple(round(x, 1) for x in p)), 'override=' + repr(ov), 'layer=' + str(getattr(e, 'Layer', '?')))
    doc.Close(False)
print('DONE', OUT)
