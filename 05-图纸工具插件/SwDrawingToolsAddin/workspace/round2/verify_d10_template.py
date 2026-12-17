# -*- coding: utf-8 -*-
"""D9 + D10 核验：
D9  标注文字随标注文本样式且固定黄色；标注线/框线随 08标注层绿色。
D10 模板默认线性标注与其他默认标注样式的参数全部以模板为准：
    - 16 个模板标注样式在导出 DWG（AutoCAD 逐样式 GetVariable 实读）中逐字段与模板生效值一致；
      仅以下项目规则覆盖：dimscale=图纸比例 5、dimtxt=纸面 3.5、dimdsep='.'、
      dimclrt=2(黄)、dimclrd/dimclre=256(ByLayer)、dimtxsty=SLDTEXTSTYLE0；
    - 当前样式 $DIMSTYLE=线性标注，全部当前标注变量 $DIM*/DIM* 与 线性标注 最终生效值逐项一致。

用法：
  python verify_d10_template.py <audit.dxf> <exported_effective.json>
"""
import sys, os, json, collections
import ezdxf

HERE = os.path.dirname(os.path.abspath(__file__))
TPL_EFF = os.path.join(HERE, "tpl_effective_styles.json")
DXF = sys.argv[1] if len(sys.argv) > 1 else r"C:\Users\yujia\AppData\Local\Temp\tolwork\exp_tpl3\audit.dxf"
EFF = sys.argv[2] if len(sys.argv) > 2 else r"C:\Users\yujia\AppData\Local\Temp\tolwork\exp_tpl3_effective.json"

ok = True


def check(cond, msg):
    global ok
    print(("PASS " if cond else "FAIL ") + msg)
    if not cond:
        ok = False


def color_of(v):
    if v is None:
        return 256
    iv = int(v)
    if iv == -1073741824:
        return 256
    if iv < 0:
        return iv & 0xFF
    return iv


# ---------- D9 结构核验 ----------
doc = ezdxf.readfile(DXF)
msp = doc.modelspace()
for ln in ("08标注层", "09参考引线层"):
    c = doc.layers.get(ln).dxf.color
    check(c == 3, "D2 图层 %s 颜色=绿(3) 实际=%s" % (ln, c))

style_names = {s.dxf.name for s in doc.styles}
for sn in ("线性标注", "ISO-25"):
    st = doc.dimstyles.get(sn)
    check(st is not None, "D9 标注样式 %s 存在" % sn)
    if st is not None:
        tx = st.dxf.get("dimtxsty")
        check(tx in style_names and str(tx).startswith("SLDTEXTSTYLE"),
              "D9 样式 %s dimtxsty=%s 属标注文本样式" % (sn, tx))
        check(color_of(st.dxf.get("dimclrt")) == 2,
              "D9 样式 %s dimclrt=2 黄 实际raw=%s" % (sn, st.dxf.get("dimclrt")))
        check(color_of(st.dxf.get("dimclrd")) == 256 and color_of(st.dxf.get("dimclre")) == 256,
              "D9 样式 %s dimclrd/dimclre=ByLayer 实际raw=%s/%s" % (sn, st.dxf.get("dimclrd"), st.dxf.get("dimclre")))

dims = list(msp.query("DIMENSION"))
dim_bad = []
for d in dims:
    st = doc.dimstyles.get(d.dxf.dimstyle)
    tx = (st.dxf.get("dimtxsty") if st else "") or ""
    ov = d.override()
    otx = ov.get("dimtxsty", "") or tx
    oc = color_of(ov.get("dimclrt", st.dxf.get("dimclrt") if st else None))
    if d.dxf.layer != "08标注层" or otx not in style_names or not otx.startswith("SLDTEXTSTYLE") or oc != 2:
        dim_bad.append((d.dxf.handle, d.dxf.dimstyle, d.dxf.layer, otx, oc))
check(len(dims) > 0 and not dim_bad,
      "D9 DIMENSION 共 %d 个：全部 08标注层 + 标注文本样式 + 文字黄(2)（异常 %d）" % (len(dims), len(dim_bad)))

block_texts = []
for b in doc.blocks:
    bn = b.name
    if not bn or bn.startswith("*"):
        continue
    if "GTOL_FIX" in bn.upper() or "SFSYMBOL" in bn.upper():
        for e in b:
            if e.dxftype() in ("TEXT", "MTEXT"):
                stl = e.dxf.style
                col = color_of(e.dxf.get("color"))
                val = e.dxf.text if e.dxftype() == "TEXT" else e.text
                block_texts.append((bn, e.dxftype(), val, stl, col, e.dxf.layer))
bad_b = [x for x in block_texts if x[4] != 2 or not x[3].startswith("SLDTEXTSTYLE")]
check(len(block_texts) > 0 and not bad_b,
      "D9 公差框/粗糙度/基准块内文字 %d 个：全部标注文本样式且黄色(2)（异常 %d）" % (len(block_texts), len(bad_b)))

labels = [(e.dxftype(), e.dxf.handle, e.dxf.layer, e.dxf.style, color_of(e.dxf.get("color")))
          for e in msp.query("TEXT MTEXT") if e.dxf.layer in ("08标注层", "09参考引线层")]
bad_l = [x for x in labels if x[4] != 2 or not x[3].startswith("SLDTEXTSTYLE")]
check(len(labels) > 0 and not bad_l,
      "D9 模型空间标注/引线标签 %d 个：全部标注文本样式且黄色(2)（异常 %d）" % (len(labels), len(bad_l)))

bad_line = [(e.dxf.handle, e.dxf.layer, color_of(e.dxf.get("color")))
            for e in msp.query("LINE SOLID") if e.dxf.layer == "08标注层" and color_of(e.dxf.get("color")) != 256]
check(not bad_line, "D9 08标注层 LINE/SOLID 全部 ByLayer 随层绿色（异常 %d）" % len(bad_line))
print("  图层实体统计:", dict(collections.Counter((e.dxf.layer, e.dxftype()) for e in msp if e.dxf.layer in ("08标注层", "09参考引线层"))))

# ---------- D10 模板默认标注样式核验 ----------
tpl = json.load(open(TPL_EFF, encoding="utf-8"))
exp = json.load(open(EFF, encoding="utf-8"))
OVERRIDES = {"dimscale": 5.0, "dimtxt": 3.5, "dimdsep": ".", "dimclrt": 2,
             "dimclrd": 256, "dimclre": 256, "dimtxsty": "SLDTEXTSTYLE0"}
tstyles = tpl["styles"]
estyles = exp["styles"]
missing = [n for n in tstyles if n not in estyles]
check(not missing, "D10 模板 %d 个标注样式全部存在于导出 DWG（缺失 %s）" % (len(tstyles), missing))

all_ok = True
for name, tvals in tstyles.items():
    ev = estyles.get(name)
    if ev is None:
        all_ok = False
        continue
    bad = []
    for k, tv in tvals.items():
        if k in OVERRIDES:
            continue
        xv = ev.get(k)
        if isinstance(tv, (int, float)) and not isinstance(tv, bool):
            try:
                if abs(float(tv) - float(xv)) > 1e-6:
                    bad.append((k, tv, xv))
            except Exception:
                bad.append((k, tv, xv))
        elif tv != xv:
            bad.append((k, tv, xv))
    for k, want in OVERRIDES.items():
        got = ev.get(k)
        if isinstance(want, (int, float)):
            try:
                if got is None or abs(float(got) - float(want)) > 1e-6:
                    bad.append((k, want, got))
            except Exception:
                bad.append((k, want, got))
        elif str(got).lower() != str(want).lower():
            bad.append((k, want, got))
    if bad:
        all_ok = False
        print("  FAIL 样式 %s: %s" % (name, bad[:8]))
check(all_ok, "D10 16 个模板标注样式逐字段=模板生效值（仅 7 项项目规则覆盖，其余 %d 字段零偏差）" % (len(next(iter(tstyles.values())))-len(OVERRIDES)))

lin = estyles["线性标注"]
hc = exp["header_current"]
VAR_MAP = {"dimscale": "DIMSCALE", "dimtxt": "DIMTXT", "dimasz": "DIMASZ", "dimexo": "DIMEXO",
           "dimexe": "DIMEXE", "dimgap": "DIMGAP", "dimdli": "DIMDLI", "dimtfac": "DIMTFAC",
           "dimtad": "DIMTAD", "dimzin": "DIMZIN", "dimdec": "DIMDEC", "dimcen": "DIMCEN",
           "dimadec": "DIMADEC", "dimazin": "DIMAZIN", "dimtzin": "DIMTZIN", "dimclrt": "DIMCLRT",
           "dimclrd": "DIMCLRD", "dimclre": "DIMCLRE", "dimdsep": "DIMDSEP", "dimlunit": "DIMLUNIT",
           "dimtih": "DIMTIH", "dimtoh": "DIMTOH", "dimatfit": "DIMATFIT", "dimaltf": "DIMALTF",
           "dimaltd": "DIMALTD", "dimtxsty": "DIMTXSTY", "dimtofl": "DIMTOFL", "dimsah": "DIMSAH",
           "dimtolj": "DIMTOLJ", "dimpost": "DIMPOST", "dimapost": "DIMAPOST", "dimgap": "DIMGAP",
           "dimtmove": "DIMTMOVE", "dimjogang": "DIMJOGANG", "dimfxl": "DIMFXL", "dimfxlon": "DIMFXLON",
           "dimtfill": "DIMTFILL", "dimtfillclr": "DIMTFILLCLR", "dimjust": "DIMJUST", "dimsd1": "DIMSD1",
           "dimsd2": "DIMSD2", "dimse1": "DIMSE1", "dimse2": "DIMSE2", "dimtix": "DIMTIX",
           "dimsoxd": "DIMSOXD", "dimupt": "DIMUPT", "dimdle": "DIMDLE", "dimrnd": "DIMRND",
           "dimtp": "DIMTP", "dimtm": "DIMTM", "dimtvp": "DIMTVP", "dimtfill": "DIMTFILL",
           "dimaltrnd": "DIMALTRND", "dimalt": "DIMALT", "dimaltu": "DIMALTU", "dimalttd": "DIMALTTD",
           "dimaltz": "DIMALTZ", "dimalttz": "DIMALTTZ", "dimaunit": "DIMAUNIT", "dimfrac": "DIMFRAC",
           "dimlwd": "DIMLWD", "dimlwe": "DIMLWE", "dimltype": "DIMLTYPE", "dimltex1": "DIMLTEX1",
           "dimltex2": "DIMLTEX2", "dimldrblk": "DIMLDRBLK", "dimblk": "DIMBLK", "dimblk1": "DIMBLK1",
           "dimblk2": "DIMBLK2", "dimlim": "DIMLIM", "dimtol": "DIMTOL", "dimtsz": "DIMTSZ"}
hbad = []
for k, var in VAR_MAP.items():
    if k not in lin and var not in hc:
        continue
    want = lin.get(k)
    got = hc.get(var)
    if k == "dimjogang":
        # AutoCAD 活动样式读取为弧度(0.7854)，头/系统变量读取为度(45.0)：统一成度比较
        import math
        if isinstance(want, (int, float)) and want <= 2 * math.pi:
            want = math.degrees(float(want))
        if isinstance(got, (int, float)) and got <= 2 * math.pi:
            got = math.degrees(float(got))
    if isinstance(want, (int, float)) and isinstance(got, (int, float)):
        if abs(float(want) - float(got)) > 1e-6:
            hbad.append((k, want, got))
    elif str(want).lower() != str(got).lower():
        hbad.append((k, want, got))
check(not hbad, "D10 当前样式 DIMSTYLE=%s 且当前标注变量 %d 项与线性标注生效值一致（异常 %s）" % (
    hc.get("DIMSTYLE"), len([k for k in VAR_MAP if k in lin]), hbad[:6]))
check(str(hc.get("DIMSTYLE")) == "线性标注", "D10 默认标注样式=模板当前样式 线性标注，实际=%s" % hc.get("DIMSTYLE"))
check(str(lin.get("dimscale")) == "5.0" and str(lin.get("dimtxt")) == "3.500000000000000" or
      (abs(float(lin.get("dimscale")) - 5.0) < 1e-6 and abs(float(lin.get("dimtxt")) - 3.5) < 1e-6),
      "D10 线性标注覆盖后：dimscale=%s dimtxt=%s（3.5×5=17.5 模型字高）" % (lin.get("dimscale"), lin.get("dimtxt")))
check(abs(float(lin.get("dimcen")) - 0.09) < 1e-6 and abs(float(lin.get("dimgap")) - 1.0) < 1e-6 and
      int(lin.get("dimtih")) == 0 and int(lin.get("dimtoh")) == 0 and abs(float(lin.get("dimtfac")) - 0.7) < 1e-6,
      "D10 线性标注模板特征值保留：dimcen=%s dimgap=%s dimtfac=%s dimtih=%s dimtoh=%s" % (
          lin.get("dimcen"), lin.get("dimgap"), lin.get("dimtfac"), lin.get("dimtih"), lin.get("dimtoh")))
print("RESULT:", "ALL PASS" if ok else "HAS FAIL")
raise SystemExit(0 if ok else 1)
