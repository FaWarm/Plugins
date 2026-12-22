"""冷启动 AutoCAD，打开导出的 DWG，查询标注实体图层并出图，验证 CAD 中真实效果。"""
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
PNG = os.path.join(OUT, "inspect_125231.png")

controller = CADController()
ex = controller.executor


def inspect():
    r = {"ok": False}
    if not controller.start_cad():
        r["error"] = "CAD 启动/连接失败: " + str(controller.last_connect_error)
        return r
    if not controller.open_drawing(DWG):
        r["error"] = "打开 DWG 失败: " + str(controller.last_error)
        return r
    r["doc"] = str(controller._safe_attr(controller.doc, "Name", ""))

    info = controller.get_drawing_info()
    r["info"] = info

    layers = controller.list_layers()
    r["layers"] = [
        {
            "name": l.get("name"),
            "color": l.get("color"),
            "linetype": l.get("linetype"),
            "lineweight": l.get("lineweight"),
            "frozen": l.get("frozen"),
            "visible": l.get("visible"),
        }
        for l in layers
    ]

    # 按类型统计实体图层：重点看 DIMENSION / TEXT / MTEXT / TOLERANCE / LEADER
    per_type = {}
    for t in ["dimension", "text", "mtext", "block_reference", "hatch", "line"]:
        try:
            d = controller.list_entities(entity_type=t, limit=1000)
            ents = d.get("entities", d if isinstance(d, list) else [])
            per_type[t] = {
                "count": d.get("count", len(ents)),
                "layers": collections.Counter(e.get("layer") for e in ents).most_common(10),
                "sample": ents[:3],
            }
        except Exception as exc:
            per_type[t] = {"error": str(exc)}
    r["per_type"] = per_type

    try:
        controller.zoom_extents()
    except Exception:
        pass
    try:
        r["png"] = controller.plot_png(PNG)
    except Exception as exc:
        r["png_error"] = str(exc)

    r["ok"] = True
    return r


result = ex.submit(inspect)
print(json.dumps(result, ensure_ascii=False, indent=2, default=str))
with open(os.path.join(OUT, "inspect_125231.json"), "w", encoding="utf-8") as fh:
    json.dump(result, fh, ensure_ascii=False, indent=2, default=str)
