# -*- coding: utf-8 -*-
import io, time, math
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\verify-copy-final.txt'
SRC = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\export-fixed-final\CJ03000218滑座-文字修复.dwg'
TGT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\target-initialized-A2-1to5.dwg'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


def note_texts(doc, cx=2400, cy=3850, r=700):
    ms = doc.ModelSpace
    res = []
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
        if not any(k in t for k in ('锥销', '配作', '13 -', '20-M8', '20 - M8', '8深')):
            continue
        try:
            p = e.InsertionPoint
        except Exception:
            p = (0, 0, 0)
        if math.hypot(p[0] - cx, p[1] - cy) > r:
            continue
        res.append((round(p[0], 2), round(p[1], 2), t))
    return sorted(res)


pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
acad.Visible = True
try:
    # 源图：记录说明文字
    src = acad.Documents.Open(SRC)
    time.sleep(0.5)
    before = note_texts(src)
    log('BEFORE_COUNT', len(before))
    for row in before:
        log('  BEFORE', row)
    # COPYBASE 0,0 ALL
    src.SendCommand('_COPYBASE\n0,0\nALL\n\n\n')
    time.sleep(0.5)
    # 打开目标图
    tgt = acad.Documents.Open(TGT)
    tgt.Activate()
    time.sleep(0.5)
    tgt.SendCommand('_PASTEORIG\n0,0\n')
    time.sleep(1)
    after = note_texts(tgt)
    log('AFTER_COUNT', len(after))
    for row in after:
        log('  AFTER', row)
    # 对比
    same = before == after
    log('TEXT_IDENTICAL', same)
    tgt.Close(False)
    src.Close(False)
except Exception as ex:
    log('ERR', repr(ex))
print('DONE', OUT)
