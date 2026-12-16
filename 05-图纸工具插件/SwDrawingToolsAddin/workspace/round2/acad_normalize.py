# -*- coding: utf-8 -*-
"""用 AutoCAD COM 打开 DWG，另存规范化，并导出 DXF 供 ezdxf 读取。"""
import sys, os
import pythoncom
import win32com.client as win32

def main():
    src = sys.argv[1]
    out_dwg = sys.argv[2]
    out_dxf = sys.argv[3]
    pythoncom.CoInitialize()
    app = win32.GetActiveObject("AutoCAD.Application")
    app.Visible = False
    doc = None
    try:
        doc = app.Documents.Open(src)
        print("opened", doc.Name)
        # 复制另存规范化
        if os.path.exists(out_dwg):
            os.remove(out_dwg)
        doc.SaveAs(out_dwg)
        print("saved dwg", os.path.exists(out_dwg))
        # 导出 DXF（AC1027）
        if os.path.exists(out_dxf):
            os.remove(out_dxf)
        # SaveAs 支持 .dxf
        doc.SaveAs(out_dxf)
        print("saved dxf", os.path.exists(out_dxf))
    except Exception as e:
        print("ERROR", repr(e))
    finally:
        if doc is not None:
            try: doc.Close(False)
            except Exception: pass

if __name__ == "__main__":
    main()
