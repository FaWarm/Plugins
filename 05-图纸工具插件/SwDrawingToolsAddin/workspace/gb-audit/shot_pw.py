# -*- coding: utf-8 -*-
"""PrintWindow 方式截取 AutoCAD 主窗口整窗（含被遮挡区域），并缩略输出 PNG。"""
import ctypes, sys, time
from ctypes import wintypes
import win32gui, win32con, win32ui
from PIL import Image

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit"
name = sys.argv[1] if len(sys.argv) > 1 else "shot"
main = [0]
def cb(h, l):
    t = win32gui.GetWindowText(h)
    if t.startswith("Autodesk AutoCAD") and ".dwg" in t:
        main[0] = h
win32gui.EnumWindows(cb, None)
h = main[0]
l, t, r, b = win32gui.GetWindowRect(h)
w, hh = r - l, b - t
hdc = win32gui.GetWindowDC(h)
src = win32ui.CreateDCFromHandle(hdc)
mem = src.CreateCompatibleDC()
bmp = win32ui.CreateBitmap(); bmp.CreateCompatibleBitmap(src, w, hh); mem.SelectObject(bmp)
ok = ctypes.windll.user32.PrintWindow(h, mem.GetSafeHdc(), 2)
print("PrintWindow", ok, w, hh)
bmp.SaveBitmapFile(mem, OUT + "\\" + name + ".bmp")
im = Image.open(OUT + "\\" + name + ".bmp").convert("RGB")
im.save(OUT + "\\" + name + ".png")
im.resize((im.size[0] // 2, im.size[1] // 2), Image.LANCZOS).save(OUT + "\\" + name + "_half.png")
print("saved", name, im.size)
