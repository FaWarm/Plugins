"""连接已运行的 CAD，用 LISP 一次统计实体图层，再截图。避免逐实体 COM 往返。"""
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

OUT = resolve_path("output")
os.makedirs(OUT, exist_ok=True)
LISP_OUT = os.path.join(OUT, "dim_layer_stats.txt").replace("\\", "/")
PNG = os.path.join(OUT, "inspect_125231.png")

controller = CADController()
ex = controller.executor


def run():
    r = {"ok": False}
    if not controller.start_cad():
        r["error"] = "连接失败: " + str(controller.last_connect_error)
        return r
    doc = controller._safe_attr(controller.app, "ActiveDocument")
    r["doc"] = str(controller._safe_attr(doc, "Name", ""))

    # LISP: 逐个实体类型用 ssget 过滤，统计各图层数量，写入文件
    lisp = f'''(progn
  (setvar "FILEDIA" 0)
  (setq f (open "{LISP_OUT}" "w"))
  (foreach typ '("DIMENSION" "TEXT" "MTEXT" "TOLERANCE" "LEADER" "INSERT" "LINE" "HATCH")
    (setq ss (ssget "_X" (list (cons 0 typ))))
    (setq cnt (if ss (sslength ss) 0))
    (write-line (strcat typ " TOTAL " (itoa cnt)) f)
    (if (> cnt 0)
      (progn
        (setq layers '())
        (setq i 0)
        (while (< i cnt)
          (setq e (ssname ss i))
          (setq ed (entget e))
          (setq ly (cdr (assoc 8 ed)))
          (setq cell (assoc ly layers))
          (if cell
            (setq layers (subst (list ly (1+ (cadr cell))) cell layers))
            (setq layers (cons (list ly 1) layers))
          )
          (setq i (1+ i))
        )
        (foreach p layers
          (write-line (strcat "  " (car p) " = " (itoa (cadr p))) f)
        )
      )
    )
  )
  (close f)
  (princ "OK")
)'''
    try:
        controller.send_command(lisp)
    except Exception as exc:
        r["lisp_error"] = str(exc)

    # 直接 LISP 求值更可靠
    try:
        controller.doc.SendCommand(lisp + "\n")
    except Exception as exc:
        r["send_error"] = str(exc)

    # 读统计文件
    try:
        import time
        for _ in range(20):
            if os.path.exists(LISP_OUT) and os.path.getsize(LISP_OUT) > 0:
                break
            time.sleep(0.5)
        r["stats"] = open(LISP_OUT, encoding="gbk", errors="replace").read() if os.path.exists(LISP_OUT) else "NO FILE"
    except Exception as exc:
        r["stats_error"] = str(exc)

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
with open(os.path.join(OUT, "inspect_quick.json"), "w", encoding="utf-8") as fh:
    json.dump(result, fh, ensure_ascii=False, indent=2, default=str)
