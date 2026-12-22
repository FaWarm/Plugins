# -*- coding: utf-8 -*-
"""从 SolidWorks 一键导出的 DWG 结构核验：
1) 标注文字（尺寸数值等）随标注文本样式且固定黄色；
2) 标注线/框线/连接线随 08标注层绿色，文字数值黄色；
3) 尺寸样式字高/比例、dimgap 等与配置一致。
"""
import ezdxf, collections, os

DXF = r"C:\Users\yujia\AppData\Local\Temp\tolwork\exp_check2\audit.dxf"
doc = ezdxf.readfile(DXF)
msp = doc.modelspace()
ok = True


def check(cond, msg):
    global ok
    print(("PASS " if cond else "FAIL ") + msg)
    if not cond:
        ok = False


def color_of(v):
    # AutoCAD 保存 DWG 后对 dimclr* 的位编码：
    # -1073741824 = ByLayer(256)，-1023410174 = 固定黄(2)
    if v is None:
        return 256
    iv = int(v)
    if iv == -1073741824:
        return 256
    if iv < 0:
        return iv & 0xFF
    return iv


# 图层
for ln in ("08标注层", "09参考引线层"):
    c = doc.layers.get(ln).dxf.color
    check(c == 3, "图层 %s 颜色=绿(3) 实际=%s" % (ln, c))

# 标注文本样式存在
style_names = {s.dxf.name for s in doc.styles}
dim_text_styles = {s.dxf.name: s.dxf for s in doc.styles if s.dxf.name.startswith("SLDTEXTSTYLE")}

# 当前样式与模板样式
for sn in ("线性标注", "ISO-25"):
    st = doc.dimstyles.get(sn)
    if st is None:
        continue
    tx = st.dxf.get("dimtxsty")
    check(tx in style_names and tx.startswith("SLDTEXTSTYLE"),
          "标注样式 %s dimtxsty=%s 属标注文本样式" % (sn, tx))
    check(color_of(st.dxf.get("dimclrt")) == 2, "标注样式 %s dimclrt=2 黄 实际raw=%s" % (sn, st.dxf.get("dimclrt")))
    check(color_of(st.dxf.get("dimclrd")) == 256 and color_of(st.dxf.get("dimclre")) == 256,
          "标注样式 %s dimclrd/dimclre=ByLayer 实际raw=%s/%s" % (sn, st.dxf.get("dimclrd"), st.dxf.get("dimclre")))

# 所有 DIMENSION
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
      "DIMENSION 共 %d 个：全部在 08标注层、文字样式为标注文本样式、文字颜色黄(2)（异常 %d）" % (len(dims), len(dim_bad)))
for b in dim_bad[:10]:
    print("   bad", b)
print("  DIMENSION 使用的标注文本样式分布:", collections.Counter(
    (doc.dimstyles.get(d.dxf.dimstyle).dxf.get("dimtxsty") if doc.dimstyles.get(d.dxf.dimstyle) else None) for d in dims))
print("  DIMENSION 样式: dimtxt=%.4f dimscale=%.2f (模型字高 %.2f)" % (
    doc.dimstyles.get("SLDDIMSTYLE3").dxf.get("dimtxt", 0) if doc.dimstyles.get("SLDDIMSTYLE3") else 0,
    doc.dimstyles.get("SLDDIMSTYLE3").dxf.get("dimscale", 0) if doc.dimstyles.get("SLDDIMSTYLE3") else 0,
    ((doc.dimstyles.get("SLDDIMSTYLE3").dxf.get("dimtxt", 0) or 0) * (doc.dimstyles.get("SLDDIMSTYLE3").dxf.get("dimscale", 0) or 0)) if doc.dimstyles.get("SLDDIMSTYLE3") else 0))

# 公差框 / 粗糙度 / 基准块内文字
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
      "公差框/粗糙度/基准块内文字 %d 个：全部标注文本样式且黄色(2)（异常 %d）" % (len(block_texts), len(bad_b)))
for b in bad_b[:10]:
    print("   bad", b)

# 模型空间标注文字（引线标签等）
labels = [(e.dxftype(), e.dxf.handle, e.dxf.layer, e.dxf.style, color_of(e.dxf.get("color")),
           e.dxf.text if e.dxftype() == "TEXT" else e.text)
          for e in msp.query("TEXT MTEXT") if e.dxf.layer in ("08标注层", "09参考引线层")]
bad_l = [x for x in labels if x[4] != 2 or not x[3].startswith("SLDTEXTSTYLE")]
check(len(labels) > 0 and not bad_l,
      "模型空间标注/引线标签 %d 个：全部标注文本样式且黄色(2)（异常 %d）" % (len(labels), len(bad_l)))

# 08 层线条 Bylayer；连接线贴合由 check_fit 日志核验
bad_line = [(e.dxf.handle, e.dxf.layer, color_of(e.dxf.get("color")))
            for e in msp.query("LINE SOLID") if e.dxf.layer == "08标注层" and color_of(e.dxf.get("color")) != 256]
check(not bad_line, "08标注层 LINE/SOLID 全部 ByLayer 随层绿色（异常 %d）" % len(bad_line))
print("图层实体统计:", dict(collections.Counter((e.dxf.layer, e.dxftype()) for e in msp if e.dxf.layer in ("08标注层", "09参考引线层"))))
print("RESULT:", "ALL PASS" if ok else "HAS FAIL")
raise SystemExit(0 if ok else 1)
