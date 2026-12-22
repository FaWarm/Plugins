"""纯 win32com 读 CAD 已打开文档的标注图层，绕开 controller 弹窗清理线程。"""
import collections
import json
import os
import pythoncom
import win32com.client

OUT = r"D:\AI\MCP\CADCtrl-MCP\output"
pythoncom.CoInitialize()
r = {"ok": False}
try:
    app = win32com.client.GetActiveObject("AutoCAD.Application.24")
    r["connected"] = True
    docs = app.Documents
    r["doc_count"] = docs.Count
    doc = app.ActiveDocument
    r["doc"] = doc.Name
    ms = doc.ModelSpace
    r["ms_count"] = ms.Count

    # 用 SelectionSet 按类型过滤，避免遍历全部
    try:
        ss = doc.SelectionSets.Add("LayerCheck")
    except Exception:
        doc.SelectionSets.Item("LayerCheck").Delete()
        ss = doc.SelectionSets.Add("LayerCheck")

    acAll = 5
    result = {}
    # AutoCAD AcDbDimension 的 DXF 类型名
    filter_types = {
        "DIMENSION": 0,
    }
    # Select(acSelectionSetAll, , , filtertype, filterdata)
    ss.Select(acAll, None, None, 0, "DIMENSION")
    r["dim_count"] = ss.Count
    dim_layers = collections.Counter()
    for i in range(ss.Count):
        e = ss.Item(i)
        dim_layers[str(e.Layer)] += 1
    r["dimension_layers"] = dim_layers.most_common(10)
    ss.Clear()

    # TOLERANCE / LEADER / MTEXT
    for typ in ["TOLERANCE", "LEADER", "MTEXT"]:
        try:
            ss.Select(acAll, None, None, 0, typ)
            c = collections.Counter()
            for i in range(ss.Count):
                c[str(ss.Item(i).Layer)] += 1
            result[typ] = {"count": ss.Count, "layers": c.most_common(8)}
            ss.Clear()
        except Exception as exc:
            result[typ] = {"error": str(exc)}
    r["others"] = result

    try:
        ss.Delete()
    except Exception:
        pass
    r["ok"] = True
except Exception as exc:
    r["error"] = repr(exc)

with open(os.path.join(OUT, "pure_com_read.json"), "w", encoding="utf-8") as fh:
    json.dump(r, fh, ensure_ascii=False, indent=2, default=str)
print(json.dumps(r, ensure_ascii=False, indent=2, default=str))
