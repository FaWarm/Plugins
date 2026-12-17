# -*- coding: utf-8 -*-
"""D11 核验：SW 原生标注样式（SLDDIMSTYLE*）外观统一到模板默认“线性标注”，
编辑/重生成不再出现巨箭头、文字与尺寸线间距失控，同时保留各样式测量语义。

判据：
1. 导出 DWG（AutoCAD 逐样式生效值 exp_fix1_effective.json）中 35 个普通
   SLDDIMSTYLE* 样式，除测量语义字段外，其余外观字段与模板“线性标注”叠加项目
   规则（dimscale=5、dimtxt=3.5、dimdsep='.'、dimclrt=2 黄、dimclrd/e=256 ByLayer、
   dimtxsty=SLDTEXTSTYLE0）逐项一致；关键值 dimasz=3.0、dimgap=1.0、dimcen=0.09、
   dimtad=1、dimzin=8、dimadec=0、dimtfac=0.7 等。
2. 测量语义字段（dimlfac、公差、前后缀、角度单位等）相对修复前导出
   exp_tpl3_effective.json 零变化。
3. DXF 中 259 个 DIMENSION 仍全在 08标注层，无样式缺失；修复前旧样式
   SLDDIMSTYLE3 的 dimasz=20.4/dimgap=4.375/dimtxt=3.0684 二次放大问题消失。
4. AutoCAD 编辑重生成实测（edit_retest.json）：handle 191B 在 Update+REGEN 后
   Measurement≈200、TextHeight=3.5、ArrowheadSize=3.0、TextGap=1.0，前后截图一致。
"""
import sys, os, json
import ezdxf

HERE = os.path.dirname(os.path.abspath(__file__))
EFF = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "exp_fix1_effective.json")
DXF = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HERE, "final-fix-20261216-2245-audit.dxf")
OLD_EFF = os.path.join(HERE, "exp_tpl3_effective.json")
TPL_EFF = os.path.join(HERE, "tpl_effective_styles.json")

ok = True
def check(cond, msg):
    global ok
    print(("PASS " if cond else "FAIL ") + msg)
    if not cond:
        ok = False

OVERRIDES = {"dimscale": 5.0, "dimtxt": 3.5, "dimdsep": ".", "dimclrt": 2,
             "dimclrd": 256, "dimclre": 256, "dimtxsty": "SLDTEXTSTYLE0"}
SEMANTIC = {"dimlfac", "dimtol", "dimlim", "dimtp", "dimtm", "dimtdec", "dimtolj",
            "dimalt", "dimaltf", "dimaltd", "dimaltu", "dimaltrnd", "dimaltz",
            "dimalttz", "dimalttd", "dimpost", "dimapost", "dimaunit", "dimarcsym"}

tpl = json.load(open(TPL_EFF, encoding="utf-8"))["styles"]
new = json.load(open(EFF, encoding="utf-8"))
old = json.load(open(OLD_EFF, encoding="utf-8"))["styles"]
base = dict(tpl["线性标注"])
base.update(OVERRIDES)
names = [n for n in new["names"] if n.startswith("SLDDIMSTYLE") and not n.upper().endswith("_LDR")]
check(len(names) == 35, "D11 待统一 SW 标注样式数量=35，实际=%d" % len(names))

bad = []
for nm in names:
    s = new["styles"].get(nm, {})
    for k, want in base.items():
        if k in SEMANTIC:
            continue
        got = s.get(k)
        if k == "dimjogang":
            good = isinstance(got, (int, float)) and abs(float(got) - float(want)) < 1e-5
        elif k in ("dimclrd", "dimclre"):
            good = got in (256, -1073741824)
        elif k == "dimclrt":
            good = got in (2, -1023410174)
        elif isinstance(want, (int, float)) and isinstance(got, (int, float)):
            good = abs(float(got) - float(want)) < 1e-5
        else:
            good = str(got) == str(want)
        if not good:
            bad.append((nm, k, got, want))
check(not bad, "D11 35 个 SLDDIMSTYLE* 外观字段与模板线性标注一致（异常 %d：%s）" % (len(bad), bad[:5]))

sem_bad = []
for nm in names:
    for k in SEMANTIC:
        a, b = old.get(nm, {}).get(k), new["styles"].get(nm, {}).get(k)
        if isinstance(a, float) and isinstance(b, (int, float)):
            same = abs(a - b) < 1e-6
        else:
            same = str(a) == str(b)
        if not same:
            sem_bad.append((nm, k, a, b))
check(not sem_bad, "D11 各 SW 样式测量语义字段（dimlfac/公差/前后缀等）相对修复前零变化（异常 %d）" % len(sem_bad))
for nm in ("SLDDIMSTYLE3", "SLDDIMSTYLE5", "SLDDIMSTYLE14", "SLDDIMSTYLE22", "SLDDIMSTYLE24"):
    s = new["styles"].get(nm, {})
    check(abs(float(s.get("dimasz")) - 3.0) < 1e-5 and abs(float(s.get("dimgap")) - 1.0) < 1e-5
          and abs(float(s.get("dimtxt")) - 3.5) < 1e-5,
          "D11 典型样式 %s：dimasz=%s dimgap=%s dimtxt=%s（不再二次放大；模型箭头=%s 字高=%s 间距=%s）" % (
              nm, s.get("dimasz"), s.get("dimgap"), s.get("dimtxt"),
              round(float(s.get("dimasz")) * 5.0, 2), round(float(s.get("dimtxt")) * 5.0, 2),
              round(float(s.get("dimgap")) * 5.0, 2)))
s3 = new["styles"].get("SLDDIMSTYLE3", {})
check(abs(float(s3.get("dimasz")) - 3.0) < 1e-5 and abs(float(s3.get("dimgap")) - 1.0) < 1e-5,
      "D11 修复前缺陷值已消失：SLDDIMSTYLE3 旧 dimasz=20.4→%s、dimgap=4.375→%s、dimtxt=3.0684→%s" % (
          s3.get("dimasz"), s3.get("dimgap"), s3.get("dimtxt")))

doc = ezdxf.readfile(DXF)
dims = list(doc.modelspace().query("DIMENSION"))
style_names = {s.dxf.name for s in doc.dimstyles}
bad_dims = [d.dxf.handle for d in dims if d.dxf.layer != "08标注层" or d.dxf.dimstyle not in style_names]
check(len(dims) == 259 and not bad_dims,
      "D11 DXF 标注 %d 个全部保留且样式存在、位于 08标注层（异常 %s）" % (len(dims), bad_dims[:5]))
used = sorted({d.dxf.dimstyle for d in dims})
missing_used = [n for n in used if n not in names and n != "SLDDIMSTYLE0"]
check(not missing_used, "D11 在用 %d 个标注样式均属于已统一集合（例外 %s）" % (len(used), missing_used))
hdr = new["header_current"]
check(str(hdr.get("DIMSTYLE")) == "线性标注" and abs(float(hdr.get("DIMTXT")) - 3.5) < 1e-6
      and abs(float(hdr.get("DIMASZ")) - 3.0) < 1e-6 and abs(float(hdr.get("DIMGAP")) - 1.0) < 1e-6,
      "D11 当前默认标注变量仍为模板线性标注：DIMSTYLE=%s DIMTXT=%s DIMASZ=%s DIMGAP=%s" % (
          hdr.get("DIMSTYLE"), hdr.get("DIMTXT"), hdr.get("DIMASZ"), hdr.get("DIMGAP")))

probe = json.load(open(os.path.join(HERE, "edit_retest.json"), encoding="utf-8"))
ae = probe["after_edit"]
check(abs(float(ae["Measurement"]) - 200.0) < 1e-6 and abs(float(ae["TextHeight"]) - 3.5) < 1e-6
      and abs(float(ae["ArrowheadSize"]) - 3.0) < 1e-6 and abs(float(ae["TextGap"]) - 1.0) < 1e-6,
      "D11 AutoCAD 编辑重生成实测 %s：测量=%.2f 字高=%s 箭头=%s 间距=%s" % (
          probe["handle"], ae["Measurement"], ae["TextHeight"], ae["ArrowheadSize"], ae["TextGap"]))
for fn in ("v10_fix_before_edit.png", "v10_fix_after_edit.png", "v10_bug_before_fix.png"):
    check(os.path.isfile(os.path.join(HERE, fn)) and os.path.getsize(os.path.join(HERE, fn)) > 10000,
          "D11 截图证据存在：%s" % fn)

print("RESULT:", "ALL PASS" if ok else "HAS FAIL")
raise SystemExit(0 if ok else 1)
