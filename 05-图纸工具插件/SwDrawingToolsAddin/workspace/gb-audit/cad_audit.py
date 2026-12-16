# -*- coding: utf-8 -*-
"""用本机 AutoCAD 打开一键导出的 DWG，只读核验图层/文字样式/标注/实体，并 GDI 截图。"""
import collections
import json
import os
import sys
import time

sys.stdout.reconfigure(encoding="utf-8")
PROJECT_DIR = r"D:\AI\MCP\CADCtrl-MCP"
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)

from cadctrl.controller import CADController
from cadctrl.logging_setup import setup_logging

setup_logging()

DWG = r"C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座_20261216-125231.dwg"
OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\gb-audit"
os.makedirs(OUT, exist_ok=True)

controller = CADController()
ex = controller.executor


def num(v):
    try:
        return float(v)
    except Exception:
        return v


def run_connect():
    r = {"ok": False}
    if not controller.start_cad():
        r["error"] = "start failed: " + str(controller.last_connect_error)
        return r
    if not controller.open_drawing(DWG, read_only=True):
        r["error"] = "open failed: " + str(controller.last_error)
        return r
    doc = controller.doc
    r["doc_name"] = str(controller._safe_attr(doc, "Name", ""))
    r["full_name"] = str(controller._safe_attr(doc, "FullName", ""))
    r["app_version"] = str(controller._safe_attr(controller.app, "Version", ""))
    # 系统变量
    sv = {}
    for k in ["ACADVER", "DWGCODEPAGE", "INSUNITS", "MEASUREMENT", "LTSCALE", "PSLTSCALE",
              "DIMSCALE", "TEXTSTYLE", "CLAYER", "LWDISPLAY", "FONTALT", "PROXYGRAPHICS"]:
        try:
            sv[k] = controller.get_system_variable(k)
        except Exception as exc:
            sv[k] = "ERR:" + str(exc)
    r["sysvars"] = sv

    # 图层
    layers = []
    try:
        for i in range(doc.Layers.Count):
            l = doc.Layers.Item(i)
            lw = controller._safe_attr(l, "Lineweight", None)
            layers.append({
                "name": str(l.Name),
                "color": l.Color,
                "linetype": str(controller._safe_attr(l, "Linetype", "")),
                "lineweight_mm": (round(lw / 100.0, 2) if isinstance(lw, (int, float)) and lw >= 0 else lw),
                "plottable": bool(controller._safe_attr(l, "Plottable", True)),
                "frozen": bool(controller._safe_attr(l, "Freeze", False)),
                "description": str(controller._safe_attr(l, "Description", ""))[:60],
            })
    except Exception as exc:
        r["layers_error"] = str(exc)
    r["layers"] = layers

    # 文字样式
    styles = []
    try:
        for i in range(doc.TextStyles.Count):
            s = doc.TextStyles.Item(i)
            styles.append({
                "name": str(s.Name),
                "font": str(controller._safe_attr(s, "fontFile", "")),
                "bigfont": str(controller._safe_attr(s, "bigFontFile", "")),
                "height": controller._safe_attr(s, "Height", None),
                "width": controller._safe_attr(s, "Width", None),
                "oblique": controller._safe_attr(s, "ObliqueAngle", None),
            })
    except Exception as exc:
        r["textstyles_error"] = str(exc)
    r["text_styles"] = styles

    # 标注样式名称
    dimstyles = []
    try:
        for i in range(doc.DimStyles.Count):
            dimstyles.append(str(doc.DimStyles.Item(i).Name))
    except Exception as exc:
        r["dimstyles_error"] = str(exc)
    r["dimstyles"] = dimstyles

    # 实体计数：各类型 × 图层
    types = ["DIMENSION", "TEXT", "MTEXT", "TOLERANCE", "LEADER", "INSERT", "LINE", "CIRCLE",
             "ARC", "LWPOLYLINE", "POLYLINE", "SPLINE", "ELLIPSE", "HATCH", "SOLID", "POINT",
             "ACAD_PROXY_ENTITY", "3DFACE", "ATTRIB", "ATTDEF", "ACAD_TABLE", "MLEADER"]
    counts = {}
    try:
        if doc.SelectionSets.Count:
            for i in range(doc.SelectionSets.Count - 1, -1, -1):
                try:
                    doc.SelectionSets.Item(i).Delete()
                except Exception:
                    pass
    except Exception:
        pass
    for typ in types:
        try:
            ss = doc.SelectionSets.Add("GBAUDIT_%s" % typ)
            ss.Select(5, None, None, 0, typ)  # acSelectionSetAll
            bylayer = collections.Counter()
            for i in range(ss.Count):
                try:
                    bylayer[str(ss.Item(i).Layer)] += 1
                except Exception:
                    bylayer["<err>"] += 1
            counts[typ] = {"total": ss.Count, "layers": dict(bylayer.most_common())}
            ss.Delete()
        except Exception as exc:
            counts[typ] = {"error": str(exc)[:120]}
    r["entity_counts"] = counts

    # 抽取 DIMENSION 的文字与所在图层（只读 DIMENSION 属性，数量 270 可接受）
    try:
        dims = []
        ss = doc.SelectionSets.Add("GBAUDIT_DIMTEXT")
        ss.Select(5, None, None, 0, "DIMENSION")
        for i in range(ss.Count):
            e = ss.Item(i)
            try:
                dims.append({
                    "layer": str(e.Layer),
                    "measurement": num(controller._safe_attr(e, "Measurement", None)),
                    "text_override": str(controller._safe_attr(e, "TextOverride", ""))[:40],
                    "style": str(controller._safe_attr(e, "StyleName", "")),
                    "color": controller._safe_attr(e, "Color", None),
                })
            except Exception:
                pass
        ss.Delete()
        r["dims_sample"] = dims[:15]
        r["dims_count"] = len(dims)
        m = collections.Counter()
        for d in dims:
            m[round(float(d["measurement"]), 2) if isinstance(d["measurement"], (int, float)) else str(d["measurement"])] += 1
        r["dims_measurements_top"] = m.most_common(12)
    except Exception as exc:
        r["dims_error"] = str(exc)[:200]

    # 抽模型空间 MTEXT/TEXT 内容（读 15 条）
    try:
        texts = []
        ss = doc.SelectionSets.Add("GBAUDIT_TEXT")
        ss.Select(5, None, None, 0, "MTEXT")
        for i in range(min(ss.Count, 12)):
            e = ss.Item(i)
            texts.append({"type": "MTEXT", "layer": str(e.Layer),
                          "text": str(controller._safe_attr(e, "TextString", ""))[:80],
                          "height": controller._safe_attr(e, "Height", None)})
        ss.Delete()
        r["mtext_sample"] = texts
    except Exception as exc:
        r["mtext_error"] = str(exc)[:200]

    try:
        ext = {}
        for k in ["EXTMIN", "EXTMAX"]:
            v = controller.get_system_variable(k)
            ext[k] = [num(v[0]), num(v[1])]
        r["extents"] = ext
    except Exception as exc:
        r["extents_error"] = str(exc)[:120]

    try:
        controller.zoom_extents()
    except Exception as exc:
        r["zoom_error"] = str(exc)[:120]
    r["ok"] = True
    return r


result = ex.submit(run_connect)
with open(os.path.join(OUT, "cad_result.json"), "w", encoding="utf-8") as fh:
    json.dump(result, fh, ensure_ascii=False, indent=1, default=str)
print(json.dumps(result, ensure_ascii=False, indent=1, default=str)[:6000])
