# -*- coding: utf-8 -*-
"""纯 GDI 截图：最大化 AutoCAD 主窗口并保存 BMP/PNG。"""
import sys, time
import win32gui, win32con, win32ui, win32api

sys.stdout.reconfigure(encoding="utf-8")
OUTNAME = sys.argv[1] if len(sys.argv) > 1 else "shot.png"
OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit" + "\\" + OUTNAME

main = [0]
def cb(h, l):
    t = win32gui.GetWindowText(h)
    if t.startswith("Autodesk AutoCAD") and ".dwg" in t:
        main[0] = h
win32gui.EnumWindows(cb, None)
if not main[0]:
    print("NO WINDOW"); sys.exit(1)
h = main[0]
print("HWND", h, win32gui.GetWindowText(h))
win32gui.ShowWindow(h, win32con.SW_MAXIMIZE)
try:
    win32gui.SetForegroundWindow(h)
except Exception as e:
    print("fg err", e)
time.sleep(2)
l, t, r, b = win32gui.GetWindowRect(h)
w, hh = r - l, b - t
print("rect", l, t, r, b, w, hh)
hdc = win32gui.GetWindowDC(h)
dc = win32ui.CreateDCFromHandle(hdc)
mem = dc.CreateCompatibleDC()
bmp = win32ui.CreateBitmap(); bmp.CreateCompatibleBitmap(dc, w, hh); mem.SelectObject(bmp)
mem.BitBlt((0, 0), (w, hh), dc, (0, 0), win32con.SRCCOPY)
bmp.SaveBitmapFile(mem, OUT)
print("SHOT", OUT)
