# -*- coding: utf-8 -*-
"""干净会话：检查线型表/图层线型，并测试红色显式色是否渲染图框线。"""
import sys, time
sys.stdout.reconfigure(encoding="utf-8")
import pythoncom, win32com.client, win32gui, win32con, win32ui, win32api
from win32com.client import VARIANT, dynamic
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
        if win32gui.GetWindowText(h) == "Qoder CN" and win32gui.IsWindowVisible(h):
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
    dc = win32ui.CreateDCFromHandle(win32gui.GetDC(0))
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
print("doc", doc.Name, "ro", doc.ReadOnly, "ms", doc.ModelSpace.Count, flush=True)

# 线型表
lts = doc.Linetypes
print("Linetypes count", lts.Count, flush=True)
for i in range(lts.Count):
    try:
        lt = dynamic.Dispatch(lts.Item(i))
        print("LT", repr(lt.Name), repr(lt.Description)[:40], flush=True)
    except Exception as exc:
        print("LT", i, "ERR", exc, flush=True)

# 图层表
lys = doc.Layers
print("Layers count", lys.Count, flush=True)
for i in range(lys.Count):
    try:
        ly = dynamic.Dispatch(lys.Item(i))
        print("LY", repr(ly.Name), "color", ly.Color, "lw", ly.Lineweight, "lt", repr(ly.Linetype), "on", ly.LayerOn, "frozen", ly.Freeze, flush=True)
    except Exception as exc:
        print("LY", i, "ERR", exc, flush=True)

# 找 7E 并改红色 + lw
ss = doc.SelectionSets.Add("CHK_FRAME2")
ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "LINE")])
ss.Select(5, None, None, ft, fd)
for i in range(ss.Count):
    e = dynamic.Dispatch(ss.Item(i))
    try:
        if str(e.Handle) == "7E":
            print("7E before color", e.Color, "lw", e.Lineweight, "lt", repr(e.Linetype), flush=True)
            e.Color = 1
            e.Lineweight = 50
            e.Update()
            print("7E after color", e.Color, "lw", e.Lineweight, "lt", repr(e.Linetype), flush=True)
    except Exception as exc:
        print("7E err", exc, flush=True)
ss.Delete()

p1 = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [2400.0, -250.0, 0.0])
p2 = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [3600.0, 350.0, 0.0])
app.ZoomWindow(p1, p2)
try:
    app.Regen()
except Exception as exc:
    print("regen err", exc)
time.sleep(2.0)
grab("chk_bottom")
print("VIEWCTR", doc.GetVariable("VIEWCTR"), "VIEWSIZE", doc.GetVariable("VIEWSIZE"), flush=True)
print("DONE")
