# -*- coding: utf-8 -*-
import sys, time
import pythoncom
import win32com.client
import win32gui

SRC = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\export-fixed-final\CJ03000218滑座-文字修复.dwg'
TGT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\target-initialized-A2-1to5.dwg'
OUT = r'D:\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\copy-style-diag\test-target-fixed-final.dwg'

pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
acad.Visible = True
try:
    acad.WindowState = 3
except Exception:
    pass

src = acad.Documents.Open(SRC)
time.sleep(0.5)
src.SendCommand('_COPYBASE\n0,0\nALL\n\n\n')
time.sleep(0.5)

tgt = acad.Documents.Open(TGT)
tgt.Activate()
time.sleep(0.5)
tgt.SendCommand('_PASTEORIG\n0,0\n')
time.sleep(1)
# 保存副本供留证（不覆盖原 target）
try:
    tgt.SaveAs(OUT)
    print('SAVED', OUT)
except Exception as ex:
    print('SAVE_ERR', repr(ex))
# 视图
try:
    tgt.SendCommand('_.ZOOM\nW\n1900,3700\n2900,4050\n')
except Exception as ex:
    print('ZOOM_ERR', repr(ex))
time.sleep(1)
try:
    win32gui.SetForegroundWindow(acad.HWND)
except Exception:
    pass
print('READY')
