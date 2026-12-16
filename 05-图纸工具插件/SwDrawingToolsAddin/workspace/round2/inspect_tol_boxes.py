import ezdxf

p = r"C:\Users\yujia\AppData\Local\Temp\tolwork\latest.dxf"
d = ezdxf.readfile(p)
msp = d.modelspace()
tols = list(msp.query("TOLERANCE"))
print("DXF", d.dxfversion, "TOL", len(tols))

for i, e in enumerate(tols):
    print("\nTOL", i, "handle", e.dxf.handle, "layer", e.dxf.layer,
          "style", e.dxf.get("dimstyle"))
    print(" attrs", e.dxf.all_existing_dxf_attribs())
    print(" xdata keys", list(e.xdata.keys()) if e.xdata else [])
    if e.xdata:
        for app, data in e.xdata.items():
            print("  app", app, "tags", [(t.code, t.value) for t in data][:100])

print("\nGTOL inserts:")
for e in msp.query("INSERT"):
    name = (e.dxf.get("name") or "").upper()
    if "GTOL" in name:
        print(" ", e.dxf.handle, name, "at",
              tuple(round(v, 3) for v in e.dxf.insert),
              "layer", e.dxf.layer,
              "attrs", e.dxf.all_existing_dxf_attribs())

print("\nGTOL blocks:")
for b in d.blocks:
    name = b.name.upper()
    if "GTOL" not in name:
        continue
    print(" BLOCK", b.name, "base",
          tuple(round(v, 3) for v in b.block.dxf.base_point))
    for e in b:
        etype = e.dxftype()
        if etype in ("LINE", "CIRCLE", "ARC"):
            pts = []
            for attr in ("start", "end", "center"):
                if not e.dxf.hasattr(attr):
                    continue
                v = e.dxf.get(attr)
                if v is not None:
                    pts.append((attr, tuple(round(x, 3) for x in v)))
            print("  ", etype, e.dxf.handle, "layer", e.dxf.layer,
                  "color", e.dxf.get("color"), "lt", e.dxf.get("linetype"), pts)
        elif etype == "LWPOLYLINE":
            pts = [tuple(round(x, 3) for x in q) for q in e.get_points("xy")]
            print("  ", etype, e.dxf.handle, "layer", e.dxf.layer,
                  "color", e.dxf.get("color"), "lt", e.dxf.get("linetype"), pts)
        elif etype in ("TEXT", "MTEXT", "INSERT"):
            ins = e.dxf.get("insert") if e.dxf.hasattr("insert") else None
            text = ""
            if e.dxf.hasattr("text"):
                text = e.dxf.get("text") or ""
            height = None
            for attr in ("height", "char_height"):
                if e.dxf.hasattr(attr):
                    height = e.dxf.get(attr)
                    break
            print("  ", etype, e.dxf.handle, "layer", e.dxf.layer,
                  "color", e.dxf.get("color") if e.dxf.hasattr("color") else None,
                  "pos", tuple(round(x, 3) for x in ins) if ins else "-",
                  "name", e.dxf.get("name") if etype == "INSERT" else "",
                  "text", repr(text[:80]),
                  "height", height)
        else:
            print("  ", etype, e.dxf.handle, "layer", e.dxf.layer)
