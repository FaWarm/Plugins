# -*- coding: utf-8 -*-
"""综合诊断：图层颜色/标注样式颜色/实体颜色分布/公差框/比例变量。"""
import sys
import collections
import subprocess
import os
import ezdxf

LIBREDWG = r"C:\Users\yujia\AppData\Local\Temp\libredwg\dwg2dxf.exe"
WORK = r"C:\Users\yujia\AppData\Local\Temp\tolwork\diag"
os.makedirs(WORK, exist_ok=True)

DWGS = {
    "source": r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座.dwg",
    "polished": r"C:\Users\yujia\AppData\Local\Temp\tolwork\final-new.dwg",
}


def to_dxf(dwg, out):
    r = subprocess.run([LIBREDWG, "-y", "-o", out, dwg],
                       capture_output=True, text=True)
    if r.returncode != 0 or not os.path.exists(out):
        print("  convert FAIL", r.returncode, r.stderr[:200])
        return False
    return True


def report(tag, path):
    print("\n" + "=" * 70)
    print("DOC:", tag, path)
    try:
        d = ezdxf.readfile(path)
    except Exception as e:
        print("  read FAIL", e)
        return
    msp = d.modelspace()

    print("\n[header scale vars]")
    for k in ("$DIMSCALE", "$DIMTXT", "$DIMASZ", "$DIMCLRT", "$DIMDSEP",
              "$LTSCALE", "$CELTSCALE", "$PSLTSCALE", "$INSUNITS", "$DIMSTYLE",
              "$TEXTSIZE", "$TEXTSTYLE"):
        print("  %-14s %s" % (k, d.header.get(k)))

    print("\n[layers key]")
    for name in ("01粗实线层", "08标注层", "09参考引线层", "11文本层",
                 "内框层", "外框层"):
        try:
            l = d.layers.get(name).dxf
            print("  %-12s color=%-4s lt=%-12s lw=%s" %
                  (name, l.color, l.linetype, l.lineweight))
        except Exception:
            print("  %-12s MISSING" % name)

    print("\n[dimstyles color/scale]")
    for ds in d.dimstyles:
        a = ds.dxf
        n = a.name
        if not (n.startswith("SLDDIMSTYLE") or n in
                ("Standard", "线性标注", "ISO-25", "AM_GB", "副本 AM_GB")):
            continue
        print("  %-16s ds=%-5s txt=%-6s clrt=%-5s clrd=%-5s clre=%-5s txsty=%s" %
              (n, a.get("dimscale"), a.get("dimtxt"), a.get("dimclrt"),
               a.get("dimclrd"), a.get("dimclre"), a.get("dimtxsty")))

    print("\n[entity color distribution by layer]")
    # layer -> Counter of color codes
    bylayer = collections.defaultdict(collections.Counter)
    for e in msp:
        if e.dxftype() in ("LINE", "LWPOLYLINE", "CIRCLE", "ARC", "TEXT",
                           "MTEXT", "INSERT", "DIMENSION", "LEADER", "HATCH",
                           "TOLERANCE", "SOLID", "POINT", "ELLIPSE", "SPLINE"):
            bylayer[e.dxf.layer][e.dxf.get("color", 256)] += 1
    for layer in sorted(bylayer, key=lambda x: -sum(bylayer[x].values()))[:14]:
        c = bylayer[layer]
        print("  %-14s total=%-5d colors=%s" %
              (layer, sum(c.values()), dict(c.most_common(6))))

    print("\n[dimension entities]")
    dims = list(msp.query("DIMENSION"))
    print("  count=", len(dims))
    for e in dims[:8]:
        print("   ", e.dxf.handle, "layer", e.dxf.layer, "style", e.dxf.get("dimstyle"),
              "color", e.dxf.get("color"), "text", repr(e.dxf.get("text")))

    print("\n[tolerance / static frames]")
    tols = list(msp.query("TOLERANCE"))
    fixes = [b for b in d.blocks if b.name.startswith("SW_GTOL_FIX_")]
    print("  native TOLERANCE=", len(tols), " SW_GTOL_FIX blocks=", len(fixes))
    for b in fixes[:3]:
        lines = [e for e in b if e.dxftype() == "LINE"]
        xs = set()
        ys = set()
        for ln in lines:
            xs.add(round(ln.dxf.start.x, 2)); xs.add(round(ln.dxf.end.x, 2))
            ys.add(round(ln.dxf.start.y, 2)); ys.add(round(ln.dxf.end.y, 2))
        print("   ", b.name, "lines", len(lines), "x", sorted(xs)[:8], "y", sorted(ys)[:6])
        texts = [(e.dxf.get("text"), e.dxf.get("height"))
                 for e in b if e.dxftype() in ("TEXT", "MTEXT")]
        print("       texts", texts[:6])
    ins = [e for e in msp.query("INSERT") if e.dxf.name.startswith("SW_GTOL_FIX_")]
    print("  SW_GTOL_FIX inserts=", len(ins))
    for e in ins[:3]:
        print("   ", e.dxf.handle, "at", tuple(round(v, 2) for v in e.dxf.insert),
              "layer", e.dxf.layer, "color", e.dxf.get("color"))


if __name__ == "__main__":
    for tag, dwg in DWGS.items():
        out = os.path.join(WORK, tag + ".dxf")
        if not os.path.exists(dwg):
            print("skip missing", dwg)
            continue
        if to_dxf(dwg, out):
            report(tag, out)
