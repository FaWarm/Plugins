# -*- coding: utf-8 -*-
import os, sys, time
sys.stdout.reconfigure(encoding="utf-8")
sys.path.insert(0, r"D:\AI\MCP\CADCtrl-MCP")
from cadctrl.controller import CADController

OUT = os.path.dirname(os.path.abspath(__file__))
FILES = {
    "raw": r"workspace/round2/fixdiag/raw_export/CJ03000218滑座.dwg",
    "fix": os.path.join(OUT, "CJ03000218滑座.dwg"),
}
WIN = {
    "note1": (1600, 3500, 3100, 4150),
    "note2": (1700, 3550, 2600, 4050),
    "title": (5000, 0, 5945, 450),
}
c = CADController()
ex = c.executor


def log(*a):
    print(*a, flush=True)


def run():
    if not c.is_running() and not c.start_cad():
        raise RuntimeError(str(c.last_connect_error))
    for tag, rel in FILES.items():
        path = rel if os.path.isabs(rel) else os.path.abspath(rel)
        if not c.open_drawing(path, read_only=True):
            log("open fail", tag, c.last_error)
            continue
        time.sleep(1.2)
        for name, (x1, y1, x2, y2) in WIN.items():
            try:
                log("zoom", tag, name, c.zoom_window(x1, y1, x2, y2))
                time.sleep(0.8)
                png = os.path.join(OUT, "probe_%s_%s.png" % (tag, name))
                open(png, "wb").write(c.screenshot())
                log("saved", png)
            except Exception as exc:
                log("err", tag, name, repr(exc))
        log("close", tag, c.close_drawing(save=False))
    log("DONE")


try:
    ex.submit(run)
except Exception:
    import traceback
    traceback.print_exc()
