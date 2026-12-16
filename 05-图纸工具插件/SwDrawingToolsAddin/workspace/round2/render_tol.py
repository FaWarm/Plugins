# -*- coding: utf-8 -*-
"""渲染 SW_GTOL_FIX 静态块，检查公差框视觉。"""
import ezdxf
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from ezdxf.addons.drawing import RenderContext, Frontend
from ezdxf.addons.drawing.matplotlib import MatplotlibBackend

SRC = r"C:\Users\yujia\AppData\Local\Temp\tolwork\diag\source.dxf"
OUT = r"C:\Users\yujia\AppData\Local\Temp\tolwork\diag\tol_render.png"

d = ezdxf.readfile(SRC)
# 建一个临时文档，把目标块内容放进模型空间渲染
import ezdxf as edx
tmp = edx.new()
msp = tmp.modelspace()
target = None
for b in d.blocks:
    if b.name.startswith("SW_GTOL_FIX_"):
        target = b
        break
print("target", target.name)
# 复制符号块定义
for b in d.blocks:
    if b.name.startswith("SW_SYMBOL_IGTOL"):
        if b.name not in tmp.blocks:
            nb = tmp.blocks.new(name=b.name)
            for e in b:
                nb.add_entity(e.copy())
for e in target:
    msp.add_entity(e.copy())

fig = plt.figure(figsize=(12, 4), dpi=120)
ax = fig.add_axes([0, 0, 1, 1])
ctx = RenderContext(tmp)
backend = MatplotlibBackend(ax)
Frontend(ctx, backend).draw_layout(msp, finalize=True)
ax.set_aspect("equal")
ax.autoscale()
ax.set_xlim(-20, 200)
ax.set_ylim(-95, 30)
ax.set_facecolor("white")
fig.patch.set_facecolor("white")
fig.savefig(OUT, facecolor="white")
print("saved", OUT)
