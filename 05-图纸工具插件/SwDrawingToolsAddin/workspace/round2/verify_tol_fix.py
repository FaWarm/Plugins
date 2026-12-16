# -*- coding: utf-8 -*-
"""单元验证：新版 staticize_tolerance_frames 生成块的文字坐标不重叠。"""
import sys
sys.path.insert(0, r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\tools")
import ezdxf
import polish_dwg as P

SRC = r"C:\Users\yujia\AppData\Local\Temp\tolwork\diag\source.dxf"
d = ezdxf.readfile(SRC)
msp = d.modelspace()

# 造一个原生 TOLERANCE 实体，content 含两行（值 + 基准），模拟真实导出
tol = msp.new_entity("TOLERANCE", dxfattribs={
    "content": "{\\Fgdt;b}%%v0.005%%v%%vA%%vB^J{\\Fgdt;c}%%v0.005%%v%%vC%%vD",
    "insert": (500.0, 500.0, 0.0),
    "dimstyle": "SLDDIMSTYLE0",
    "layer": "08标注层",
})
stats = {"tolerance_static": 0}
P.staticize_tolerance_frames(d, stats)
print("staticized", stats)

fixes = [b for b in d.blocks if b.name.startswith("SW_GTOL_FIX_")]
print("fix blocks total", len(fixes))
# 找新生成的那个（handle 来自 tol）
target = None
for b in fixes:
    texts = [(e.dxf.get("text"), round(e.dxf.insert.x, 2), round(e.dxf.insert.y, 2))
             for e in b if e.dxftype() == "TEXT"]
    # 新块应含 A/B/C/D 与 0.005 多值，且 y 有至少两种（两行）
    ys = set(t[2] for t in texts)
    if len(texts) >= 4 and len(ys) >= 2:
        target = (b.name, texts)
        break
if target:
    print("NEW BLOCK", target[0])
    for t in target[1]:
        print("   ", t)
    xs = set(t[1] for t in target[1])
    ys = set(t[2] for t in target[1])
    ok = len(xs) >= 3 and len(ys) >= 2
    print("RESULT", "PASS" if ok else "FAIL", "distinct x", len(xs), "distinct y", len(ys))
else:
    print("RESULT FAIL: no new block with multi-row text found")
