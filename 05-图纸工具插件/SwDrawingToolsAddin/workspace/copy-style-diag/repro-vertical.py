# -*- coding: utf-8 -*-
import io, time
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\repro-vertical.txt'
SRC = r'C:\Users\admin\Desktop\test\CJ03000218滑座.dwg'
TGT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\target-initialized-A2-1to5.dwg'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


def read_dims(doc):
    ms = doc.ModelSpace
    res = []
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
        if not ov or '×' not in ov and 'x' not in ov.lower():
            continue
        try:
            tp = e.TextPosition
        except Exception:
            tp = None
        res.append((round(float(tp[0]), 1), round(float(tp[1]), 1), ov))
    return sorted(res)


pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
acad.Visible = True
try:
    src = None
    for d in acad.Documents:
        try:
            if d.FullName.lower() == SRC.lower():
                src = d
                break
        except Exception:
            pass
    if src is None:
        src = acad.Documents.Open(SRC)
    src.Activate()
    time.sleep(0.5)
    before = read_dims(src)
    log('=== BEFORE (source) ===')
    for r in before:
        log('  ', r)

    src.SendCommand('_COPYBASE\n0,0\nALL\n\n\n')
    time.sleep(0.5)
    tgt = acad.Documents.Open(TGT)
    tgt.Activate()
    time.sleep(0.5)
    tgt.SendCommand('_PASTEORIG\n0,0\n')
    time.sleep(1)
    after = read_dims(tgt)
    log('=== AFTER (pasted) ===')
    for r in after:
        log('  ', r)
    log('=== DIFF ===')
    log('BEFORE_COUNT', len(before), 'AFTER_COUNT', len(after))
    # 按文字排序比较 override 集合
    bo = sorted(set(x[2] for x in before))
    ao = sorted(set(x[2] for x in after))
    log('BEFORE_OVERRIDES', bo)
    log('AFTER_OVERRIDES', ao)
    tgt.Close(False)
except Exception as ex:
    log('ERR', repr(ex))
print('DONE', OUT)
