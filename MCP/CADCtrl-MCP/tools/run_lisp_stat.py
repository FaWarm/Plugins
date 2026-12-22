"""冷启动 CAD，打开 DWG，加载 dimstat.lsp 统计图层，截图。"""
import collections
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
STAT = os.path.join(OUT, "dim_stats.txt")
LSP = os.path.join(OUT, "dimstat.lsp").replace("\\", "/")
PNG = os.path.join(OUT, "inspect_lisp.png")
for p in (STAT,):
    if os.path.exists(p):
        os.remove(p)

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
    # 加载 LISP 文件（命令短，避免转义问题）
    try:
        doc.SendCommand('(load "' + LSP + '")\n')
    except Exception as exc:
        r["load_error"] = str(exc)
    for _ in range(40):
        if os.path.exists(STAT) and os.path.getsize(STAT) > 0:
            break
        time.sleep(0.5)
    if os.path.exists(STAT):
        lines = open(STAT, encoding="gbk", errors="replace").read().splitlines()
        cur = None
        stats = {}
        for ln in lines:
            s = ln.strip()
            if not s:
                continue
            if s.endswith("TOTAL") or " TOTAL " in s:
                cur = s.split()[0]
                stats[cur] = collections.Counter()
            elif cur and s:
                stats[cur][s] += 1
        r["stats"] = {k: v.most_common(12) for k, v in stats.items()}
        r["raw_lines"] = lines[:80]
    else:
        r["stats"] = "NO STAT FILE"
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


result = ex.submit(run)
print(json.dumps(result, ensure_ascii=False, indent=2, default=str))
with open(os.path.join(OUT, "run_lisp_stat.json"), "w", encoding="utf-8") as fh:
    json.dump(result, fh, ensure_ascii=False, indent=2, default=str)
