"""AutoCAD and LibreDWG conversion with isolated fallback input."""
import os
import time

from postprocess_geometry_layers import convert, find_tool


def _acad_retry(operation):
    # Retry only RPC_E_CALL_REJECTED while AutoCAD is busy.
    for attempt in range(61):
        try:
            return operation()
        except Exception as exc:
            if getattr(exc, "hresult", None) != -2147418111 or attempt == 60:
                raise
            time.sleep(0.25)


def convert_dxf_to_dwg_autocad(in_dxf, out_dwg):
    """用 AutoCAD COM 打开 DXF 并另存 DWG。

    LibreDWG 的 dxf2dwg 回转后 DIMENSION 缓存块不会重新生成，AutoCAD 打开时所有尺寸
    标注不可见（需逐实体 Update 才出现）；改用 AutoCAD 自身另存可保留全部尺寸与样式。
    """
    import pythoncom
    import win32com.client
    from win32com.client import dynamic

    if os.path.isfile(out_dwg):
        os.remove(out_dwg)
    pythoncom.CoInitialize()
    doc = None
    try:
        try:
            app = win32com.client.GetActiveObject("AutoCAD.Application.24")
        except Exception:
            try:
                app = win32com.client.GetActiveObject("AutoCAD.Application")
            except Exception:
                try:
                    app = win32com.client.Dispatch("AutoCAD.Application.24")
                except Exception:
                    app = win32com.client.Dispatch("AutoCAD.Application")
        doc = _acad_retry(lambda: app.Documents.Open(os.path.abspath(in_dxf), False))
        time.sleep(0.3)
        # Defaults for new objects only. Never change existing dimensions.
        _acad_retry(lambda: doc.SetVariable("CECOLOR", "BYLAYER"))
        if _acad_retry(lambda: any(layer.Name == "08标注层" for layer in doc.Layers)):
            _acad_retry(lambda: doc.SetVariable("DIMLAYER", "08标注层"))
        _acad_retry(lambda: doc.SaveAs(os.path.abspath(out_dwg)))
        try:
            _acad_retry(lambda: doc.Close(False))
            doc = None
        except Exception:
            pass
    finally:
        if doc is not None:
            try:
                doc.Close(False)
            except Exception:
                pass
        pythoncom.CoUninitialize()
    if not os.path.isfile(out_dwg) or os.path.getsize(out_dwg) == 0:
        raise RuntimeError("AutoCAD SaveAs 未生成有效 DWG")


def patch_libredwg_dimstyle_colors(doc, stats):
    """LibreDWG dxf2dwg 回退路径的颜色兼容补丁。

    LibreDWG 会把 DIMSTYLE 里 ByLayer(256) 的 dimclrd/dimclre/dimclrt 位编码写坏，
    AutoCAD 打开后这些值变成 ACI 18（近黑）：引线（LEADER）实时按 DIMCLRD 绘制直接变黑，
    尺寸重生成后尺寸线也会变黑。回退 LibreDWG 前把 ByLayer/ByBlock 颜色落成 08标注层
    的显式绿色 ACI 3（文字色 ACI 2 保持黄），保证无 AutoCAD 环境导出外观一致。
    """
    changed = 0
    for st in doc.dimstyles:
        for attr in ("dimclrd", "dimclre", "dimclrt"):
            try:
                v = st.dxf.get(attr)
            except Exception:
                v = None
            if v in (0, 256):
                st.dxf.set(attr, 3)
                changed += 1
    # 头部 $DIMCLR* 同样会被 LibreDWG 写成坏值（AutoCAD 读成 ACI 18），一并落成显式色
    for var in ("$DIMCLRD", "$DIMCLRE", "$DIMCLRT"):
        try:
            v = doc.header.get(var)
        except Exception:
            v = None
        if v in (0, 256):
            doc.header[var] = 3
            changed += 1
    stats["libredwg_color_patch"] = int(stats.get("libredwg_color_patch") or 0) + changed
    return changed


def convert_dxf_to_dwg(in_dxf, out_dwg, fallback_prepare=None):
    """优先 AutoCAD COM；显式要求或 AutoCAD 不可用时回退 LibreDWG dxf2dwg。"""
    mode = (os.environ.get("SW_POLISH_DWG_CONVERTER") or "autocad").strip().lower()
    if mode != "libredwg":
        try:
            convert_dxf_to_dwg_autocad(in_dxf, out_dwg)
            return "autocad"
        except Exception as exc:
            print("AutoCAD 转 DWG 失败，回退 LibreDWG（尺寸标注可能需 AutoCAD 重新生成）: %s" % exc)
    if fallback_prepare is not None:
        # Never convert the original DXF if the color patch failed.
        in_dxf = fallback_prepare()
    convert(in_dxf, out_dwg, find_tool("dxf2dwg"))
    return "libredwg"


