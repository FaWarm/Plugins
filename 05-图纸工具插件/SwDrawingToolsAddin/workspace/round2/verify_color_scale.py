# -*- coding: utf-8 -*-
"""验证：标注样式颜色 ByLayer + dimscale 随图纸比例联动。"""
import sys, json
sys.path.insert(0, r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\tools")
import ezdxf
import polish_dwg as P

SRC = r"C:\Users\yujia\AppData\Local\Temp\tolwork\diag\source.dxf"
SPEC = r"C:\Users\yujia\AppData\Local\SwDrawingToolsAddin\config\active-polish.json"
spec = json.load(open(SPEC, encoding="utf-8-sig"))

def run(factor_override=None):
    d = ezdxf.readfile(SRC)
    if factor_override:
        spec2 = dict(spec)
        spec2["drawing_scale"] = {"numerator": 1, "denominator": factor_override,
                                  "factor": float(factor_override)}
    else:
        spec2 = spec
    stats = P.polish(d, spec2, [])
    return d, stats

print("=== 配色 ByLayer 验证 ===")
d, st = run()
print("stats dimcolor(fixed)=", st.get("dimcolor"), " dimcolor_bylayer=", st.get("dimcolor_bylayer"))
for n in ("线性标注", "Standard", "SLDDIMSTYLE0", "SLDDIMSTYLE1"):
    s = d.dimstyles.get(n)
    if s:
        print("  %-14s clrt=%-6s clrd=%-6s clre=%-6s" %
              (n, s.dxf.get("dimclrt"), s.dxf.get("dimclrd"), s.dxf.get("dimclre")))
print("  header $DIMCLRT=", d.header.get("$DIMCLRT"))
print("  layer 08标注层 color=", d.layers.get("08标注层").dxf.color)

print("\n=== 比例联动验证（1:5 -> 1:10）===")
d5, st5 = run(5)
d10, st10 = run(10)
for label, d in (("1:5", d5), ("1:10", d10)):
    s = d.dimstyles.get("SLDDIMSTYLE0")
    print("  %s: SLDDIMSTYLE0 dimscale=%s dimtxt=%s | header DIMSCALE=%s DIMTXT=%s" %
          (label, s.dxf.get("dimscale"), s.dxf.get("dimtxt"),
           d.header.get("$DIMSCALE"), d.header.get("$DIMTXT")))
    # 视觉高度 = dimtxt * dimscale
    try:
        vis = float(s.dxf.get("dimtxt")) * float(s.dxf.get("dimscale"))
        print("       视觉字高(模型) = %.4f" % vis)
    except Exception:
        pass
