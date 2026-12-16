# -*- coding: utf-8 -*-
"""用 AutoCAD COM 打开 DWG，缩放并截图指定区域。"""
import sys, os, time
import pythoncom
import win32com.client as win32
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
        doc = app.Documents.Open(dwg)
        time.sleep(2)
        msp = doc.ModelSpace
        # ZoomWindow 到目标区域
        p1 = win32.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [cx-half, cy-half, 0])
        p2 = win32.VARIANT(pythoncom.VT_ARRAY | pythoncom.VT_R8, [cx+half, cy+half, 0])
        doc.Application.ZoomWindow(p1, p2)
        time.sleep(1.5)
        # 截图全屏
        img = ImageGrab.grab()
        img.save(out)
        print("saved", out, img.size)
    except Exception as e:
        print("ERROR", repr(e))
    finally:
        if doc is not None:
            try: doc.Close(False)
            except Exception: pass

if __name__ == "__main__":
    main()
