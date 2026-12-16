"""Build SwDrawingTools add-in DWG style profile from LibreDWG-converted DXF."""
import datetime
import hashlib
import json
import os

import ezdxf

SRC = r"D:\09-功能测试（临时文件）\SW插件研究\04-CAD标注样式参考\CJ01013348滚珠丝杠副.dwg"
DXF = r"C:\Users\yujia\AppData\Local\Temp\libredwg\ref.dxf"
OUT = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\config\dwg-style-profile.json"

doc = ezdxf.readfile(DXF)
sha = hashlib.sha256(open(SRC, "rb").read()).hexdigest()

core = [
    "0", "01粗实线层", "02细实线层", "03粗虚线层", "04细虚线层", "05中心线层",
    "06粗心中线层", "07双电划线层", "08标注层", "10剖面线层", "11文本层",
    "外框层", "内框层", "Defpoints", "12 标题栏线",
]
by_name = {x.dxf.name: x for x in doc.layers}
layers = []
for name in core:
    layer = by_name.get(name)
    if layer is None:
        continue
    layers.append({"name": name, "color": int(layer.dxf.color), "linetype": layer.dxf.linetype})
for layer in doc.layers:
    name = layer.dxf.name
    if name in core:
        continue
    layers.append({"name": name, "color": int(layer.dxf.color), "linetype": layer.dxf.linetype})

linetypes = [{"name": x.dxf.name, "description": getattr(x.dxf, "description", "")} for x in doc.linetypes]
styles = []
for s in doc.styles:
    styles.append({
        "name": s.dxf.name,
        "font": getattr(s.dxf, "font", ""),
        "bigfont": getattr(s.dxf, "bigfont", ""),
        "height": float(getattr(s.dxf, "height", 0.0) or 0.0),
        "width": float(getattr(s.dxf, "width", 1.0) or 1.0),
    })
dimstyles = []
for s in doc.dimstyles:
    a = s.dxfattribs()
    keys = ["name", "dimscale", "dimtxt", "dimasz", "dimexo", "dimexe", "dimtad", "dimtih",
            "dimtoh", "dimdec", "dimtxsty", "dimgap", "dimcen", "dimlfac", "dimlunit",
            "dimclrd", "dimclre", "dimclrt"]
    dimstyles.append({k: a[k] for k in keys if k in a})

entity_specs = [
    ("几何体 [0]", "01粗实线层"), ("尺寸", "08标注层"), ("注释", "11文本层"),
    ("形位公差", "08标注层"), ("中心符号线", "05中心线层"), ("中心线", "05中心线层"),
    ("剖面线", "10剖面线层"), ("局部视图图标", "11文本层"), ("符号", "08标注层"),
    ("基准目标", "08标注层"), ("基准目标符号", "08标注层"), ("焊接符号", "08标注层"),
    ("装饰螺纹线", "02细实线层"), ("材料明细表", "11文本层"), ("块", "01粗实线层"),
    ("隐藏线", "03粗虚线层"), ("草图直线", "02细实线层"), ("局部视图边界", "02细实线层"),
    ("相切线", "02细实线层"), ("用户 - 虚线", "03粗虚线层"),
    ("用户 - 双点画线", "07双电划线层"), ("用户 - 中心线", "05中心线层"),
    ("多转折引线", "02细实线层"), ("销钉符号", "08标注层"), ("折断线", "02细实线层"),
    ("块实例", "01粗实线层"), ("表格注解", "11文本层"), ("孔表格原点", "08标注层"),
    ("焊缝", "08标注层"), ("边界框", "外框层"),
]
entities = [{"entity": e, "layer": l, "color": "BYLAYER", "linestyle": "BYLAYER"} for e, l in entity_specs]
fonts = [
    {"cad_font": "gbenor.shx", "windows_font": "宋体", "width": 0.96},
    {"cad_font": "gbeitc.shx", "windows_font": "仿宋", "width": 0.96},
    {"cad_font": "gbcbig.shx", "windows_font": "宋体", "width": 1.0},
    {"cad_font": "txt.shx", "windows_font": "SWTxt", "width": 0.96},
    {"cad_font": "simplex.shx", "windows_font": "SWSimp", "width": 0.97},
    {"cad_font": "romans.shx", "windows_font": "SWRomns", "width": 0.97},
    {"cad_font": "complex.shx", "windows_font": "SWComp", "width": 0.97},
    {"cad_font": "isoct.shx", "windows_font": "SWIsot1", "width": 0.97},
]

profile = {
    "name": "CJ01013348滚珠丝杠副-CAD标注样式参考",
    "source_file": SRC,
    "source_sha256": sha,
    "source_version": "AC1024",
    "extracted_at": datetime.datetime.now().isoformat(timespec="seconds"),
    "export": {"dwg_version": "swDxfFormat_R2010", "fonts": 0, "line_styles": 0,
               "use_mapping": True, "no_scale": False},
    "lines": {"Continuous": -2, "HIDDEN": 2, "CENTER": 7, "PHANTOM": 9},
    "layers": layers,
    "linetypes": linetypes,
    "styles": styles,
    "dimstyles": dimstyles,
    "entities": entities,
    "fonts": fonts,
    "notes": [
        "图层/颜色/线型来自参考 DWG 的表定义；实体映射按机械制图惯例归类。",
        "字体映射写入 drawfontmap 格式片段；导出时需在 SolidWorks 系统选项选择“仅 AutoCAD 标准”。",
    ],
}
os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as f:
    json.dump(profile, f, ensure_ascii=False, indent=2)
print("wrote", OUT, os.path.getsize(OUT), "sha", sha[:16])
print("layers", len(layers), "ltypes", len(linetypes), "styles", len(styles),
      "dimstyles", len(dimstyles), "entities", len(entities), "fonts", len(fonts))
