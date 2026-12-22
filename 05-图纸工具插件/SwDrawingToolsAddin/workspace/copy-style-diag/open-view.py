# -*- coding: utf-8 -*-
import sys, time
import pythoncom
import win32com.client
import win32gui

DWG = sys.argv[1]
X1, Y1, X2, Y2 = 1900, 3700, 2900, 4050

pythoncom.CoInitialize()
acad = win32com.client.Dispatch('AutoCAD.Application')
acad.Visible = True
try:
    acad.WindowState = 3  # maximize
except Exception:
    pass
doc = acad.Documents.Open(DWG)
time.sleep(1)
# 命令行版本 ZOOM，避免对话框
cmd = '_.ZOOM\nW\n%d,%d\n%d,%d\n' % (X1, Y1, X2, Y2)
try:
    doc.SendCommand(cmd)
except Exception as ex:
    print('ZOOM_ERR', repr(ex))
time.sleep(1)
# 把 AutoCAD 主窗口置前
try:
    hwnd = acad.HWND
    win32gui.ShowWindow(hwnd, 3)
    win32gui.SetForegroundWindow(hwnd)
except Exception as ex:
    print('FG_ERR', repr(ex))
print('READY', DWG)
