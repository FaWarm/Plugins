# -*- coding: utf-8 -*-
"""D12 核验：导出成品(1:5, 259 标注) 真实 COPYBASE/PASTEORIG 到 1:1 模板图纸后：
   ① 259 个源标注全部完整保留（样式/测量值/文字替代/类型不变）；
   ② 1:1 原图 39 标注不受影响；当前默认样式/变量不变；
   ③ 导入的 33 个 SLDDIMSTYLE* 样式 AutoCAD 生效值与源图零偏差；
   ④ 复制后在该 1:1 图纸中新建默认标注正常（样式 线性标注、字高 5/箭头 3/间距 1，测量真实 200）；
   ⑤ 编辑粘贴标注重生成后属性稳定，无巨箭头/间距跳变；
   ⑥ 记录跨比例（1:5 标注 dimscale=5 vs 1:1 新建 dimscale=1）差异说明。
"""
import json
import os
from collections import Counter

import ezdxf

BASE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(BASE, "final-fix-20261216-2245-audit.dxf")
TPL = os.path.join(BASE, "copy-1to1-template-raw.dxf")
POST = os.path.join(BASE, "copy-1to1-audit.dxf")
SRC_EFF = os.path.join(BASE, "exp_fix1_effective.json")
DST_EFF = os.path.join(BASE, "copy-1to1-effective.json")
REPORT = os.path.join(BASE, "copy-1to1-report.json")

for p in (SRC, TPL, POST, SRC_EFF, DST_EFF, REPORT):
    assert os.path.exists(p), "missing " + p

fails = []
notes = []


def sigs(path):
    doc = ezdxf.readfile(path)
    out = []
    for e in doc.modelspace().query("DIMENSION"):
        m = e.get_measurement()
        out.append((e.dxf.get("dimstyle"), round(float(m), 4) if isinstance(m, (int, float)) else str(m),
                    str(e.dxf.get("text", "")), int(e.dxf.get("dimtype", 0)) & 15))
    return out


src = sigs(SRC)
tpl = sigs(TPL)
post = sigs(POST)
cs, ct, cp = Counter(src), Counter(tpl), Counter(post)

# ① 源 259 标注全部完好在目标中
if len(src) != 259:
    fails.append("源标注数 %d != 259" % len(src))
missing = cs - cp
if missing:
    fails.append("目标缺少源标注 %d 个: %s" % (sum(missing.values()), list(missing.items())[:3]))
else:
    notes.append("源标注 259 个在目标中逐项存在（含样式/测量值/文字/类型）")

# ② 原图 39 标注完好、多出的 41 = 39 原图 + 2 新建(线性标注, 200, aligned)
if len(tpl) != 39:
    fails.append("1:1 模板原始标注数 %d != 39" % len(tpl))
if Counter(tpl) - cp:
    fails.append("1:1 原图标注被改动 %s" % list((Counter(tpl) - cp).items())[:3])
else:
    notes.append("1:1 原图 39 标注完整保留")
new_sig = ("线性标注", 200.0, "", 1)
extra = cp - cs
exp_extra = Counter(tpl) + Counter({new_sig: 2})
if extra != exp_extra:
    fails.append("粘贴后标注增量异常: 多余 %s 缺少 %s" % (list((extra - exp_extra).items())[:3], list((exp_extra - extra).items())[:3]))
else:
    notes.append("目标标注总数 %d = 源 259 + 1:1 原图 39 + 新建 2" % len(post))

# ③ 默认样式/变量前后一致 + 33 导入样式生效值零偏差
rep = json.load(open(REPORT, encoding="utf-8"))
fresh = rep["fresh_flow"]
if fresh["before"] != fresh["after_paste"]:
    fails.append("粘贴前后当前变量变化: %s" % {k: (fresh["before"][k], fresh["after_paste"][k]) for k in fresh["before"] if fresh["before"][k] != fresh["after_paste"][k]})
else:
    notes.append("粘贴前后当前变量一致: DIMSTYLE=%s DIMSCALE=%s DIMTXT=%s DIMASZ=%s DIMEXO=%s DIMEXE=%s DIMGAP=%s DIMTXSTY=%s" % (
        fresh["after_paste"]["DIMSTYLE"], fresh["after_paste"]["DIMSCALE"], fresh["after_paste"]["DIMTXT"],
        fresh["after_paste"]["DIMASZ"], fresh["after_paste"]["DIMEXO"], fresh["after_paste"]["DIMEXE"],
        fresh["after_paste"]["DIMGAP"], fresh["after_paste"]["DIMTXSTY"]))

se = json.load(open(SRC_EFF, encoding="utf-8"))["styles"]
de = json.load(open(DST_EFF, encoding="utf-8"))["styles"]
common = [n for n in se if n in de and n.startswith("SLDDIMSTYLE")]
if len(common) != 33:
    fails.append("导入 SLDDIMSTYLE* 数量 %d != 33" % len(common))
diffs = []
for n in common:
    for k, v in se[n].items():
        w = de[n].get(k)
        if isinstance(v, (int, float)) and isinstance(w, (int, float)):
            ok = abs(float(v) - float(w)) < 1e-6
        else:
            ok = str(v) == str(w)
        if not ok:
            diffs.append((n, k, v, w))
if diffs:
    fails.append("导入样式与源图生效值偏差 %d 项: %s" % (len(diffs), diffs[:5]))
else:
    notes.append("导入 33 个 SLDDIMSTYLE* 样式 AutoCAD 生效值较源图零偏差")
s3 = se.get("SLDDIMSTYLE3", {})
notes.append("粘贴标注保持 1:5 样式: SLDDIMSTYLE3 dimscale=%s dimtxt=%s dimasz=%s dimgap=%s dimtxsty=%s" % (
    s3.get("dimscale"), s3.get("dimtxt"), s3.get("dimasz"), s3.get("dimgap"), s3.get("dimtxsty")))

# ④ 新建默认标注（粘贴后 1:1 图纸当前样式）
nd = fresh["new_dim"]
expect_new = {"StyleName": "线性标注", "TextHeight": 5.0, "ArrowheadSize": 3.0, "TextGap": 1.0,
              "ExtensionLineOffset": 0.0625, "ExtensionLineExtend": 2.0, "Layer": "08标注层"}
for k, v in expect_new.items():
    got = nd.get(k)
    if isinstance(v, float):
        ok = abs(float(got) - v) < 1e-6
    else:
        ok = got == v
    if not ok:
        fails.append("新建标注 %s=%r 期望 %r" % (k, got, v))
if abs(float(nd.get("Measurement", -1)) - 200.0) > 1e-6:
    fails.append("新建标注测量值 %r != 200.0" % nd.get("Measurement"))
notes.append("粘贴后新建默认标注: 样式=%s 测量=%.4f 字高=%s 箭头=%s 间距=%s 偏移=%s 延伸=%s 层=%s" % (
    nd.get("StyleName"), nd.get("Measurement"), nd.get("TextHeight"), nd.get("ArrowheadSize"),
    nd.get("TextGap"), nd.get("ExtensionLineOffset"), nd.get("ExtensionLineExtend"), nd.get("Layer")))

g = rep["new_dim_on_pasted_geometry_821B"]
for k, v in expect_new.items():
    got = g.get(k)
    ok = abs(float(got) - v) < 1e-6 if isinstance(v, float) else got == v
    if not ok:
        fails.append("几何端点新建标注 %s=%r 期望 %r" % (k, got, v))
if abs(float(g.get("Measurement", -1)) - 200.0) > 1e-6:
    fails.append("几何端点新建标注测量值 %r != 200.0（源标注 231 同为 200.0）" % g.get("Measurement"))
notes.append("在粘贴几何真实端点间新建标注(821B): 测量=%.6f(=源标注200.0) 样式=%s 字高=%s 箭头=%s 间距=%s" % (
    g.get("Measurement"), g.get("StyleName"), g.get("TextHeight"), g.get("ArrowheadSize"), g.get("TextGap")))

# ⑤ 编辑粘贴标注前后稳定
ed = rep["edit_pasted_dim_51D6"]
b, a = ed["before"], ed["after"]
for k in ("StyleName", "Measurement", "TextHeight", "ArrowheadSize", "TextGap", "ExtensionLineOffset", "ExtensionLineExtend"):
    if b.get(k) != a.get(k):
        fails.append("编辑粘贴标注 %s 变化 %r→%r" % (k, b.get(k), a.get(k)))
if a.get("TextOverride") != "(<> )":
    fails.append("编辑粘贴标注 TextOverride=%r 未生效" % a.get("TextOverride"))
notes.append("编辑粘贴标注 51D6(SLDDIMSTYLE3, 测量 100): 样式/测量/字高 %s/箭头 %s/间距 %s 编辑前后不变，TextOverride→%r" % (
    a.get("TextHeight"), a.get("ArrowheadSize"), a.get("TextGap"), a.get("TextOverride")))

# ⑥ 跨比例差异说明（非故障）
notes.append("跨比例说明: 粘贴标注沿用 1:5 样式(dimscale=5→模型字高 17.5/箭头 15)；1:1 图纸新建标注用其 线性标注(dimscale=1→字高 5/箭头 3)；同一几何真实 1:1 尺寸 200 在两者均正确")

print("=== D12 copy to 1:1 verification ===")
for n in notes:
    print("OK:", n)
if fails:
    print("FAIL:")
    for f in fails:
        print(" -", f)
    print("RESULT: FAIL")
else:
    print("RESULT: ALL PASS")
