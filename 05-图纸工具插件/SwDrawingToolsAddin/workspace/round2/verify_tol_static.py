import json
import sys

import ezdxf

tools = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\tools"
sys.path.insert(0, tools)
import polish_dwg

spec_path = r"C:\Users\yujia\AppData\Local\SwDrawingToolsAddin\config\active-polish.json"
dxf_path = r"C:\Users\yujia\AppData\Local\Temp\tolwork\latest.dxf"
with open(spec_path, "r", encoding="utf-8-sig") as fh:
    spec = json.load(fh)
doc = ezdxf.readfile(dxf_path)
stats = polish_dwg.polish(doc, spec, [])
tols = list(doc.modelspace().query("TOLERANCE"))
fixes = [b for b in doc.blocks if b.name.startswith("SW_GTOL_FIX_")]
print("TOLERANCE left", len(tols), "static blocks", len(fixes),
      "stats", stats.get("tolerance_static"))
for b in fixes[:3]:
    xs, ys, texts = [], [], []
    for e in b:
        if e.dxftype() == "LINE":
            xs.extend([e.dxf.start.x, e.dxf.end.x])
            ys.extend([e.dxf.start.y, e.dxf.end.y])
        elif e.dxftype() == "TEXT":
            texts.append(e.dxf.text)
    print(b.name, "x", round(min(xs), 3), round(max(xs), 3),
          "y", round(min(ys), 3), round(max(ys), 3), "texts", texts)
for leader in doc.modelspace().query("LEADER"):
    h = leader.dxf.get("annotation_handle")
    if h and h != "0":
        try:
            target = doc.entitydb.get(h).dxftype()
        except Exception:
            target = "missing"
        print("leader", leader.dxf.handle, "annotation", h, "target", target)
