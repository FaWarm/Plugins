# -*- coding: utf-8 -*-
"""Round2：打开插件新导出的 DWG -> 截图/导出 PNG/导出 PDF -> 关闭，不保存。"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
from cadctrl.controller import CADController

OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\round2"
DWG = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座.dwg"
PDF = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座.pdf"
os.makedirs(OUT, exist_ok=True)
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


def run():
    log("attach/start cad ...")
    if not c.is_running() and not c.start_cad():
        raise RuntimeError("start_cad failed: " + str(c.last_connect_error))
    log("CAD ready version=" + str(c._safe_attr(c.app, "Version")))
    if not c.open_drawing(DWG, read_only=True):
        raise RuntimeError("open failed: " + str(c.last_error))
    log("opened " + str(c._safe_attr(c.doc, "Name")))

    layers = c.list_layers()
    json.dump(layers, open(os.path.join(OUT, "layers.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    nonempty_lt = [l for l in layers if l.get("linetype")]
    log(f"layers={len(layers)} with_linetype={len(nonempty_lt)} names_sample={[l['name'] for l in layers[:4]]}")
    for l in layers:
        if any(k in l['name'] for k in ('图框', '中心', '标注', '03')):
            log(f"  layer: {l}")

    sv = {}
    for k in ("ACADVER", "DWGCODEPAGE", "INSUNITS", "LTSCALE", "LWDISPLAY", "EXTMIN", "EXTMAX", "FILEDIA"):
        try:
            sv[k] = c.get_system_variable(k)
        except Exception as exc:
            sv[k] = "ERR " + str(exc)
    json.dump(sv, open(os.path.join(OUT, "sysvars.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)
    log("sysvars " + str(sv))

    log("zoom_extents -> " + str(c.zoom_extents()))
    time.sleep(1.0)
    save_shot("dwg_full.png")

    log("zoom_window title -> " + str(c.zoom_window(4950, 20, 5960, 330)))
    time.sleep(1.2)
    save_shot("dwg_title.png")

    try:
        info = ex.submit(c.plot_png, os.path.join(OUT, "dwg_plot.png"))
        log("plot_png -> " + str(info))
    except Exception as exc:
        log("plot_png ERR " + repr(exc))

    try:
        info = ex.submit(c.plot_pdf, PDF)
        log("plot_pdf -> " + str(info))
    except Exception as exc:
        import traceback; traceback.print_exc()
        log("plot_pdf ERR " + repr(exc))

    try:
        info = ex.submit(c.export_entities_json, os.path.join(OUT, "entities_all.json"), True, 0)
        log("export_entities_json -> " + str(info))
    except Exception as exc:
        log("export_entities_json ERR " + repr(exc))

    if not c.close_drawing(save=False):
        log("close ERR " + str(c.last_error))
    else:
        log("closed (save=False)")


try:
    ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
log("ROUND2 FLOW DONE")
