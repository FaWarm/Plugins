# -*- coding: utf-8 -*-
"""P0 实图验收：用本机 AutoCAD 打开导出的 DWG、重生成并回读关键统计。"""
import json
import os
import sys
import time

sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
from cadctrl.controller import CADController

DWG = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\p0-verify-1325\out2\Verify-Slide.dwg"
OUT = os.path.splitext(DWG)[0] + "-cad-check.json"

controller = CADController()
if not controller.start_cad():
    print("CAD_START_FAILED", controller.last_connect_error)
    sys.exit(1)
if not controller.open_drawing(DWG, read_only=True):
    print("CAD_OPEN_FAILED")
    sys.exit(1)
doc = controller.doc


def safe(label, fn, attempts=8):
    last = None
    for i in range(attempts):
        try:
            return fn()
        except Exception as exc:
            last = exc
            time.sleep(2)
    print("CAD_READ_RETRY_FAILED", label, last)
    return None


try:
    doc.Regen(1)
    regen = "ok"
except Exception as exc:
    regen = "failed: " + str(exc)
time.sleep(3)
report = {
    "dwg": DWG,
    "name": safe("Name", lambda: str(doc.Name)),
    "regen": regen,
    "layers": safe("Layers", lambda: doc.Layers.Count),
    "dimstyles": safe("DimStyles", lambda: doc.DimStyles.Count),
    "textstyles": safe("TextStyles", lambda: doc.TextStyles.Count),
    "modelspace_entities": safe("ModelSpace", lambda: doc.ModelSpace.Count),
    "dimscale": safe("DIMSCALE", lambda: doc.GetVariable("DIMSCALE")),
}
with open(OUT, "w", encoding="utf-8") as handle:
    json.dump(report, handle, ensure_ascii=False, indent=2)
print("CAD_CHECK_OK", json.dumps(report, ensure_ascii=False))
