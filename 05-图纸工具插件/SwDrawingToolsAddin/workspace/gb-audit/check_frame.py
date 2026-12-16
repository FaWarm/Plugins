# -*- coding: utf-8 -*-
"""在干净 AutoCAD 会话中验证图框 BYLAYER 线不显示的成因：改显式属性后桌面截图。"""
import ctypes, sys, time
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

# 1) 打印实时图层属性
for n in doc.Layers:
    d = dynamic.Dispatch(n)
    nm = str(d.Name)
    if 'ͼ' in nm or 'Defpoints' in nm or nm == '0':
        try:
            print("LAYER", repr(nm), "color", d.Color, "lw", d.Lineweight, "lt", repr(d.Linetype), "on", d.LayerOn, "frozen", d.Freeze, "locked", d.Lock, "plot", d.Plot, flush=True)
        except Exception as exc:
            print("LAYER", repr(nm), "ERR", exc, flush=True)

# 2) 找图框层上的 LINE
ss = doc.SelectionSets.Add("CHK_FRAME")
ft = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_I2, [0])
fd = VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_VARIANT, [VARIANT(pythoncom.VT_BSTR, "LINE")])
ss.Select(5, None, None, ft, fd)
print("LINE total", ss.Count, flush=True)
targets = {}
for i in range(ss.Count):
    e = dynamic.Dispatch(ss.Item(i))
    try:
        s, t = e.StartPoint, e.EndPoint
        if abs(s[1]) < 1 and abs(t[1]) < 1 and abs(s[0]) < 1:
            targets[str(e.Handle)] = e
            print("FOUND 7E-like", e.Handle, e.Layer, e.StartPoint, e.EndPoint, "color", e.Color, "lw", e.Lineweight, "lt", e.Linetype, "vis", e.Visible, flush=True)
    except Exception:
        pass
ss.Delete()

# 3) 改 7E 为显式红色 + Continuous + lw50（仅内存）
for hd, e in targets.items():
    e.Color = 1
    e.Linetype = "Continuous"
    e.Lineweight = 50
    e.Update()
    print("MODIFIED", hd, "color", e.Color, "lt", e.Linetype, "lw", e.Lineweight, flush=True)

# 4) 缩放到图框底边中段并截图（应看到红色 y=0 线；y=50 内框线为 BYLAYER）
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
