import json
import os
import sys

import ezdxf

tools = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\tools"
sys.path.insert(0, tools)
import polish_dwg

spec_path = r"C:\Users\yujia\AppData\Local\SwDrawingToolsAddin\config\active-polish.json"
src = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座.dwg"
out = r"C:\Users\yujia\AppData\Local\Temp\tolwork\full-new.dxf"
with open(spec_path, "r", encoding="utf-8-sig") as fh:
    spec = json.load(fh)
mid = r"C:\Users\yujia\AppData\Local\Temp\tolwork\full-mid.dxf"
polish_dwg.convert(src, mid, polish_dwg.find_tool("dwg2dxf"))
doc = ezdxf.readfile(mid)
stats = polish_dwg.polish(doc, spec, [])
doc.dxfversion = "AC1024"
doc.saveas(out, encoding="utf-8")
polish_dwg.patch_table_style_file(out, spec, stats)
print("saved", out, os.path.getsize(out), stats["tolerance_static"])
