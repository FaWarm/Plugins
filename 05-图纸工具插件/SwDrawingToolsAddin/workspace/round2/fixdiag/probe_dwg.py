# -*- coding: utf-8 -*-
"""在 AutoCAD 中只读检查若干 DWG：图层属性读回 + 截图。用法: python probe_dwg.py <tag=path> ..."""
import json, os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
import win32com.client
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
    for d in info[:9]:
        log(f"  {tag} {d}")
    return info


def run(pairs):
    if not c.is_running() and not c.start_cad():
        raise RuntimeError("start_cad failed: " + str(c.last_connect_error))
    for tag, path in pairs:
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


pairs = []
for arg in sys.argv[1:]:
    tag, path = arg.split("=", 1)
    pairs.append((tag, path))
try:
    ex.submit(run, pairs)
except Exception:
    import traceback; traceback.print_exc()
