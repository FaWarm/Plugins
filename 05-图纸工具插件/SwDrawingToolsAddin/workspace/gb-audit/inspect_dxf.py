# -*- coding: utf-8 -*-
import sys, json, collections
sys.stdout.reconfigure(encoding="utf-8")
import ezdxf

def dump(path):
    doc = ezdxf.readfile(path)
    out = {}
    out["file"] = path
    hdr = doc.header
    out["version"] = hdr.get("$ACADVER")
    out["insunits"] = hdr.get("$INSUNITS")
    out["measurement"] = hdr.get("$MEASUREMENT")
    out["ltscale"] = hdr.get("$LTSCALE")
    out["dimscale"] = hdr.get("$DIMSCALE")
    out["extmin"] = str(hdr.get("$EXTMIN"))
    out["extmax"] = str(hdr.get("$EXTMAX"))

    layers = []
    for l in doc.layers:
        lw = l.dxf.get("lineweight", -3)
        layers.append({
            "name": l.dxf.name,
            "color": l.dxf.get("color", 7),
            "linetype": l.dxf.get("linetype", "Continuous"),
            "lw_mm": round(lw / 100.0, 2) if isinstance(lw, int) and lw >= 0 else lw,
            "plot": l.dxf.get("plot", 1),
        })
    out["layers"] = layers

    lts = []
    for lt in doc.linetypes:
        lts.append({
            "name": lt.dxf.name,
            "desc": lt.dxf.get("description", ""),
            "pattern": [round(x, 3) for x in lt.pattern_tags.tags[:1]] if False else str(lt.pattern_tags),
        })
    out["linetypes"] = lts

    styles = []
    for s in doc.styles:
        styles.append({
            "name": s.dxf.name,
            "font": s.dxf.get("font", ""),
            "bigfont": s.dxf.get("bigfont", ""),
            "height": s.dxf.get("height", 0),
            "width": s.dxf.get("width", 1),
            "oblique": s.dxf.get("oblique", 0),
        })
    out["text_styles"] = styles

    dims = []
    for d in doc.dimstyles:
        keys = ["name", "dimtxt", "dimasz", "dimexo", "dimexe", "dimtad", "dimtih", "dimtoh",
                "dimdec", "dimzin", "dimdsep", "dimclrd", "dimclre", "dimclrt", "dimlunit",
                "dimtxsty", "dimgap", "dimscale", "dimlfac", "dimtsz", "dimblk", "dimdle", "dimtfill"]
        dims.append({k: str(d.dxf.get(k, "")) for k in keys})
    out["dimstyles"] = dims

    msp = doc.modelspace()
    by_type = collections.Counter()
    by_type_layer = collections.Counter()
    for e in msp:
        t = e.dxftype()
        by_type[t] += 1
        by_type_layer[(t, e.dxf.get("layer", "0"))] += 1
    out["modelspace_total"] = sum(by_type.values())
    out["modelspace_by_type"] = dict(by_type.most_common())
    out["modelspace_by_type_layer"] = [
        {"type": t, "layer": l, "count": c} for (t, l), c in sorted(by_type_layer.items(), key=lambda kv: (-kv[1], kv[0]))
    ]
    out["layouts"] = [l.name for l in doc.layouts]

    # text samples
    texts = []
    for e in msp:
        if e.dxftype() in ("TEXT", "MTEXT"):
            t = e.dxftype()
            if t == "TEXT":
                txt, h = e.dxf.get("text", ""), e.dxf.get("height", None)
            else:
                txt, h = e.plain_text(), e.dxf.get("char_height", None)
            texts.append({"type": t, "layer": e.dxf.layer, "style": e.dxf.get("style", ""),
                          "height": h, "text": txt[:120]})
    out["texts_count"] = len(texts)
    out["texts_sample"] = texts[:40]

    # blocks: names + counts
    blocks = []
    for b in doc.blocks:
        if b.name.startswith("*Model") or b.name.startswith("*Paper"):
            continue
        blocks.append({"name": b.name, "count": len(list(b)), "types": dict(collections.Counter(x.dxftype() for x in b))})
    out["blocks_count"] = len(blocks)
    out["blocks_sample"] = blocks[:60]
    return out

if __name__ == "__main__":
    res = [dump(p) for p in sys.argv[1:]]
    print(json.dumps(res, ensure_ascii=False, indent=1, default=str))
