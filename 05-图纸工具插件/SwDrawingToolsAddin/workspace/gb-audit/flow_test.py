# -*- coding: utf-8 -*-
"""完整“SolidWorks 导出 DWG -> AutoCAD 查看校验”流程（经 CADCtrl-MCP 控制器）。

只读打开导出件，验证优化后的 CADCtrl 能力：
  start_cad -> open(read_only) -> list_layers / 系统变量 -> zoom_extents + screenshot
  -> zoom_window(标题栏) + screenshot -> plot_png -> 关闭 -> 对照 before-fix 原生导出件
"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
PROJECT_DIR = r"D:\AI\MCP\CADCtrl-MCP"
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)
from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging

setup_logging()
OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit\flow"
os.makedirs(OUT, exist_ok=True)
FINAL = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座_20261216-125231.dwg"
BEFORE = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座_20261216-125231-before-fix.dwg"

c = CADController()
ex = c.executor


def log(m):
    print(time.strftime("%H:%M:%S "), m, flush=True)


def save_shot(name):
    data = ex.submit(c.screenshot)
    p = os.path.join(OUT, name)
    with open(p, "wb") as f:
        f.write(data)
    log(f"screenshot {name} {len(data)} bytes")
    return p


def run():
    log("start_cad ...")
    if not c.start_cad():
        raise RuntimeError("start_cad failed: " + str(c.last_connect_error))
    log("CAD ready doc=" + str(c._safe_attr(c.doc, "Name")))

    if not c.open_drawing(FINAL, read_only=True):
        raise RuntimeError("open final failed: " + str(c.last_error))
    log("opened final read_only=" + str(c._safe_attr(c.doc, "ReadOnly")))

    layers = c.list_layers()
    hdr = [(l["name"], l.get("color"), l.get("linetype"), l.get("lineweight_mm")) for l in layers]
    json.dump(hdr, open(os.path.join(OUT, "layers_final.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    log(f"layers={len(hdr)} sample={hdr[:3]}")

    sysvars = {}
    for k in ("ACADVER", "DWGCODEPAGE", "INSUNITS", "LTSCALE", "LWDISPLAY", "EXTMIN", "EXTMAX"):
        try:
            sysvars[k] = c.get_system_variable(k)
        except Exception as exc:
            sysvars[k] = "ERR " + str(exc)
    json.dump(sysvars, open(os.path.join(OUT, "sysvars_final.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)
    log("sysvars " + str(sysvars))

    ok = c.zoom_extents()
    log("zoom_extents -> " + str(ok))
    time.sleep(1.2)
    save_shot("final_full.png")

    ok = c.zoom_window(4950, 20, 5960, 330)
    log("zoom_window title -> " + str(ok))
    time.sleep(1.2)
    save_shot("final_title.png")

    ok = c.zoom_window(0, 2800, 900, 4205)
    log("zoom_window tol-table -> " + str(ok))
    time.sleep(1.2)
    save_shot("final_toltable.png")

    # plot 渲染（独立于屏幕显示，看打印输出是否含图框线/乱码）
    try:
        info = ex.submit(c.plot_png, os.path.join(OUT, "final_plot.png"))
        log("plot_png -> " + str(info))
    except Exception as exc:
        log("plot_png ERR " + repr(exc))

    # 实体 JSON 导出工具小样本验证
    try:
        info = ex.submit(c.export_entities_json, os.path.join(OUT, "final_entities_sample.json"), True, 5)
        log("export_entities_json(limit=5) -> " + str(info))
    except Exception as exc:
        log("export_entities_json ERR " + repr(exc))

    if not c.close_drawing(save=False):
        log("close final ERR " + str(c.last_error))
    else:
        log("closed final")

    # 对照：原生导出件 before-fix
    if not c.open_drawing(BEFORE, read_only=True):
        log("open before failed: " + str(c.last_error))
        return
    log("opened before-fix read_only=" + str(c._safe_attr(c.doc, "ReadOnly")))
    ok = c.zoom_extents()
    log("before zoom_extents -> " + str(ok))
    time.sleep(1.2)
    save_shot("before_full.png")
    ok = c.zoom_window(4950, 20, 5960, 330)
    time.sleep(1.2)
    log("before title view " + str(ok))
    save_shot("before_title.png")
    if not c.close_drawing(save=False):
        log("close before ERR " + str(c.last_error))
    else:
        log("closed before")


try:
    ex.submit(run)
except Exception as exc:
    import traceback
    traceback.print_exc()
log("FLOW DONE")
