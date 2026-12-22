"""冷启动 CAD，打开 DWG，用选择集取 DIMENSION，只读 Layer，截图。最少 COM 往返。"""
import collections
import json
import os
import sys

PROJECT_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)

from cadctrl.config import resolve_path
from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging

setup_logging()

DWG = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座_20261216-125231.dwg"
OUT = resolve_path("output")
os.makedirs(OUT, exist_ok=True)
PNG = os.path.join(OUT, "inspect_min.png")

controller = CADController()
ex = controller.executor


def run():
    r = {"ok": False}
    if not controller.start_cad():
        r["error"] = "CAD 启动失败: " + str(controller.last_connect_error)
        return r
    if not controller.open_drawing(DWG):
        r["error"] = "打开失败: " + str(controller.last_error)
        return r
    doc = controller.doc

    import pythoncom
    # 选择集：一次性拿到所有 DIMENSION
    try:
        ss = doc.SelectionSets.Add("DIMCHECK")
        ss.Select(5)  # acSelectionSetAll
        # 用 filter 类型
    except Exception:
        ss = None

    # 直接遍历模型空间只读 ObjectName + Layer（2 属性，非 get_drawing_info 全属性）
    counts = collections.Counter()
    dim_layers = collections.Counter()
    total = 0
    ms = doc.ModelSpace
    total = ms.Count
    for i in range(total):
        ent = ms.Item(i)
        on = str(ent.ObjectName)
        ly = str(ent.Layer)
        counts[on] += 1
        if on.startswith("AcDb") and ("Dimension" in on or on in ("AcDbFcf", "AcDbLeader")):
            dim_layers[ly] += 1
    r["total_entities"] = total
    r["object_names"] = counts.most_common(20)
    r["dimension_layers"] = dim_layers.most_common(10)

    try:
        controller.zoom_extents()
    except Exception:
        pass
    try:
        controller.doc.SendCommand("_.ZOOM _E\n")
    except Exception:
        pass
    try:
        r["png"] = controller.plot_png(PNG)
    except Exception as exc:
        r["png_error"] = str(exc)
    r["ok"] = True
    return r


result = ex.submit(run)
print(json.dumps(result, ensure_ascii=False, indent=2, default=str))
with open(os.path.join(OUT, "inspect_min.json"), "w", encoding="utf-8") as fh:
    json.dump(result, fh, ensure_ascii=False, indent=2, default=str)
