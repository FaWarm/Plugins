# -*- coding: utf-8 -*-
import io

LOG = r"D:/09-功能测试（临时文件）/SW插件研究/.workbuddy/memory/2026-12-19.md"
EXP = r"D:/AI/00-经验总结/20261219-SW插件默认样式按Python版配置.md"
IDX = r"D:/AI/00-经验总结/2026-12.md"

exp = '''# SW 插件默认样式按 Python 版配置（模板样式/当前样式/$DIM 变量对齐）

- 日期：2026-12-19 17:04
- 项目/环境：SW 插件研究 / `05-图纸工具插件/SwDrawingToolsAddin`（.NET Framework 4.8 x64 WPF，SolidWorks 2022 SP0，ACadSharp 3.8.67）
- 标签：#SolidWorks #DWG #ACadSharp #DIMSTYLE #TEXTSTYLE #默认样式 #Python移植 #去Python化
- 关联文件：`Services/AcadSharpDwgProcessor.cs`、`Services/DwgProfileService.cs`、`Views/DwgMappingWindow.xaml(.cs)`、`config/dwg-style-profile*.json`、`tools/selfcheck.py`、`Tests/FrameDiag.cs`、`workspace/verify-default-style-config/`

## 背景

上一轮把「人工标注默认样式」做成可编辑配置，但默认值仍是 `auto/auto`（自动取主导 SLDDIMSTYLE* + STANDARD 字体同步），且 C# 版缺少 Python 版的模板样式补建/全属性写入/$DIM 变量同步/SW 标注样式归一。用户要求按之前 Python 版本的样式和默认样式设置当前版本的默认样式配置。

## 根因·关键结论（Python 版实际行为）

参考 `tools/polish_dwg.py` 与 Python 时代导出样本 `workspace/p2-batch/out/BatchSame.dwg`：
- `apply_template_styles`：模板文字样式（12 个）同名更新、缺失补建，ttf 模式强制 `Standard/仿宋/TemplText` 字体=`text.font_file`、大字体清空；模板标注样式（17 个，含 `线性标注/直径标注/.../ISO-25/Standard`）同名更新、缺失补建，`dimscale=图纸比例`、`dimtxt=dim.text_height(3.5)`、`dimclrd/re=256`、`dimclrt=text_color(2)`、`dimtxsty` 解析；补建箭头块 `_Open30/_Oblique`。
- `apply_drawing_scale_vars`：header 当前样式 `$DIMSTYLE=模板 default_dim_style(线性标注)`、`$TEXTSTYLE=模板 default_text_style(Standard)`；全部 dimstyle 的 dimtxsty 统一到 `dim.text_style(SLDTEXTSTYLE0)`（dim_txsty_aligned）；`sync_current_dim_vars` 把 线性标注 的全部参数同步到 header `$DIM*`（72 项，含 DIMTXT=3.5、DIMSCALE=5、DIMASZ=3、DIMGAP=1、DIMEXO=0.0625、DIMEXE=2、DIMTXSTY=SLDTEXTSTYLE0、DIMCLRT=2 等）。
- `sync_dimstyles_to_sheet_scale`：把 SW 原生 `SLDDIMSTYLE*`（跳过 `_LDR`）的外观字段统一到模板默认标注样式，保留测量语义字段（dimlfac/dimtol/dimlim/dimtp/dimtm/dimtdec/dimtolj/dimalt*/dimpost/dimapost/dimaunit/dimarcsym）。
- Python 参考输出 header：`CurrentDimensionStyleName=线性标注`、`CurrentTextStyleName=STANDARD`；模板标注样式全部存在且 txtsty=SLDTEXTSTYLE0。

## 做法（C# 对齐）

1. `ApplyTemplateTextStyles`：缺失样式用 `new TextStyle(name)` + `doc.TextStyles.Add` 补建；新增 ttf 强制字体（Standard/仿宋/TemplText → `text.font_file`，大字体清空）；stats `template_textstyles_created/template_text_forced`。
2. `ApplyTemplateDimStyles`：缺失样式用 `new DimensionStyle(name)` + `doc.DimensionStyles.Add` 补建；`ApplyTemplateDimFields` 逐项映射 DXF 键到 ACadSharp 属性（含枚举/颜色/线宽/公差/块引用）；按 `sync_dimscale_to_sheet` 写 `ScaleFactor=scale`、`TextHeight=dim.text_height`；颜色按 `color_mode` 覆盖；新增 `EnsureTemplateArrowBlocks` 按模板 Line 几何补建箭头块；`SetDimBlock` 缺失块清空引用；日志 `templatedims/templatedims_created`。
3. `ApplyDrawingScaleVars`：在当前样式指向模板默认样式后，新增全量 dimstyle 文字样式对齐（`dim_txsty_aligned`）与 `SyncCurrentDimVars`（反射复制 DimensionStyle 同名/加 `Dimension` 前缀属性到 CadHeader；Style→DimensionTextStyleName；*Block→DimensionBlockName*；`dim_vars_synced/dim_vars_style`）。
4. 新增 `SyncDimStylesToSheetScale`：反射复制 线性标注 外观属性到 `SLDDIMSTYLE*`（跳过语义字段与 `_LDR`，ScaleFactor=scale），`dimstyle_normalized/dimstyle_normalize_style`。
5. Process 顺序对齐 Python：`ApplyTemplateTextStyles` → `ApplyTemplateDimStyles` → `ApplyDrawingScaleVars`（含对齐与 $DIM 同步）→ `SyncDimStylesToSheetScale` → `ApplyDefaultAnnotationStyles` → `ApplyLayerTextStyles`。
6. 默认配置值改为 Python 版：`default_dim_style="线性标注"`、`default_text_style="Standard"`（`BuildPolishJson` dimDefaults、两份默认配置 JSON、UI 回退值同步；`auto` 仍可用）；旧配置缺键时回退模板默认样式，保证与 Python 一致。
7. 自检：`FrameDiag` 输出 `HEADER STYLES DIMSTYLE/TEXTSTYLE/DIMTXT/DIMTXSTY`；`selfcheck.py` F3 扩展校验当前标注样式=配置 default_dim_style（且存在样式表）、当前文字样式=default_text_style、DIMTXT、DIMTXSTY。

## 验证

- 变体/往返：对原始 SW 导出副本跑 `PolishSpecDiag`：stats `template_textstyles=12 created=11 forced=3; templatedims=17 created=15; dim_txsty_aligned=17; dim_vars_synced=72 style=线性标注; dimstyle_normalized=35 style=线性标注`；输出与 Python 参考一致：header `线性标注/STANDARD`、DIMTXT=3.5/DIMSCALE=5/DIMTXSTY=SLDTEXTSTYLE0；17 个模板标注样式齐全、21 个文字样式、STANDARD=`hyswlongfangsong.ttf`。
- 真实导出：DLL 392,192 B sha256 `b2b3778a96c978015d1570f6c5187252ea8309dfd4bc33e086456af8537df724`（版本副本 `SwDrawingToolsAddin.20261219-1720.dll`，stamp `20261219-1720`）；SW PID 57928 17:01:16 `ConnectToSW done`；原图新副本 `CJ03000218滑座-Python默认样式测试.SLDDRW` 完整 PaneLive 导出 RC=0（Passed，19.0s）：DWG 391,651 B、3098 实体、DETAIL-I 84 / II 60、52 个标注样式（35 SLDDIMSTYLE+17 模板）、21 文字样式；日志 stats 同上且 `default_dimstyle=线性标注;default_text_style=STANDARD;cfg_default_dim=线性标注;cfg_default_text=Standard`；`selfcheck` **25/25 PASS**（F3 当前标注=线性标注 当前文字=STANDARD DIMTXT=3.5 DIMTXSTY=SLDTEXTSTYLE0）；CoreSmoke/PaneSmoke OK。
- 离线包：DLL+两份配置同步，stamp `20261219-1703`、built_at `2026-12-19T17:03:16+08:00`、57 项 44,801,166 B、`VERIFY_OK`（56 文件 0 不一致）；本机安装配置同步新默认字段；旧 DLL/zip/配置备份 `backup/before-python-default-style/`。

## 坑与规避

- ACadSharp `CadHeader.DimensionTextStyle` 只读：只能写 `DimensionTextStyleName`；`BlockRecord.BlockEntity` 只读，箭头块用 `new BlockRecord(name)` 后取 `BlockEntity` 设 BasePoint 并向 `rec.Entities` 加 Line；`Block` 类型在 `ACadSharp.Blocks` 命名空间。
- `AngularZeroHandling` 是独立枚举，不能赋 ZeroHandling，直接强转 int 值。
- 反射复制 `$DIM*` 时跳过 Name/Handle/Owner/Document/ExtendedData/XDictionary/Reactors/Flags/ObjectName 与类型不匹配属性；`Style` 只写名字；`dimstyle_normalized` 跳过语义字段避免覆盖各 SW 样式测量语义。
- 旧 spec/配置缺 `default_dim_style/default_text_style` 时不能再用 `auto`，应回退模板默认（线性标注/Standard），否则会退回主导 SLDDIMSTYLE* 与 Python 版不一致。
'''

io.open(EXP, 'w', encoding='utf-8', newline='\n').write(exp)
print('exp written')

idx = io.open(IDX, encoding='utf-8').read().rstrip('\n')
row = '| 2026-12-19 | 默认样式按 Python 版配置：模板文字/标注样式补建+全属性写入、Standard/仿宋/TemplText 强制 TTF、模板箭头块补建、全部 dimstyle 文字样式对齐 dim.text_style、$DIM* 变量同步自 线性标注(72 项)、SLDDIMSTYLE* 归一到 线性标注(35 个)、默认 default_dim_style=线性标注/default_text_style=Standard；真实导出 25/25 PASS，包 stamp 20261219-1703 VERIFY_OK | #SolidWorks #DWG #DIMSTYLE #TEXTSTYLE #Python移植 | [20261219-SW插件默认样式按Python版配置.md](20261219-SW插件默认样式按Python版配置.md) |'
if '默认样式按 Python 版配置' not in idx:
    io.open(IDX, 'w', encoding='utf-8', newline='\n').write(idx + '\n' + row + '\n')
    print('index appended')
else:
    print('index exists')

entry = '''

## 17:04 默认样式按之前 Python 版配置（模板样式/当前样式/$DIM 变量对齐）

- 用户要求：按照之前 Python 版本的样式和默认样式设置当前版本的默认样式配置。
- Python 参考（`tools/polish_dwg.py` + `workspace/p2-batch/out/BatchSame.dwg`）：模板文字样式 12（缺失补建；ttf 强制 Standard/仿宋/TemplText=font_file、清大字体）；模板标注样式 17（缺失补建，dimscale=5、dimtxt=3.5、clrd/re=256、clrt=2、dimtxsty=SLDTEXTSTYLE0）；箭头块 `_Open30/_Oblique` 补建；header 当前标注样式 `线性标注`、当前文字样式 `STANDARD`；全 dimstyle dimtxsty→SLDTEXTSTYLE0；`$DIM*` 从 线性标注 同步 72 项；`SLDDIMSTYLE*` 外观归一 线性标注 保留语义字段。
- C# 移植（`AcadSharpDwgProcessor.cs`）：`ApplyTemplateTextStyles` 补建+强制字体；`ApplyTemplateDimStyles` 补建+`ApplyTemplateDimFields` 全属性+`EnsureTemplateArrowBlocks`/`SetDimBlock`；`ApplyDrawingScaleVars` 增全量 dimtxsty 对齐+`SyncCurrentDimVars`（反射复制 72 项）；新增 `SyncDimStylesToSheetScale`；Process 顺序改文字→标注→比例变量→归一→默认样式对齐。
- 配置默认值：`default_dim_style="线性标注"`、`default_text_style="Standard"`（`BuildPolishJson`/两份 config/UI 回退；`auto` 保留；旧配置缺键回退模板默认）；本机安装配置同步；`FrameDiag` 输出 `HEADER STYLES`；`selfcheck.py` F3 增 header 当前样式/DIMTXT/DIMTXSTY 校验；功能清单更新。
- 验证：DLL 392,192 B sha256 `b2b3778a96c978015d1570f6c5187252ea8309dfd4bc33e086456af8537df724`（版本副本 `20261219-1720.dll`，stamp `20261219-1720`）；SW PID 57928 17:01:16 `ConnectToSW done`；新副本 `CJ03000218滑座-Python默认样式测试.SLDDRW` 完整 PaneLive 导出 RC=0（Passed 19.0s）：DWG 391,651 B、3098 实体、DETAIL-I 84/II 60、52 标注样式（35 SLD+17 模板）、21 文字样式、header 当前标注=线性标注/当前文字=STANDARD/DIMTXT=3.5/DIMSCALE=5/DIMTXSTY=SLDTEXTSTYLE0；日志 stats `templatedims=17 created=15; template_textstyles=12 created=11 forced=3; arrow_blocks=1; dim_txsty_aligned=17; dim_vars_synced=72 style=线性标注; dimstyle_normalized=35; default_dimstyle=线性标注; default_text_style=STANDARD`；selfcheck **25/25 PASS**；CoreSmoke/PaneSmoke OK；离线包 stamp `20261219-1703`、57 项 44,801,166 B VERIFY_OK；备份 `backup/before-python-default-style/`。经验 `20261219-SW插件默认样式按Python版配置.md`。
'''
s = io.open(LOG, encoding='utf-8').read()
if '默认样式按之前 Python 版配置' not in s:
    io.open(LOG, 'w', encoding='utf-8', newline='\n').write(s.rstrip('\n') + entry)
    print('log appended')
else:
    print('log exists')
