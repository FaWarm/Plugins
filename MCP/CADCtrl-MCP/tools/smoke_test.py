"""真实 AutoCAD 冒烟测试：绘图 → 查询 → 保存/导出 → 清理。

安全策略：如果 CAD 已在运行且打开了用户图纸，直接跳过，不做任何修改。
仅当 CAD 未运行时冷启动，测试后关闭自己创建的文档并退出 CAD。
"""

import json
import os
import sys
import traceback

PROJECT_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)

from cadctrl.config import resolve_path
from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging

setup_logging()
OUT_DIR = resolve_path("output")
os.makedirs(OUT_DIR, exist_ok=True)


def probe():
    try:
        import win32com.client

        app = win32com.client.GetActiveObject("AutoCAD.Application")
        try:
            docs = int(app.Documents.Count)
        except Exception:
            docs = -1
        return {"running": True, "docs": docs}
    except Exception:
        return {"running": False, "docs": 0}


controller = CADController()
executor = controller.executor

state = executor.submit(probe)
print("probe:", state)
if state["running"] and state["docs"] != 0:
    print("SKIP: AutoCAD 已在运行且有打开的图纸，跳过真实冒烟测试（不修改用户文档）")
    sys.exit(0)

cold_started = not state["running"]


def run_live():
    result = {"cold_started": cold_started}
    if not controller.start_cad():
        raise RuntimeError(f"启动/连接失败: {controller.last_connect_error}")
    result["doc"] = controller._safe_attr(controller.doc, "Name")

    dwg = os.path.join(OUT_DIR, "smoke_test.dwg")
    png = os.path.join(OUT_DIR, "smoke_test.png")
    js = os.path.join(OUT_DIR, "smoke_test.json")

    line = controller.draw_line([0, 0, 0], [100, 0, 0], layer="SMOKE")
    circle = controller.draw_circle([50, 25, 0], 10, layer="SMOKE")
    text = controller.draw_text([10, 45, 0], "CADCtrl 冒烟测试", 5, layer="SMOKE")
    dim = controller.add_dimension("aligned", [0, 0, 0], [100, 0, 0])
    result["drew"] = all(x is not None for x in (line, circle, text, dim))
    if not result["drew"]:
        raise RuntimeError(f"绘图失败: {controller.last_error}")

    handle = controller._safe_attr(line, "Handle")
    bbox = controller.get_entity_bbox(str(handle))
    result["line_bbox"] = bbox

    info = controller.get_drawing_info()
    result["entity_count"] = info.get("entity_count")
    result["type_counts"] = info.get("type_counts")

    plot = controller.plot_png(png)
    result["plot"] = {"path": plot["path"], "size": plot["size"], "method": plot.get("method")}

    save = controller.save_drawing(dwg, "dwg2018")
    result["save"] = {"path": save["path"], "size": save["size"]}

    export = controller.export_entities_json(js, include_bbox=True, limit=0)
    result["export"] = {"path": export["path"], "count": export["count"], "total": export["total"]}

    shot = controller.screenshot()
    result["screenshot_bytes"] = len(shot)

    controller.close_drawing(save=False)
    result["closed_doc"] = True
    if cold_started:
        try:
            controller.app.Quit()
            result["quit_app"] = True
        except Exception as exc:
            result["quit_app"] = f"失败: {exc}"
    return result


try:
    outcome = executor.submit(run_live)
    print("RESULT:", json.dumps(outcome, ensure_ascii=False, indent=2, default=str))
except Exception:
    traceback.print_exc()
    print("SMOKE FAILED")
    sys.exit(1)
finally:
    controller.close()
