# -*- coding: utf-8 -*-
"""D13 核验：公差框连接线贴合（无缝隙）+ 引线/尺寸线颜色正确（无黑色线）。

背景（两轮）：
1) 用户截图反馈：与形位公差框连接的引线端头与框边之间有空隙（LEADER 2259 左端距框 2258 右边界 34.8 单位）；
   有几条与公差框连接的线是黑色：08:39 导出回退 LibreDWG dxf2dwg 把 DIMSTYLE ByLayer(256) 颜色位编码写坏，
   AutoCAD 读成 ACI 18（近黑）；LEADER 按 DIMCLRD 实时绘制，故 2259/225C/2FE1 变黑。
2) 用户再次截图：上述修复后仍有缝隙——11E 是两行阶梯框（上行 81.103 窄、下行 126.041 宽），
   连接线 13A 左端停在 11E 外接矩形右边 359.894（宽行右边）而该高度属于窄行，距实际上行右边 314.956 有 44.94 单位缝隙。
   修复：snap_to_frame 改为按块内实际边线段（与端点垂直方向相交）吸附，不再用整块 bbox。

判据：
A. 贴合：
   - 6 条 LEADER 全部位于 08标注层、颜色 ByLayer；
   - 2259 框侧端贴合 SW_GTOL_FIX_2258 实际右边线（0）；225C 贴合 225B 实际左边线；2FE1 贴合 2257 实际左边线；
   - 阶梯框 11E：连接线 13A 框侧端贴合其窄行（上行）右边线 314.956（修复前停在 359.894，缝隙 44.94），距实际边线 0；
   - 08 层带箭头（SOLID/LEADER 标记）的连接线/引线自由端点按吸附谓词均不存在 d>0.0001 的可吸附缝隙。
B. 颜色：
   - 导出生效值中所有标注样式 dimclrd/dimclre ∈ {256,3}，无 ACI 18；_LDR 引线样式 dimclrt ∈ {256,3}；
     主样式 dimclrt=2 黄；头部 $DIMCLRD/E=256；
   - DXF 中 08标注层 LINE/SOLID/LEADER 实体颜色均为 ByLayer（无显式黑/青色覆盖）；
   - LibreDWG 回退成品（exp_ldr2）：全部样式 dimclrd/dimclre=3、_LDR dimclrt=3、头部 DIMCLRD/E=3，且均无 18。
C. 回归：259 个 DIMENSION 仍在 08层；11 个 GTOL 框完整。
"""
import sys, os, json, math
import ezdxf
from ezdxf.math import Vec3

HERE = os.path.dirname(os.path.abspath(__file__))
DXF = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "final-gap2-20261217-0930-audit.dxf")
EFF = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HERE, "gap2-effective.json")
LDR_EFF = sys.argv[3] if len(sys.argv) > 3 else os.path.join(HERE, "exp_ldr2-effective.json")

ok = True
def check(cond, msg):
    global ok
    print(("PASS " if cond else "FAIL ") + msg)
    if not cond:
        ok = False

d = ezdxf.readfile(DXF)
msp = d.modelspace()
DIM = "08标注层"

# ---- 公差框：实际边线段（块内 LINE 经插入矩阵变换到 WCS）+ 外接框（对照用）
def block_segs(ins):
    segs = []
    try:
        blk = d.blocks.get(ins.dxf.name)
        mat = ins.matrix44()
    except Exception:
        return segs
    if blk is None:
        return segs
    for b in blk:
        if b.dxftype() == "LINE":
            a = mat.transform(Vec3(float(b.dxf.start.x), float(b.dxf.start.y), 0.0))
            c = mat.transform(Vec3(float(b.dxf.end.x), float(b.dxf.end.y), 0.0))
            segs.append(((float(a.x), float(a.y)), (float(c.x), float(c.y))))
    return segs

frames = {}
frame_segs = {}
ins_by_name = {}
for ins in msp.query("INSERT"):
    nm = str(ins.dxf.name)
    if "GTOL" not in nm.upper():
        continue
    segs = block_segs(ins)
    xs = [p[0] for s in segs for p in s]
    ys = [p[1] for s in segs for p in s]
    frames[nm] = (min(xs), min(ys), max(xs), max(ys))
    frame_segs[nm] = segs
    ins_by_name[nm] = ins

def dist_seg(p, a, b):
    px, py = p; ax, ay = a; bx, by = b
    dx, dy = bx - ax, by - ay
    l2 = dx * dx + dy * dy
    if l2 < 1e-12:
        return math.hypot(px - ax, py - ay)
    t = max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / l2))
    return math.hypot(px - (ax + t * dx), py - (ay + t * dy))

def dist_frame(p, nm):
    return min(dist_seg(p, a, b) for a, b in frame_segs[nm])

check(len(frames) == 11, "D13 公差框数量=11，实际=%d" % len(frames))
check(sum(1 for e in msp.query("DIMENSION") if e.dxf.layer == DIM) == 259,
      "D13 回归：259 个 DIMENSION 仍在 08标注层")

leaders = list(msp.query("LEADER"))
check(len(leaders) == 6, "D13 LEADER 共 6 条，实际=%d" % len(leaders))
ldr_by_h = {e.dxf.handle: e for e in leaders}

# A1 三条 LEADER：框侧端点贴合实际边线
for h, fname in [("2259", "SW_GTOL_FIX_2258"), ("225C", "SW_GTOL_FIX_225B"), ("2FE1", "SW_GTOL_FIX_2257")]:
    # The same fixture can acquire new block handles after reopening the drawing.
    if fname not in frame_segs:
        x, y = {"SW_GTOL_FIX_2258": (280.55, 1206.51),
                "SW_GTOL_FIX_225B": (1514.43, 1282.02),
                "SW_GTOL_FIX_2257": (746.28, 1285.59)}[fname]
        matches = [name for name, ins in ins_by_name.items()
                   if abs(ins.dxf.insert.x - x) <= .05 and abs(ins.dxf.insert.y - y) <= .05]
        if len(matches) != 1:
            check(False, "No unique frame at expected position for " + fname)
            continue
        fname = matches[0]
    # Re-export can renumber handles. Require a unique geometric match on the expected layer.
    if h not in ldr_by_h:
        matches = [e for e in leaders if e.dxf.layer == DIM and e.vertices and
                   min(dist_frame((v[0], v[1]), fname) for v in (e.vertices[0], e.vertices[-1])) <= 0.05]
        if len(matches) != 1:
            check(False, "No unique leader for " + fname)
            continue
        h = matches[0].dxf.handle
    vs = [(float(p[0]), float(p[1])) for p in ldr_by_h[h].vertices]
    g = min(dist_frame(v, fname) for v in vs)
    check(g <= 0.05, "D13 引线 %s 框侧端点到框 %s 实际边线距离=%.4f（应=0）" % (h, fname, g))

# A2 阶梯框 11E：连接线 13A 框侧端应贴合上行(窄行)右边线，不得停在整块 bbox 右边
l13a = None
for e in msp.query("LINE"):
    if e.dxf.handle == "13A":
        l13a = e
        break
if l13a is None:
    for e in msp.query("LINE"):
        if e.dxf.layer == DIM and abs(e.dxf.start.y - e.dxf.end.y) < 0.01 and abs(e.dxf.end.x - 314.956) < 0.1:
            l13a = e
            break
check(l13a is not None, "D13 找到 11E 连接线 13A（水平线，右端接竖直段 139+箭头 SOLID 138）")
if l13a is not None:
    pa = (float(l13a.dxf.start.x), float(l13a.dxf.start.y))
    pb = (float(l13a.dxf.end.x), float(l13a.dxf.end.y))
    pframe = pa if pa[0] < pb[0] else pb
    ins = ins_by_name["SW_GTOL_FIX_11E"]
    blk = d.blocks.get("SW_GTOL_FIX_11E")
    top_xs = []
    for b in blk:
        if b.dxftype() == "LINE" and abs(b.dxf.start.x - b.dxf.end.x) < 1e-6:
            lo, hi = sorted((float(b.dxf.start.y), float(b.dxf.end.y)))
            if lo >= -31.242 - 0.01 and hi <= 0.01 and (hi - lo) > 0.5:
                top_xs.append(float(b.dxf.start.x))
    top_right = float(ins.dxf.insert.x) + max(top_xs)
    d_real = dist_frame(pframe, "SW_GTOL_FIX_11E")
    bbox_right = frames["SW_GTOL_FIX_11E"][2]
    check(d_real <= 0.05 and abs(pframe[0] - top_right) <= 0.05,
          "D13 阶梯框 11E：连接线 13A 框侧端 (%.4f,%.4f) 贴合窄行右边线 x=%.4f（实际距离=%.4f，应=0；修复前停在 bbox 右边 %.4f，缝隙 44.94）" % (
              pframe[0], pframe[1], top_right, d_real, bbox_right))

# A3 通用：08 层带箭头标记(LINE+SOLID/LEADER)组件自由端点，按吸附谓词不得存在可吸附(d>1e-4)缝隙
lines = [e for e in msp if e.dxftype() == "LINE" and e.dxf.layer == DIM]
solids = [e for e in msp if e.dxftype() == "SOLID" and e.dxf.layer == DIM]
def epts(e):
    t = e.dxftype()
    if t == "LINE":
        return [(float(e.dxf.start.x), float(e.dxf.start.y)), (float(e.dxf.end.x), float(e.dxf.end.y))]
    if t == "LEADER":
        return [(float(p[0]), float(p[1])) for p in e.vertices]
    if t == "SOLID":
        return [(float(e.dxf.vtx0.x), float(e.dxf.vtx0.y)), (float(e.dxf.vtx1.x), float(e.dxf.vtx1.y)), (float(e.dxf.vtx2.x), float(e.dxf.vtx2.y))]
    return []
def close(a, b, tol=1.0):
    return abs(a[0] - b[0]) <= tol and abs(a[1] - b[1]) <= tol
def on_seg(p, a, b, eps=0.6):
    dx, dy = b[0] - a[0], b[1] - a[1]
    l2 = dx * dx + dy * dy
    if l2 < 1e-12:
        return close(p, a, eps)
    t = ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / l2
    if t < -0.01 or t > 1.01:
        return False
    return abs(p[0] - (a[0] + t * dx)) <= eps and abs(p[1] - (a[1] + t * dy)) <= eps
allsegs = []
for nm in frames:
    allsegs.extend(frame_segs[nm])
def snap_candidate(p, q):
    px, py = float(p[0]), float(p[1]); qx, qy = float(q[0]), float(q[1])
    dx, dy = abs(qx - px), abs(qy - py)
    best = None
    for (a, b) in allsegs:
        x0, y0 = a; x1, y1 = b
        if dx >= dy:
            if abs(x1 - x0) > 0.05:
                continue
            lo, hi = (y0, y1) if y0 <= y1 else (y1, y0)
            if not (lo - 1.5 <= py <= hi + 1.5):
                continue
            sx = x0
            if qx > sx + 0.05:
                if not (sx - 5.0 <= px <= sx + 60.0):
                    continue
            elif qx < sx - 0.05:
                if not (sx - 60.0 <= px <= sx + 5.0):
                    continue
            else:
                continue
            dd = abs(px - sx)
            if best is None or dd < best[0]:
                best = (dd, sx, py)
        else:
            if abs(y1 - y0) > 0.05:
                continue
            lo, hi = (x0, x1) if x0 <= x1 else (x1, x0)
            if not (lo - 1.5 <= px <= hi + 1.5):
                continue
            sy = y0
            if qy > sy + 0.05:
                if not (sy - 5.0 <= py <= sy + 60.0):
                    continue
            elif qy < sy - 0.05:
                if not (sy - 60.0 <= py <= sy + 5.0):
                    continue
            else:
                continue
            dd = abs(py - sy)
            if best is None or dd < best[0]:
                best = (dd, px, sy)
    return best
pool = lines + leaders + solids
n = len(pool)
parent = list(range(n))
def find(i):
    while parent[i] != i:
        parent[i] = parent[parent[i]]
        i = parent[i]
    return i
def union(i, j):
    ri, rj = find(i), find(j)
    if ri != rj:
        parent[ri] = rj
for i in range(n):
    pi = epts(pool[i])
    for j in range(i + 1, n):
        pj = epts(pool[j])
        linked = any(close(a, b) for a in pi for b in pj)
        if not linked:
            for a in pi:
                if pool[j].dxftype() == "LINE" and on_seg(a, pj[0], pj[1]):
                    linked = True; break
            if not linked and pool[i].dxftype() == "LINE":
                for b in pj:
                    if on_seg(b, pi[0], pi[1]):
                        linked = True; break
        if linked:
            union(i, j)
marked = set()
for i, e in enumerate(pool):
    if e.dxftype() in ("LEADER", "SOLID"):
        marked.add(find(i))
conn_lines = [e for e in lines if find(pool.index(e)) in marked]
joint_segs = []
for e in conn_lines:
    joint_segs.append((e.dxf.handle, (float(e.dxf.start.x), float(e.dxf.start.y)), (float(e.dxf.end.x), float(e.dxf.end.y))))
for e in leaders:
    vs = epts(e)
    for k in range(len(vs) - 1):
        joint_segs.append((e.dxf.handle, vs[k], vs[k + 1]))
for e in solids:
    vs = epts(e)
    for k in range(len(vs) - 1):
        joint_segs.append((e.dxf.handle, vs[k], vs[k + 1]))
def is_joint(p, self_h):
    for h, a, b in joint_segs:
        if h == self_h:
            continue
        if close(p, a, 1.0) or close(p, b, 1.0):
            return True
    return False
gaps = []
for e in conn_lines:
    ps = epts(e)
    for idx in (0, 1):
        p = ps[idx]; q = ps[1 - idx]
        if is_joint(p, e.dxf.handle):
            continue
        best = snap_candidate(p, q)
        if best is not None and best[0] > 1e-4 and best[0] <= 60.0:
            gaps.append((e.dxf.handle, tuple(round(v, 3) for v in p), round(best[0], 3)))
for e in leaders:
    vs = epts(e)
    for idx, p in enumerate(vs):
        if is_joint(p, e.dxf.handle):
            continue
        q = vs[idx - 1] if idx > 0 else vs[idx + 1]
        best = snap_candidate(p, q)
        if best is not None and best[0] > 1e-4 and best[0] <= 60.0:
            gaps.append((e.dxf.handle, tuple(round(v, 3) for v in p), round(best[0], 3)))
check(len(gaps) == 0, "D13 08层连接线/引线自由端点无 0<缝隙<=60 的可吸附间隙（异常 %s）" % gaps[:5])

# ---- 颜色
if "--geometry-only" in sys.argv:
    print("GEOMETRY:", "PASS" if ok else "FAIL")
    sys.exit(0 if ok else 1)

eff = json.load(open(EFF, encoding="utf-8"))
styles = eff["styles"]
bad = []
for nm, s in styles.items():
    for k in ("dimclrd", "dimclre"):
        if s.get(k) not in (256, 3):
            bad.append((nm, k, s.get(k)))
    if nm.upper().endswith("_LDR"):
        if s.get("dimclrt") not in (256, 3):
            bad.append((nm, "dimclrt", s.get("dimclrt")))
    elif nm in ("线性标注", "ISO-25", "AM_GB", "Standard", "SLDDIMSTYLE21", "SLDDIMSTYLE30"):
        if s.get("dimclrt") != 2:
            bad.append((nm, "dimclrt", s.get("dimclrt")))
check(len(bad) == 0, "D13 导出 %d 个标注样式 dimclrd/dimclre 均为 ByLayer(256)/绿(3)，_LDR 文字色 256/3，主样式文字黄 2，无 ACI 18（异常 %s）" % (len(styles), bad[:5]))
hc = eff.get("header_current", {})
check(hc.get("DIMCLRD") == 256 and hc.get("DIMCLRE") == 256,
      "D13 头部当前变量 DIMCLRD=%s DIMCLRE=%s（应为 256 ByLayer）" % (hc.get("DIMCLRD"), hc.get("DIMCLRE")))

col_bad = []
for e in msp:
    if e.dxftype() in ("LINE", "SOLID", "LEADER") and e.dxf.layer == DIM:
        c = e.dxf.get("color")
        if c not in (None, 256):
            col_bad.append((e.dxf.handle, e.dxftype(), c))
    if e.dxftype() == "LEADER":
        if e.dxf.layer != DIM or not str(e.dxf.get("dimstyle") or "").upper().endswith("_LDR"):
            col_bad.append((e.dxf.handle, "leader-layer/style", e.dxf.layer, e.dxf.get("dimstyle")))
check(len(col_bad) == 0, "D13 08标注层 LINE/SOLID/LEADER 均 ByLayer，6 条 LEADER 均用 *_LDR 引线样式（异常 %s）" % col_bad[:5])
for nm in ("SLDDIMSTYLE21_LDR", "SLDDIMSTYLE30_LDR"):
    s = d.dimstyles.get(nm)
    okv = s is not None and s.dxf.get("dimclrd") in (256, 3) and s.dxf.get("dimclre") in (256, 3) and s.dxf.get("dimclrt") in (256, 3)
    check(okv, "D13 DXF 引线样式 %s dimclrd/e/t=%s/%s/%s（ByLayer/绿，非黑）" % (
        nm, s.dxf.get("dimclrd") if s else None, s.dxf.get("dimclre") if s else None, s.dxf.get("dimclrt") if s else None))

ldr = json.load(open(LDR_EFF, encoding="utf-8"))
bad2 = []
for nm, s in ldr["styles"].items():
    for k in ("dimclrd", "dimclre"):
        if s.get(k) != 3:
            bad2.append((nm, k, s.get(k)))
    if nm.upper().endswith("_LDR") and s.get("dimclrt") != 3:
        bad2.append((nm, "dimclrt", s.get("dimclrt")))
lh = ldr.get("header_current", {})
check(len(bad2) == 0 and lh.get("DIMCLRD") == 3 and lh.get("DIMCLRE") == 3,
      "D13 LibreDWG 回退导出：全部样式 dimclrd/e=3、_LDR dimclrt=3、头部 DIMCLRD/E=%s/%s（无 ACI 18；异常 %s）" % (
          lh.get("DIMCLRD"), lh.get("DIMCLRE"), bad2[:5]))

print("RESULT:", "ALL PASS" if ok else "FAIL")
sys.exit(0 if ok else 1)
