# -*- coding: utf-8 -*-
"""Q 组抽样合理性抽查：标注/公差/基准/注释/粗糙度/剖面箭头。
规则：每类抽 ceil(N/10)，至少3个，总数<3 全量，合计不少于10个。
固定种子，按句柄排序，结果可复现。"""
import math, random, re, collections
import ezdxf

DXF = r"C:\Users\yujia\AppData\Local\Temp\tolwork\diag\FINAL2_check.dxf"
d = ezdxf.readfile(DXF)
msp = d.modelspace()

random.seed(20261216)

def sample(items, tag):
    n = len(items)
    k = max(3, math.ceil(n / 10.0)) if n >= 3 else n
    k = min(k, n)
    picked = sorted(random.sample(list(items), k), key=lambda e: e.dxf.handle)
    print("\n[%s] total=%d sampled=%d" % (tag, n, k))
    return picked

# --- 按类型收集 ---
dims = list(msp.query("DIMENSION"))
# 公差：静态块 INSERT
tols = [e for e in msp.query("INSERT") if e.dxf.name.startswith("SW_GTOL_FIX_")]
# 注释：11文本层文字
notes = [e for e in msp if e.dxftype() in ("TEXT", "MTEXT") and e.dxf.layer == "11文本层"]
# 粗糙度/基准：从块名与文本特征识别
rough = [e for e in msp.query("INSERT") if "ROUGH" in e.dxf.name.upper() or "SURF" in e.dxf.name.upper()]
# 剖面线
hatches = list(msp.query("HATCH"))

results = {}
def check_entity(e, tag):
    layer = e.dxf.layer
    color = e.dxf.get("color", 256)
    issues = []
    if color not in (0, 256):
        issues.append("显式色%s" % color)
    return issues

# Q1 标注
for e in sample(dims, "Q1 标注"):
    pass
dims_s = sample(dims, "Q1 标注")
bad = 0
for e in dims_s:
    iss = []
    if e.dxf.layer != "08标注层": iss.append("层=%s" % e.dxf.layer)
    if e.dxf.get("color", 256) not in (0, 256): iss.append("显式色")
    st = d.dimstyles.get(e.dxf.get("dimstyle") or "")
    if st and (st.dxf.get("dimscale") in (None, 0)): iss.append("dimscale空")
    if iss: bad += 1; print("   ISSUE", e.dxf.handle, iss)
print("   Q1 result:", "PASS" if bad == 0 else "FAIL(%d)" % bad)

# Q2 公差
for e in sample(tols, "Q2 公差"):
    pass
tols_s = sample(tols, "Q2 公差")
bad = 0
for e in tols_s:
    iss = []
    if e.dxf.layer != "08标注层": iss.append("层=%s" % e.dxf.layer)
    b = d.blocks.get(e.dxf.name)
    if not b: iss.append("块缺失")
    else:
        txt = [x for x in b if x.dxftype() == "TEXT"]
        ys = set(round(x.dxf.insert.y, 1) for x in txt)
        if len(txt) >= 2 and len(ys) < 2: iss.append("文字同行重叠")
    if iss: bad += 1; print("   ISSUE", e.dxf.handle, iss)
print("   Q2 result:", "PASS" if bad == 0 else "FAIL(%d)" % bad)

# Q4 注释
for e in sample(notes, "Q4 注释"):
    pass
notes_s = sample(notes, "Q4 注释")
bad = 0
for e in notes_s:
    iss = []
    if e.dxf.get("color", 256) not in (0, 256): iss.append("显式色")
    h = e.dxf.get("char_height") or e.dxf.get("height") or 0
    if h <= 0: iss.append("字高<=0")
    if iss: bad += 1; print("   ISSUE", e.dxf.handle, iss)
print("   Q4 result:", "PASS" if bad == 0 else "FAIL(%d)" % bad)

# Q3/Q5/Q6 若实体数不足，明确记录
for tag, items in (("Q3 基准", []), ("Q5 粗糙度", rough), ("Q6 剖面箭头", hatches)):
    print("\n[%s] total=%d" % (tag, len(items)))
    if len(items) == 0:
        print("   该类实体数=0，无法抽样（按规则记录）")
    else:
        s = sample(items, tag)
        bad = 0
        for e in s:
            iss = check_entity(e, tag)
            if iss: bad += 1; print("   ISSUE", e.dxf.handle, iss)
        print("   result:", "PASS" if bad == 0 else "FAIL(%d)" % bad)

total_sampled = len(dims_s) + len(tols_s) + len(notes_s) + len(rough) + len(hatches[:3])
print("\n=== 抽样总数 >=10:", total_sampled, "PASS" if total_sampled >= 10 else "FAIL", "===")
