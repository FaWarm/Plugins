import ezdxf, subprocess, os
PROJECT_DIR = r"D:\AI\MCP\CADCtrl-MCP"
import sys
sys.path.insert(0, PROJECT_DIR)
from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging
setup_logging()

p = r"D:/09-功能测试（临时文件）/SW插件研究/05-图纸工具插件/SwDrawingToolsAddin/workspace/verify-1252/current.dxf"
t = r"C:/Users/yujia/AppData/Local/Temp/libredwg/dxf2dwg.exe"
W = r"D:/09-功能测试（临时文件）/SW插件研究/05-图纸工具插件/SwDrawingToolsAddin/workspace/verify-1252"

# 生成 AC1018 DWG
d = ezdxf.readfile(p)
d.dxfversion = "AC1018"
dxf = os.path.join(W, "ac1018.dxf")
d.saveas(dxf)
dwg = os.path.join(W, "ac1018-test.dwg")
if os.path.exists(dwg):
    os.remove(dwg)
r = subprocess.run([t, "-o", dwg, dxf], capture_output=True, timeout=120)
print("AC1018 dxf2dwg:", r.returncode, os.path.getsize(dwg) if os.path.exists(dwg) else 0)

c = CADController()
ex = c.executor
def run():
    if not c.start_cad():
        return "start fail"
    try:
        ok = c.open_drawing(dwg)
        return "AC1018 AutoCAD open: " + ("OK" if ok else "FAIL " + str(c.last_error)[:120])
    except Exception as exc:
        return "AC1018 EXC: " + str(exc)[:120]
print(ex.submit(run))
