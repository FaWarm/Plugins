# -*- coding: utf-8 -*-
import io, time
import pythoncom
import win32com.client

OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\repro-blocktext.txt'
SRC = r'C:\Users\admin\Desktop\test\CJ03000218滑座.dwg'
TGT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\target-initialized-A2-1to5.dwg'
out = io.open(OUT, 'w', encoding='utf-8')


def log(*a):
    out.write(' '.join(str(x) for x in a) + '\n')
    out.flush()


def block_texts(doc):
    """通过 SendCommand -LIST 无法直接取，改读 DIMENSION 的 XData/匿名块 via ExtensionDictionary 不可行；
       这里读取 ModelSpace 中每个 DIMENSION 对象的 TextOverride 及文字位置，并读取其 Block 名。"""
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
    # 源图：读 9×60 那条的尺寸样式名
    log('=== SOURCE dim styles for 9x60 ===')
    for i in range(src.ModelSpace.Count):
        e = src.ModelSpace.Item(i)
        try:
            if 'Dimension' not in e.EntityName:
                continue
            ov = e.TextOverride
        except Exception:
            continue
        if ov and '9×60' in ov:
            try:
                st = e.StyleName
            except Exception:
                st = '?'
            try:
                tp = e.TextPosition
            except Exception:
                tp = None
            log('  SRC', 'style=' + str(st), 'override=' + repr(ov),
                'textpos=' + str(tuple(round(float(x), 1) for x in tp)))

    src.SendCommand('_COPYBASE\n0,0\nALL\n\n\n')
    time.sleep(0.5)
    tgt = acad.Documents.Open(TGT)
    tgt.Activate()
    time.sleep(0.5)
    tgt.SendCommand('_PASTEORIG\n0,0\n')
    time.sleep(1)
    log('=== TARGET dim styles for 9x60 ===')
    for i in range(tgt.ModelSpace.Count):
        e = tgt.ModelSpace.Item(i)
        try:
            if 'Dimension' not in e.EntityName:
                continue
            ov = e.TextOverride
        except Exception:
            continue
        if ov and '9×60' in ov:
            try:
                st = e.StyleName
            except Exception:
                st = '?'
            try:
                tp = e.TextPosition
            except Exception:
                tp = None
            log('  TGT', 'style=' + str(st), 'override=' + repr(ov),
                'textpos=' + str(tuple(round(float(x), 1) for x in tp)))
    # 目标图 DimStyle 关键变量
    log('=== TARGET DIMSTYLE 线性标注 vars ===')
    for var in ['DIMPOST', 'DIMAPOST', 'DIMTOL', 'DIMLIM', 'DIMTOLJ', 'DIMDEC', 'DIMTDDEC', 'DIMTXSTY']:
        try:
            log('  ', var, '=', tgt.GetVariable(var))
        except Exception as ex:
            log('  ', var, 'ERR')
    tgt.Close(False)
except Exception as ex:
    log('ERR', repr(ex))
print('DONE', OUT)
