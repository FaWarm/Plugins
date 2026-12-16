# -*- coding: utf-8 -*-
"""逐个打开 DWG 只读，检查图层 Linetype/颜色并截图。"""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import pythoncom, win32com.client
from win32com.client import dynamic
from cadctrl.controller import CADController

OUT = os.path.dirname(os.path.abspath(__file__))
c = CADController()
ex = c.executor


def log(m):
    print(time.strftime("%H:%M:%S "), m, flush=True)


def inspect(tag):
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    doc = dynamic.Dispatch(app.ActiveDocument)
    layers = doc.Layers
    info = []
    for i in range(layers.Count):
        l = dynamic.Dispatch(layers.Item(i))
        d = {}
        for prop in ("Name", "Color", "Linetype", "Lineweight", "LayerOn", "Freeze", "Lock"):
            try:
                d[prop] = getattr(l, prop)
            except Exception as exc:
                d[prop] = "ERR:" + str(exc)[:60]
        info.append(d)
    json.dump(info, open(os.path.join(OUT, tag + "_layers_raw.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1, default=str)
    for d in info[:8] + [x for x in info if "图框" in str(x.get("Name")) or "05" in str(x.get("Name"))]:
        log(f"  {tag} layer {d}")
    return info


def run():
    files = [
        ("final_round2", r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座.dwg"),
        ("ez_utf8_ac1018", os.path.join(OUT, "from_ez_ac1018_utf8.dwg")),
        ("raw_ac1024", os.path.join(OUT, "from_raw_ac1024.dwg")),
    ]
    if not c.is_running() and not c.start_cad():
        raise RuntimeError("start_cad failed: " + str(c.last_connect_error))
    for tag, path in files:
        log(f"open {tag} {path}")
        if not c.open_drawing(path, read_only=True):
            log(f"  open failed: {c.last_error}")
            continue
        time.sleep(1.0)
        inspect(tag)
        try:
            log("  zoom_extents -> %s" % c.zoom_extents())
        except Exception as exc:
            log("  zoom err %r" % exc)
        time.sleep(1.0)
        try:
            data = ex.submit(c.screenshot)
            p = os.path.join(OUT, tag + "_full.png")
            open(p, "wb").write(data)
            log(f"  screenshot {len(data)} bytes -> {tag}_full.png")
        except Exception as exc:
            log("  shot err %r" % exc)
        log("  close -> %s" % c.close_drawing(save=False))
        time.sleep(0.5)
    log("DONE")


try:
    ex.submit(run)
except Exception:
    import traceback; traceback.print_exc()
