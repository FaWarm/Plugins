"""冷启动 CAD 打开修复后的 DWG，GDI 截图（不走 COM 查询，避免卡死）。"""
import os
import sys
import time
import win32gui, win32con, win32ui

PROJECT_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)
from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging
setup_logging()

DWG = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座_20261216-125231.dwg"
PNG = r"D:\AI\MCP\CADCtrl-MCP\output\fixed_view.png"

c = CADController()
ex = c.executor


def run():
    if not c.start_cad():
        return "start failed: " + str(c.last_connect_error)
    if not c.open_drawing(DWG):
        return "open failed: " + str(c.last_error)
    try:
        c.zoom_extents()
    except Exception:
        pass
    return "opened:" + str(c._safe_attr(c.doc, "Name", ""))


print(ex.submit(run))
time.sleep(3)

# GDI 截图
main = [0]
def cb(h, l):
    t = win32gui.GetWindowText(h)
    if t.startswith("Autodesk AutoCAD") and "CJ03000218" in t:
        main[0] = h
win32gui.EnumWindows(cb, None)
if main[0]:
    h = main[0]
    win32gui.ShowWindow(h, win32con.SW_MAXIMIZE)
    try:
        win32gui.SetForegroundWindow(h)
    except Exception:
        pass
    time.sleep(1.5)
    l, t, r, b = win32gui.GetWindowRect(h)
    w, hh = r - l, b - t
    hdc = win32gui.GetWindowDC(h)
    dc = win32ui.CreateDCFromHandle(hdc)
    mem = dc.CreateCompatibleDC()
    bmp = win32ui.CreateBitmap(); bmp.CreateCompatibleBitmap(dc, w, hh); mem.SelectObject(bmp)
    mem.BitBlt((0, 0), (w, hh), dc, (0, 0), win32con.SRCCOPY)
    bmp.SaveBitmapFile(mem, PNG)
    print("SHOT", PNG, w, hh)
else:
    print("NO WINDOW")
