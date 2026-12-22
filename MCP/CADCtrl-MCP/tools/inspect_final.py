"""冷启动 CAD，打开 DWG，用 LISP(ssget) 统计实体图层 + 截图。"""
import json
import os
import sys
import time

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
LISP_OUT = os.path.join(OUT, "dim_layer_stats.txt").replace("\\", "/")
PNG = os.path.join(OUT, "inspect_125231.png")
if os.path.exists(LISP_OUT):
    os.remove(LISP_OUT)

controller = CADController()
ex = controller.executor


def run():
    r = {"ok": False, "steps": []}
    if not controller.start_cad():
        r["error"] = "CAD 启动失败: " + str(controller.last_connect_error)
        return r
    r["steps"].append("cad_started")
    if not controller.open_drawing(DWG):
        r["error"] = "打开失败: " + str(controller.last_error)
        return r
    r["steps"].append("opened")
    r["doc"] = str(controller._safe_attr(controller.doc, "Name", ""))

    # 用 SendCommand 执行 LISP：ssget 过滤统计，写文件。FILEDIA/CMDDIA 已在冷启动设 0。
    lisp = (
        '(setq f (open "' + LISP_OUT + '" "w")) '
        '(foreach typ \'("DIMENSION" "TEXT" "MTEXT" "TOLERANCE" "LEADER" "INSERT" "LINE") '
        '(setq ss (ssget "_X" (list (cons 0 typ)))) '
        '(setq n (if ss (sslength ss) 0)) '
        '(write-line (strcat typ " TOTAL " (itoa n)) f) '
        '(if (> n 0) (progn (setq i 0) (setq seen "") '
        '(while (< i n) (setq ly (cdr (assoc 8 (entget (ssname ss i))))) '
        '(if (not (vl-string-search (strcat "|" ly "|") (strcat "|" seen "|"))) '
        '(setq seen (strcat seen ly " "))) '
        '(setq i (1+ i))) '
        '(write-line (strcat "  LAYERS: " seen) f))) '
        '(close f) (princ "\\nDONE")'
    )
    try:
        controller.doc.SendCommand(lisp + "\n")
        r["steps"].append("lisp_sent")
    except Exception as exc:
        r["lisp_error"] = str(exc)

    for _ in range(40):
        if os.path.exists(LISP_OUT) and os.path.getsize(LISP_OUT) > 0:
            break
        time.sleep(0.5)
    r["stats"] = (
        open(LISP_OUT, encoding="gbk", errors="replace").read()
        if os.path.exists(LISP_OUT) else "NO STATS FILE"
    )
    r["steps"].append("stats_read")

    try:
        controller.zoom_extents()
        r["steps"].append("zoom")
    except Exception as exc:
        r["zoom_error"] = str(exc)
    try:
        r["png"] = controller.plot_png(PNG)
        r["steps"].append("png")
    except Exception as exc:
        r["png_error"] = str(exc)

    r["ok"] = True
    return r


result = ex.submit(run)
print(json.dumps(result, ensure_ascii=False, indent=2, default=str))
with open(os.path.join(OUT, "inspect_final.json"), "w", encoding="utf-8") as fh:
    json.dump(result, fh, ensure_ascii=False, indent=2, default=str)
