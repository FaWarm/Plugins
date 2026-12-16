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
for name in ("0", "01粗实线层", "02细实线层", "04细虚线层", "05中心线层",
             "06粗点画线层", "07细双点画线层", "08标注层", "11文本层",
             "12文本粗线层", "内框层", "外框层"):
    if name not in doc.layers:
        print(name, "MISSING")
        continue
    layer = doc.layers.get(name).dxf
    print(name, "color", layer.color, "linetype", layer.linetype,
          "lineweight", layer.lineweight)
print("stats", {k: stats.get(k) for k in
                ("layer_color", "layer_linetype", "layer_lw", "layer_created", "dimcolor")})
print("header", {k: doc.header.get(k) for k in ("$DIMSCALE", "$DIMDSEP", "$DIMSTYLE")})
