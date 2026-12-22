"""测试各种来源的 DWG 能否被 AutoCAD 打开。"""
import os, sys, subprocess, tempfile
PROJECT_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)
from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging
setup_logging()

t2 = r"C:/Users/yujia/AppData/Local/Temp/libredwg/dxf2dwg.exe"
W = r"D:/09-功能测试（临时文件）/SW插件研究/05-图纸工具插件/SwDrawingToolsAddin/workspace/verify-1252"

# 用 124413.dxf (AC1032, 已知 dxf2dwg 能转) 生成测试 DWG
src_dxf = r"D:/09-功能测试（临时文件）/SW插件研究/05-图纸工具插件/SwDrawingToolsAddin/workspace/verify-1245/124413.dxf"
test_dwg = os.path.join(W, "compat-124413.dwg")
if os.path.exists(test_dwg):
    os.remove(test_dwg)
r = subprocess.run([t2, "-o", test_dwg, src_dxf], capture_output=True)
print("dxf2dwg 124413:", r.returncode, os.path.exists(test_dwg))

c = CADController()
ex = c.executor

def run():
    if not c.start_cad():
        return "start fail"
    results = {}
    for label, path in [
        ("124413-dxf2dwg", test_dwg),
        ("125231-fixed-ac1015", r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座_20261216-125231.dwg"),
    ]:
        try:
            ok = c.open_drawing(path)
            results[label] = "OK" if ok else "FAIL:" + str(c.last_error)[:100]
        except Exception as exc:
            results[label] = "EXC:" + str(exc)[:100]
    return results

print(ex.submit(run))
