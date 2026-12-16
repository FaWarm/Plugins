# -*- coding: utf-8 -*-
"""桌面 DC 截图（真实屏幕内容），配合 COM ZoomWindow 抓取关键区域。"""
import ctypes, sys, time
sys.stdout.reconfigure(encoding="utf-8")
import pythoncom, win32com.client, win32gui, win32con, win32ui, win32api
from win32com.client import VARIANT
from PIL import Image

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit"


def find_hwnd():
    main = [0]
    def cb(h, l):
        t = win32gui.GetWindowText(h)
        if t.startswith("Autodesk AutoCAD") and ".dwg" in t:
            main[0] = h
    win32gui.EnumWindows(cb, None)
    return main[0]


def find_qoder():
    found = []
    def cb(h, l):
        t = win32gui.GetWindowText(h)
        if t == "Qoder CN" and win32gui.IsWindowVisible(h):
            found.append(h)
    win32gui.EnumWindows(cb, None)
    return found[0] if found else 0


def grab(name):
    h = find_hwnd()
    qw = find_qoder()
    if qw:
        win32gui.ShowWindow(qw, win32con.SW_MINIMIZE)
    win32gui.ShowWindow(h, win32con.SW_MAXIMIZE)
    try:
        win32gui.SetForegroundWindow(h)
    except Exception:
        pass
    time.sleep(0.8)
    sw, sh = win32api.GetSystemMetrics(0), win32api.GetSystemMetrics(1)
    hdc_screen = win32gui.GetDC(0)
    dc = win32ui.CreateDCFromHandle(hdc_screen)
    mem = dc.CreateCompatibleDC()
    bmp = win32ui.CreateBitmap()
    bmp.CreateCompatibleBitmap(dc, sw, sh)
    mem.SelectObject(bmp)
    mem.BitBlt((0, 0), (sw, sh), dc, (0, 0), win32con.SRCCOPY)
    bmp.SaveBitmapFile(mem, OUT + "\\" + name + ".bmp")
    mem.DeleteDC(); dc.DeleteDC()
    im = Image.open(OUT + "\\" + name + ".bmp").convert("RGB")
    im.save(OUT + "\\" + name + ".png")
    im.resize((sw // 2, sh // 2), Image.LANCZOS).save(OUT + "\\" + name + "_half.png")
    if qw:
        win32gui.ShowWindow(qw, win32con.SW_RESTORE)
    print("SHOT", name, im.size, flush=True)


pythoncom.CoInitialize()
app = win32com.client.GetActiveObject("AutoCAD.Application.24")
doc = app.ActiveDocument
print("doc", doc.Name, flush=True)

JOBS = [
    ("scr_title", (4950, 20, 5960, 330)),
    ("scr_dim", (2100, 2700, 3300, 3600)),
    ("scr_border_br", (5400, 0, 6100, 500)),
]
for name, win in JOBS:
    p1 = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [float(win[0]), float(win[1]), 0.0])
    p2 = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [float(win[2]), float(win[3]), 0.0])
    app.ZoomWindow(p1, p2)
    time.sleep(1.8)
    grab(name)

# 全图
app.ZoomExtents()
time.sleep(2.0)
grab("scr_full")
print("DONE")
