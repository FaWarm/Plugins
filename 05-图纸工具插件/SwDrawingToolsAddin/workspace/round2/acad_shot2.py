# -*- coding: utf-8 -*-
"""AutoCAD COM 打开 DWG、ZoomWindow 到区域、激活窗口后截图。"""
import sys, time
import pythoncom
import win32com.client as win32
import win32gui, win32con
from PIL import ImageGrab

def main():
    dwg = sys.argv[1]
    cx, cy, half = float(sys.argv[2]), float(sys.argv[3]), float(sys.argv[4])
    out = sys.argv[5]
    pythoncom.CoInitialize()
    app = win32.GetActiveObject("AutoCAD.Application")
    app.Visible = True
    doc = None
    try:
        # 若已打开同名文档先关闭
        for i in range(app.Documents.Count):
            try:
                if app.Documents.Item(i).Name.lower() == dwg.split("\\")[-1].lower():
                    app.Documents.Item(i).Close(False); break
            except Exception: pass
        doc = app.Documents.Open(dwg)
        time.sleep(2.5)
        hwnd = int(app.HWND)
        win32gui.ShowWindow(hwnd, win32con.SW_MAXIMIZE)
        win32gui.SetForegroundWindow(hwnd)
        time.sleep(1)
        p1 = win32.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [cx-half, cy-half, 0])
        p2 = win32.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [cx+half, cy+half, 0])
        app.ZoomWindow(p1, p2)
        time.sleep(1.5)
        img = ImageGrab.grab()
        img.save(out)
        print("saved", out, img.size, "hwnd", hwnd)
    except Exception as e:
        print("ERROR", repr(e))
    finally:
        if doc is not None:
            try: doc.Close(False)
            except Exception: pass

if __name__ == "__main__":
    main()
