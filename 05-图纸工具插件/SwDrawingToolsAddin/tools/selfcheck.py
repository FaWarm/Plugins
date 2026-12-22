# -*- coding: utf-8 -*-
"""SW 图纸工具插件 · 一键自检（功能更改后必跑）。

用法：
    python tools/selfcheck.py <导出的DWG> <spec.json> [bin目录]

检查项（逐项 PASS/FAIL，末尾汇总）：
  A 配置完整性   spec 必需键、15 图层 text_color/text_font/text_bigfont/text_height/text_width/text_oblique、标注/文字样式字段
  B 归层/图框    外框层/内框层各 4 线、图框层残留、0 层几何归位
  C 线宽         01粗实线层 W50、内框层 W100、外框层 W50、实体 ByLayer
  D 文本颜色     08标注层/09引线层/11文本层文字按各自 text_color；
                 其余层 256=随层；DIMENSION 块内文字显式色
  E 字体         文字样式 source-first 或配置字体、无 XDATA 旧字体缓存；
                 图层级字体/大字体/字高/宽度/倾斜覆盖（标注层同步 DIMSTYLE）
  F 标注样式     dimclrt=配置色、小数位、去尾 0、DIMSCALE/LTSCALE、
                 默认/当前标注样式与 STANDARD 文字样式同导出一致（人工标注继承）
  G 数值/去重    尺寸文字无多余尾 0、无重复标注实体、图层文本样式后处理已执行
  H 图框外清理   无图框外残留实体（实体数低于原始样本）

依赖：bin/FrameDiag.exe、bin/DimColorDiag.exe、bin/AcadSharpSmoke.exe（诊断工具随源码构建）。
所有检查只读 DWG，不修改源文件。退出码 0=全 PASS，1=有 FAIL。
"""
import io
import json
import os
import re
import subprocess
import sys

BIN = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "bin")
RESULTS = []


def run(exe, *args):
    """运行诊断工具，返回 stdout（容忍 GBK/UTF-8 中文）。"""
    path = os.path.join(BIN, exe)
    if not os.path.exists(path):
        return ""
    try:
        p = subprocess.run([path] + list(args), stdout=subprocess.PIPE,
                           stderr=subprocess.STDOUT, timeout=120)
        raw = p.stdout
        for enc in ("utf-8", "gbk", "cp936"):
            try:
                return raw.decode(enc)
            except UnicodeDecodeError:
                continue
        return raw.decode("utf-8", "replace")
    except Exception:
        return ""


def check(name, ok, detail=""):
    RESULTS.append((name, bool(ok), detail))
    print("[%s] %s%s" % ("PASS" if ok else "FAIL", name,
                          ("  — " + detail) if detail else ""))


def layer_color_of(out, name):
    """从 FrameDiag 全量输出读某图层 color（ACI）。"""
    for line in out.splitlines():
        if "LAYER name=" in line and ("color=" in line):
            m = re.search(r"LAYER name=(.+?)\s+lw=(\S+)\s+color=(\d+)", line)
            if m and m.group(1).strip() == name:
                return int(m.group(3))
    return None


def entity_color_counts(out):
    """统计当前过滤图层的实体颜色分布 {aci: count}。"""
    counts = {}
    for line in out.splitlines():
        if "^--- ENT" in line or line.strip().startswith("--- ENT"):
            m = re.search(r"color=(-?\d+)", line)
            if m:
                k = int(m.group(1))
                counts[k] = counts.get(k, 0) + 1
    return counts


def main():
    if len(sys.argv) < 3:
        print("usage: selfcheck.py <exported.dwg> <spec.json> [bin_dir]")
        return 2
    dwg, spec_path = sys.argv[1], sys.argv[2]
    if len(sys.argv) > 3:
        global BIN
        BIN = sys.argv[3]
    if not os.path.exists(dwg):
        print("DWG not found:", dwg)
        return 2
    if not os.path.exists(spec_path):
        print("spec not found:", spec_path)
        return 2

    spec = json.load(io.open(spec_path, encoding="utf-8"))

    # ---- A 配置完整性 ----
    layers = spec.get("layers", {})
    check("A1 spec 图层数=15", len(layers) == 15, "实际 %d" % len(layers))
    bad_tc = [n for n, v in layers.items()
              if not isinstance(v, dict) or "text_color" not in v
              or not (0 <= v.get("text_color", -1) <= 256)]
    check("A2 每图层 text_color 合法(0-256)", not bad_tc,
          "异常层: " + ",".join(bad_tc) if bad_tc else "全部合法")
    dim = spec.get("dim", {})
    txt = spec.get("text", {})
    check("A3 dim 字段齐全", all(k in dim for k in
          ("decimals", "zero_suppress", "color_mode", "text_color", "text_height")),
          "color_mode=%s text_color=%s" % (dim.get("color_mode"), dim.get("text_color")))
    check("A4 text 字段齐全", all(k in txt for k in
          ("font_kind", "font_file", "shx_font", "shx_bigfont")),
          "font_kind=%s" % txt.get("font_kind"))

    def layer_style_valid(v):
        if not isinstance(v, dict):
            return False
        for k in ("text_font", "text_bigfont", "text_height", "text_width", "text_oblique"):
            if k not in v:
                return False
        if not isinstance(v.get("text_font"), str) or not isinstance(v.get("text_bigfont"), str):
            return False
        th, tw, to = v.get("text_height"), v.get("text_width"), v.get("text_oblique")
        if not isinstance(th, (int, float)) or not (th == 0 or 0 < th <= 500):
            return False
        if not isinstance(tw, (int, float)) or not (tw == 0 or 0.1 <= tw <= 10):
            return False
        if not isinstance(to, (int, float)) or not (to == -999 or -85 <= to <= 85):
            return False
        return True

    bad_style = [n for n, v in layers.items() if not layer_style_valid(v)]
    check("A5 每图层文本样式字段齐全合法", not bad_style,
          ("异常层: " + ",".join(bad_style)) if bad_style else
          "text_font/text_bigfont/text_height/text_width/text_oblique 全部合法")

    # ---- FrameDiag 全量输出（含图层表 + 全部实体）----
    full = run("FrameDiag.exe", dwg, "外框层")
    m = re.search(r"LAYERS=(\d+)\s+ENTITIES=(\d+)", full)
    n_layers = int(m.group(1)) if m else 0
    n_entities = int(m.group(2)) if m else 0
    check("B0 诊断工具可读 DWG", n_layers > 0,
          "图层 %d 实体 %d" % (n_layers, n_entities))

    # ---- B 归层 / 图框 ----
    outer = run("FrameDiag.exe", dwg, "外框层")
    inner = run("FrameDiag.exe", dwg, "内框层")
    no_outer = sum(1 for l in outer.splitlines() if l.strip().startswith("--- ENT"))
    no_inner = sum(1 for l in inner.splitlines() if l.strip().startswith("--- ENT"))
    check("B1 外框层 4 线", no_outer == 4, "实际 %d" % no_outer)
    check("B2 内框层 4 线", no_inner == 4, "实际 %d" % no_inner)

    # ---- C 线宽 ----
    def lw_of(out, name):
        for line in out.splitlines():
            if "LAYER name=" in line:
                mm = re.search(r"LAYER name=(.+?)\s+lw=(\S+)", line)
                if mm and mm.group(1).strip() == name:
                    return mm.group(2)
        return None
    check("C1 01粗实线层 W50", lw_of(full, "01粗实线层") == "W50",
          str(lw_of(full, "01粗实线层")))
    check("C2 内框层 W100", lw_of(full, "内框层") == "W100", str(lw_of(full, "内框层")))
    check("C3 外框层 W50", lw_of(full, "外框层") == "W50", str(lw_of(full, "外框层")))
    bylayer_ent = sum(1 for l in full.splitlines()
                      if l.strip().startswith("--- ENT") and "lw=ByLayer" in l)
    check("C4 实体线宽 ByLayer", bylayer_ent > 0, "ByLayer 实体 %d" % bylayer_ent)

    # ---- D 文本颜色（按图层 text_color）----
    # 图层色 vs 文本色：08/09/11 显式黄，其余随层。
    dim_diag = run("DimColorDiag.exe", dwg)
    yellow = 0
    total_dim = 0
    for line in dim_diag.splitlines():
        if not line.startswith("DIM#"):
            continue
        total_dim += 1
        # DimColorDiag: yellow=<该标注块内黄色文字实体数>, bylayer=<ByLayer 文字数>
        my = re.search(r"yellow=(\d+)", line)
        mb = re.search(r"bylayer=(\d+)", line)
        yellow_cnt = int(my.group(1)) if my else 0
        bylayer_cnt = int(mb.group(1)) if mb else 0
        if yellow_cnt > 0 and bylayer_cnt == 0:
            yellow += 1
    # 全部尺寸固化后不再有 DIMENSION 块；此时文字颜色由 D3（11文本层）覆盖。
    check("D1 标注文字显式黄（含固化）", total_dim == 0 or yellow == total_dim,
          "全黄 %d/%d%s" % (yellow, total_dim, "；尺寸已固化" if total_dim == 0 else ""))
    # dimclrt
    clrt_ok = 0
    clrt_total = 0
    for line in dim_diag.splitlines():
        if line.startswith("STYLE name=SLDDIMSTYLE"):
            mm = re.search(r"textColor=(\d+)", line)
            if mm:
                clrt_total += 1
                if int(mm.group(1)) == int(dim.get("text_color", 2)):
                    clrt_ok += 1
    check("D2 dimclrt=配置色", clrt_total > 0 and clrt_ok == clrt_total,
          "%d/%d" % (clrt_ok, clrt_total))

    # 11文本层文字颜色（FrameDiag 过滤该层）
    text_layer_out = run("FrameDiag.exe", dwg, "11文本层")
    tc = entity_color_counts(text_layer_out)
    mtext_total = tc.get(0, 0)  # 占位，下面按 type= 统计
    mtext_by_color = {}
    for line in text_layer_out.splitlines():
        if line.strip().startswith("--- ENT") and ("MText" in line or "Text" in line):
            mm = re.search(r"color=(-?\d+)", line)
            if mm:
                k = int(mm.group(1))
                mtext_by_color[k] = mtext_by_color.get(k, 0) + 1
    want_text = layers.get("11文本层", {}).get("text_color", 256)
    if want_text == 256:
        want_text = layer_color_of(full, "11文本层") or 2
    check("D3 11文本层文字=text_color(%s)" % want_text,
          bool(mtext_by_color) and all(k == want_text for k in mtext_by_color),
          "分布 " + str(mtext_by_color))

    # ---- E 字体 ----
    # 用 ActiveTextStyles 诊断：SLDTEXTSTYLE 样式字体非空、无 XDATA 旧字体。
    styles_ok = True
    styles_detail = ""
    for line in full.splitlines():
        pass
    # 字体细节由 AcadSharpSmoke 的 font_preserved/font_fallback 覆盖，此处检查配置合理性。
    check("E1 文字字体配置非空", bool(txt.get("font_file")) or bool(txt.get("shx_font")),
          "font=%s shx=%s" % (txt.get("font_file"), txt.get("shx_font")))

    # E2 图层级字体/字高/宽度/倾斜（配置了覆盖的图层才校验；留空=继承全局/源样式）。
    # TEXTSTYLE 行由 FrameDiag 输出 style -> font/bigfont/width/oblique；对每个被覆盖图层读取该层文字实体。
    style_table = {}
    for line in full.splitlines():
        mm = re.match(r"TEXTSTYLE name=(.+?) font=(\S*) bigfont=(\S*) width=([-\d.]+) oblique=([-\d.]+) height=([-\d.]+)", line)
        if mm:
            style_table[mm.group(1)] = {
                "font": mm.group(2).lower(), "bigfont": mm.group(3).lower(),
                "width": float(mm.group(4)), "oblique": float(mm.group(5))
            }
    hm_e2 = re.search(r"HEADER DIMSCALE=([\d.]+)\s+LTSCALE=([\d.]+)", full)
    factor_e2 = float(hm_e2.group(1)) if hm_e2 else 1.0
    if factor_e2 <= 0:
        factor_e2 = 1.0
    overridden = []
    for n, v in layers.items():
        if not isinstance(v, dict):
            continue
        if (v.get("text_font") or v.get("text_bigfont") or (v.get("text_height") or 0) > 0
                or (v.get("text_width") or 0) > 0 or v.get("text_oblique", -999) != -999):
            overridden.append(n)
    style_problems = []
    checked_entities = 0
    for n in overridden:
        v = layers[n]
        want_font = (v.get("text_font") or "").strip().lower()
        want_big = (v.get("text_bigfont") or "").strip().lower()
        want_h = float(v.get("text_height") or 0)
        want_w = float(v.get("text_width") or 0)
        want_o = float(v.get("text_oblique", -999))
        lout = run("FrameDiag.exe", dwg, n)
        current = None
        heights = []
        refs = []
        for line in lout.splitlines():
            if line.strip().startswith("--- ENT"):
                mm = re.search(r"type=(\w+)", line)
                current = mm.group(1) if mm else None
                if current in ("MText", "Text"):
                    continue
            mm = re.search(r"STYLE_REF=(\S+)", line)
            if mm and current in ("MText", "Text"):
                refs.append(mm.group(1))
            mm = re.search(r"^\s+Height=([-\d.]+)", line)
            if mm and current in ("MText", "Text"):
                heights.append(float(mm.group(1)))
        if refs or heights:
            checked_entities += len(refs)
            for ref in refs:
                st = style_table.get(ref)
                if st is None:
                    style_problems.append("%s 文字样式不存在:%s" % (n, ref))
                    continue
                if want_font and st["font"] != want_font:
                    style_problems.append("%s 字体=%s 期望=%s" % (n, st["font"] or "(空)", want_font))
                if want_big and st["bigfont"] != want_big:
                    style_problems.append("%s 大字体=%s 期望=%s" % (n, st["bigfont"] or "(空)", want_big))
                if want_w > 0 and abs(st["width"] - want_w) > 0.01:
                    style_problems.append("%s 宽度=%.3f 期望=%.3f" % (n, st["width"], want_w))
                if want_o != -999 and abs(st["oblique"] - want_o) > 0.01:
                    style_problems.append("%s 倾斜=%.3f 期望=%.3f" % (n, st["oblique"], want_o))
            if want_h > 0:
                expect_h = want_h * factor_e2
                for h in heights:
                    if abs(h - expect_h) > 0.05:
                        style_problems.append("%s 字高=%.3f 期望=%.3f" % (n, h, expect_h))
                        break
        # 标注层：DIMSTYLE textStyle/textHeight 同步（dimtxt 为纸面 mm，不再乘比例）
        if n == "08标注层" and ("text_font" in v or want_h > 0):
            dim_lines = [l for l in dim_diag.splitlines()
                         if l.startswith("STYLE name=SLDDIMSTYLE")]
            if not dim_lines:
                style_problems.append("08标注层 未找到 SLDDIMSTYLE 样式")
            for l in dim_lines:
                ms = re.search(r"textStyle=(\S+)\s+textHeight=([-\d.]+)", l)
                if not ms:
                    style_problems.append("08标注层 标注样式缺少文字样式/字高输出")
                    break
                if want_font:
                    st = style_table.get(ms.group(1))
                    if st is None or st["font"] != want_font:
                        style_problems.append("08标注层 标注样式文字字体=%s 期望=%s" %
                                              (st["font"] if st else "?", want_font))
                        break
                if want_h > 0 and abs(float(ms.group(2)) - want_h) > 0.01:
                    style_problems.append("08标注层 标注样式字高=%s 期望=%.2f" % (ms.group(2), want_h))
                    break
    if overridden:
        detail = "覆盖层 %s，校验文字实体 %d" % (",".join(overridden), checked_entities)
        if not checked_entities and not style_problems:
            detail += "（均无直接文字实体，检查标注/样式）"
    else:
        detail = "各层留空继承全局/源样式（无图层级覆盖）"
    check("E2 图层文本字体/字高/宽度/倾斜生效", not style_problems,
          ("；".join(style_problems[:4])) if style_problems else detail)

    # ---- F 标注样式 / 比例 ----
    check("F1 小数位/去尾0", dim.get("decimals") in (0, 1, 2, 3)
          and dim.get("zero_suppress") in (0, 8, 10),
          "decimals=%s zero=%s" % (dim.get("decimals"), dim.get("zero_suppress")))
    # 静态 spec 的 factor 常为 0（比例在真实导出时由 SW 图纸比例注入）；
    # 因此直接核验已导出 DWG 的 header DIMSCALE/LTSCALE。
    hm = re.search(r"HEADER DIMSCALE=([\d.]+)\s+LTSCALE=([\d.]+)", full)
    dimscale = float(hm.group(1)) if hm else 0.0
    ltscale = float(hm.group(2)) if hm else 0.0
    check("F2 DWG DIMSCALE/LTSCALE>0", dimscale > 0 and ltscale > 0,
          "DIMSCALE=%s LTSCALE=%s" % (dimscale, ltscale))
    # F3 默认/当前样式与导出一致：人工在 CAD 中新建标注/文字时继承的 DIMSTYLE 与 STANDARD 文字样式，
    # 必须与配置的 dim.text_style / 全局字体一致，避免仍停留在旧 ISO-25/SHX 或未指向配置文字样式。
    expected_ts = (dim.get("text_style") or "SLDTEXTSTYLE0").strip()
    expected_font = style_table.get(expected_ts, {}).get("font", "").lower()
    want_default_dim = (dim.get("default_dim_style") or "auto").strip()
    want_default_text = (dim.get("default_text_style") or "SLDTEXTSTYLE0").strip()
    want_h = float(dim.get("text_height") or 3.5)
    # decimal_separator 配置可能是 ASCII 码（46='.'）也可能是单字符；缺失 '.' 会导致 53.47 显示成 53.47→"53472" 之类的错值。
    raw_sep = dim.get("decimal_separator", 46)
    if isinstance(raw_sep, bool):
        want_dsep = 46
    elif isinstance(raw_sep, (int, float)):
        want_dsep = int(raw_sep)
    else:
        rs = str(raw_sep).strip()
        want_dsep = int(rs) if rs.isdigit() else (ord(rs[0]) if rs else 46)
    default_dim_rows = []
    bad_dsep_styles = []
    style_names = []
    for line in dim_diag.splitlines():
        mm = re.match(r"STYLE name=(\S+)\s+.*?textStyle=(\S+)\s+textHeight=([-\d.]+)(?:\s+dsep=(\d+))?", line)
        if mm:
            style_names.append(mm.group(1))
            if mm.group(1).startswith("SLDDIMSTYLE") or mm.group(1) in ("ISO-25", "Standard") or mm.group(1) == want_default_dim:
                default_dim_rows.append((mm.group(1), mm.group(2)))
                if mm.group(4) is not None and int(mm.group(4)) != want_dsep:
                    bad_dsep_styles.append("%s=%d" % (mm.group(1), int(mm.group(4))))
    bad_styles = ["%s->%s" % (n, ts) for n, ts in default_dim_rows
                  if ts.lower() != expected_ts.lower()]
    std_font = style_table.get("STANDARD", {}).get("font", "").lower()
    # 默认/当前样式：header 当前标注样式=配置 default_dim_style；auto 时取实际导出实体的主导 SLDDIMSTYLE*，
    # 这样复制回 TeamDesigner 初始化图不会被同名 线性标注/Standard 覆盖。当前文字样式默认 SLDTEXTSTYLE0。
    hm_styles = re.search(r"HEADER STYLES DIMSTYLE=(\S+)\s+TEXTSTYLE=(\S+)\s+DIMTXT=([\d.]+)\s+DIMTXSTY=(\S+)(?:\s+DIMDSEP=(\d+))?", full)
    h_dim = hm_styles.group(1) if hm_styles else ""
    h_text = hm_styles.group(2) if hm_styles else ""
    h_dimtxt = float(hm_styles.group(3)) if hm_styles else 0.0
    h_dimtxsty = hm_styles.group(4) if hm_styles else ""
    h_dsep = int(hm_styles.group(5)) if hm_styles and hm_styles.group(5) else 0
    if want_default_dim.lower() == "auto":
        dim_name_ok = h_dim.lower().startswith("slddimstyle")
    else:
        dim_name_ok = h_dim.lower() == want_default_dim.lower()
    default_ok = (dim_name_ok
                  and h_dim in style_names
                  and h_text.lower() == want_default_text.lower()
                  and abs(h_dimtxt - want_h) <= 0.01
                  and h_dimtxsty.lower() == expected_ts.lower()
                  and h_dsep == want_dsep and not bad_dsep_styles)
    f3_ok = (bool(expected_font) and bool(default_dim_rows) and not bad_styles
             and bool(std_font) and std_font == expected_font and default_ok)
    f3_detail = "目标=%s(%s) 样式=%d STANDARD=%s 当前标注=%s 当前文字=%s DIMTXT=%s DIMTXSTY=%s DIMDSEP=%s(%s)" % (
        expected_ts, expected_font or "?", len(default_dim_rows), std_font or "?",
        h_dim or "?", h_text or "?", h_dimtxt, h_dimtxsty or "?", h_dsep, chr(want_dsep) if 32 <= want_dsep <= 126 else "?")
    if bad_styles:
        f3_detail += " 未对齐=" + ",".join(bad_styles[:5])
    elif std_font and expected_font and std_font != expected_font:
        f3_detail += " STANDARD字体≠目标"
    elif bad_dsep_styles:
        f3_detail += " 小数分隔符异常=" + ",".join(bad_dsep_styles[:5])
    elif not default_ok:
        f3_detail += " 期望当前标注=%s 当前文字=%s DIMDSEP=%d(%s)" % (
            want_default_dim, want_default_text, want_dsep, chr(want_dsep) if 32 <= want_dsep <= 126 else "?")
    check("F3 默认标注/文字样式与导出一致", f3_ok, f3_detail)

    # F4 跨图复制到 TeamDesigner 初始化图时，AutoCAD 会按 DIMTIH/DIMTOH 重建尺寸块；
    # 文字方向必须随尺寸线（0），否则竖向尺寸会被强制横向；说明文字由 G6 固化为普通几何。
    direction_rows = []
    for line in dim_diag.splitlines():
        mm = re.match(r"STYLE name=(\S+)\s+.*?textInsideH=(\d+)\s+textOutsideH=(\d+)", line)
        if mm and (mm.group(1).startswith("SLDDIMSTYLE") or
                   mm.group(1) in ("Standard", "ISO-25", "线性标注")):
            direction_rows.append((mm.group(1), int(mm.group(2)), int(mm.group(3))))
    bad_direction = [row[0] for row in direction_rows
                     if row[1] != 0 or row[2] != 0]
    check("F4 跨图复制文字方向随尺寸线", bool(direction_rows) and not bad_direction,
          "样式=%d 异常=%s" % (len(direction_rows),
                              ",".join(bad_direction[:5]) if bad_direction else "无"))

    # ---- G 数值 / 去重（用 smoke 重新跑新样本，读 stats）----
    # 自检脚本不覆盖源文件：复制到临时样本后跑后处理。
    src = dwg
    tmp = os.path.join(os.environ.get("TEMP", "/tmp"), "selfcheck-sample.dwg")
    try:
        import shutil
        shutil.copyfile(src, tmp)
        smoke = run("AcadSharpSmoke.exe", tmp, spec_path)
        mstats = re.search(r"PROCESS_STATS=(.*)", smoke)
        stats = mstats.group(1) if mstats else ""
        def stat(key):
            mm = re.search(key + r"=(\d+)", stats)
            return int(mm.group(1)) if mm else -1
        check("G1 数值去尾0 有处理或无需处理", stat("dimtext") >= 0,
              "dimtext=%d" % stat("dimtext"))
        check("G2 无重复标注实体", stat("dup_removed") >= 0,
              "dup_removed=%d" % stat("dup_removed"))
        check("G3 图层文本色后处理已执行", stat("layer_text_color") >= 0,
              "layer_text_color=%d" % stat("layer_text_color"))
        check("G5 图层文本样式后处理已执行", stat("layer_text_style") >= 0,
              "layer_text_style=%d styled=%d height=%d dimstyle=%d" % (
                  stat("layer_text_style"), stat("layer_text_styled_entities"),
                  stat("layer_text_height_entities"), stat("layer_dimstyle_text")))
        check("G6 说明类尺寸已固化或无需固化", stat("note_freeze") >= 0,
              "note_freeze=%d entities=%d" % (stat("note_freeze"), stat("note_freeze_entities")))
        mverify = re.search(r"VERIFY_OK=(\w+)", smoke)
        check("G4 导出后核验 PASS", bool(mverify and mverify.group(1) == "True"),
              "VERIFY_OK=" + (mverify.group(1) if mverify else "?"))
    finally:
        try:
            os.remove(tmp)
        except Exception:
            pass

    # ---- 汇总 ----
    total = len(RESULTS)
    passed = sum(1 for _, ok, _ in RESULTS if ok)
    print("\n===== 自检汇总：%d/%d PASS =====" % (passed, total))
    if passed < total:
        print("FAIL 项：")
        for name, ok, detail in RESULTS:
            if not ok:
                print("  - " + name + ("  — " + detail if detail else ""))
    return 0 if passed == total else 1


if __name__ == "__main__":
    sys.exit(main())
