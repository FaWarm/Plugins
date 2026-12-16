# -*- coding: utf-8 -*-
"""裁剪渲染指定坐标区域，检查公差框/标注真实布局。"""
import sys
import ezdxf
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from ezdxf.addons.drawing import RenderContext, Frontend
from ezdxf.addons.drawing.config import Configuration, BackgroundPolicy
from ezdxf.addons.drawing.matplotlib import MatplotlibBackend

SRC = sys.argv[1] if len(sys.argv) > 1 else r"C:\Users\yujia\AppData\Local\Temp\tolwork\diag\source.dxf"
# 目标公差框插入点附近（可由命令行覆盖）
CX = float(sys.argv[2]) if len(sys.argv) > 2 else 909.17
CY = float(sys.argv[3]) if len(sys.argv) > 3 else 1170.36
HALF = float(sys.argv[4]) if len(sys.argv) > 4 else 130.0

d = ezdxf.readfile(SRC)
msp = d.modelspace()
fig = plt.figure(figsize=(9, 7), dpi=130)
ax = fig.add_axes([0, 0, 1, 1])
ax.set_facecolor("#1c1c1c")
ctx = RenderContext(d)
ctx.set_current_layout(msp)
backend = MatplotlibBackend(ax)
cfg = Configuration(background_policy=BackgroundPolicy.BLACK)
Frontend(ctx, backend, config=cfg).draw_layout(msp, finalize=False)
ax.set_xlim(CX - HALF, CX + HALF)
ax.set_ylim(CY - HALF, CY + HALF)
ax.set_aspect("equal")
fig.patch.set_facecolor("#1c1c1c")
out = SRC.replace(".dxf", "_tolcrop.png")
fig.savefig(out, facecolor="#1c1c1c")
print("saved", out)
