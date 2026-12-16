import ctypes, ctypes.wintypes as wt
from PIL import Image

u = ctypes.windll.user32
g = ctypes.windll.gdi32

h = 0
EnumWindowsProc = ctypes.WINFUNCTYPE(ctypes.c_bool, wt.HWND, wt.LPARAM)


def cb(hw, l):
    global h
    if u.IsWindowVisible(hw):
        n = u.GetWindowTextLengthW(hw)
        t = ctypes.create_unicode_buffer(n + 1)
        u.GetWindowTextW(hw, t, n + 1)
        if t.value == "DWG 导出":
            h = hw
            return False
    return True


u.EnumWindows(EnumWindowsProc(cb), 0)
print("dialog hwnd", h)
r = wt.RECT()
u.GetWindowRect(h, ctypes.byref(r))
w, hh = r.right - r.left, r.bottom - r.top
print("rect", r.left, r.top, r.right, r.bottom, "size", w, hh)

ch = []


def ccb(hw, l):
    n = u.GetWindowTextLengthW(hw)
    t = ctypes.create_unicode_buffer(n + 1)
    u.GetWindowTextW(hw, t, n + 1)
    c = ctypes.create_unicode_buffer(256)
    u.GetClassNameW(hw, c, 256)
    ch.append((hw, c.value, t.value))
    return True


u.EnumChildWindows(h, EnumWindowsProc(ccb), 0)
for x in ch:
    print(" child", x)

hdc = u.GetWindowDC(h)
mdc = g.CreateCompatibleDC(hdc)
bmp = g.CreateCompatibleBitmap(hdc, w, hh)
g.SelectObject(mdc, bmp)
ok = u.PrintWindow(h, mdc, 2)
print("PrintWindow", ok)


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [
        ("biSize", wt.DWORD), ("biWidth", wt.LONG), ("biHeight", wt.LONG),
        ("biPlanes", wt.WORD), ("biBitCount", wt.WORD), ("biCompression", wt.DWORD),
        ("biSizeImage", wt.DWORD), ("biXPelsPerMeter", wt.LONG), ("biYPelsPerMeter", wt.LONG),
        ("biClrUsed", wt.DWORD), ("biClrImportant", wt.DWORD),
    ]


bi = BITMAPINFOHEADER()
bi.biSize = ctypes.sizeof(BITMAPINFOHEADER)
bi.biWidth = w
bi.biHeight = -hh
bi.biPlanes = 1
bi.biBitCount = 32
bi.biCompression = 0
buf = ctypes.create_string_buffer(w * hh * 4)
g.GetDIBits(mdc, bmp, 0, hh, buf, ctypes.byref(bi), 0)
im = Image.frombuffer("RGBA", (w, hh), buf, "raw", "BGRA", 0, 1).convert("RGB")
out = r"C:\Users\yujia\AppData\Local\Temp\tolwork\sw_err_dialog.png"
im.save(out)
print("saved", out)
