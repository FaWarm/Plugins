# -*- coding: utf-8 -*-
"""AutoCAD COM 缩放视图 + PrintWindow 截图（不触发 SendCommand）。"""
import ctypes, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
import pythoncom, win32com.client
from win32com.client import VARIANT
from PIL import Image

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit"

VIEWS = [
    ("v_full", None),
    ("v_titleblock", (4950, 20, 5960, 330)),
    ("v_notes", (4100, 100, 5350, 520)),
    ("v_toltable", (0, 2950, 520, 4180)),
    ("v_overflow", (5880, 2800, 8450, 3950)),
]
if len(sys.argv) > 1:
    # 额外自定义窗口: name=x1,y1,x2,y2
    for arg in sys.argv[1:]:
        nm, rng = arg.split("=")
        x1, y1, x2, y2 = [float(v) for v in rng.split(",")]
        VIEWS.append((nm, (x1, y1, x2, y2)))


def find_hwnd():
    import win32gui
    main = [0]
    def cb(h, l):
        t = win32gui.GetWindowText(h)
        if t.startswith("Autodesk AutoCAD") and ".dwg" in t:
            main[0] = h
    win32gui.EnumWindows(cb, None)
    return main[0]


def grab(name):
    import win32gui, win32ui
    h = find_hwnd()
    l, t, r, b = win32gui.GetWindowRect(h)
    w, hh = r - l, b - t
    hdc = win32gui.GetWindowDC(h)
    src = win32ui.CreateDCFromHandle(hdc)
    mem = src.CreateCompatibleDC()
    bmp = win32ui.CreateBitmap(); bmp.CreateCompatibleBitmap(src, w, hh); mem.SelectObject(bmp)
    ctypes.windll.user32.PrintWindow(h, mem.GetSafeHdc(), 2)
    bmp.SaveBitmapFile(mem, OUT + "\\" + name + ".bmp")
    im = Image.open(OUT + "\\" + name + ".bmp").convert("RGB")
    im.save(OUT + "\\" + name + ".png")
    im.resize((im.size[0] // 2, im.size[1] // 2), Image.LANCZOS).save(OUT + "\\" + name + "_half.png")
    print("SHOT", name, im.size, flush=True)


pythoncom.CoInitialize()
app = win32com.client.GetActiveObject("AutoCAD.Application.24")
doc = app.ActiveDocument
print("doc", doc.Name, "ro", doc.ReadOnly, flush=True)

for name, win in VIEWS:
    try:
        if win is None:
            app.ZoomExtents()
        else:
            p1 = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [float(win[0]), float(win[1]), 0.0])
            p2 = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [float(win[2]), float(win[3]), 0.0])
            app.ZoomWindow(p1, p2)
        time.sleep(1.5)
        grab(name)
    except Exception as exc:
        print("ERR", name, repr(exc), flush=True)
print("DONE")
