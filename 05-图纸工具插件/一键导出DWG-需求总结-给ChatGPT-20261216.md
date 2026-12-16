# 给 ChatGPT 的任务：优化 SolidWorks 插件「一键导出 DWG」方案

> 直接把本文件全文发给 ChatGPT。  
> 目标：不是从零设计，而是在现有可运行实现上给出**性能、稳定性、代码结构、交互与验证体系**的优化方案。

---

## 0. 请你输出什么

请按以下结构回答：

1. **总体判断**：当前链路最大瓶颈与最大风险分别是什么。
2. **优先级清单**：P0/P1/P2，说明收益、改动范围、风险、是否可独立上线。
3. **具体改动清单**：逐条给出「文件 / 函数 / 改法 / 伪代码或关键参数」。
4. **不建议做的事**：明确哪些方案会破坏现有验收结果。
5. **验证矩阵**：改动后必须回读哪些数值、抽样哪些实体、截图哪些区域。
6. **回滚方案**：部署失败或样式回退时如何快速恢复。

不要只给泛泛的架构建议；要能直接对照下面列出的 C# / Python 文件落地。

---

## 1. 背景与目标

### 1.1 用户目标

在 SolidWorks 工程图里点一个按钮，直接得到一份可交给 AutoCAD 2021 使用的 DWG：

- 不需要手工另存为。
- 不需要手工改图层、颜色、线型、线宽。
- 不需要手工修字体、标注小数位、形位公差框、粗糙度符号。
- 不污染源 SLDDRW；用户当前打开的工程图路径和状态保持不变。
- 样式符合 GB/T 14665-2012，公差框符合 GB/T 1182，粗糙度符号符合 GB/T 131。
- 映射配置可在 UI 中调整，修改后立即生效，无需重启插件。

### 1.2 基线环境

| 项 | 值 |
|---|---|
| OS | Windows x64 |
| SolidWorks | SOLIDWORKS 2022 SP0，API revision 30 |
| 插件 | C# / .NET Framework 4.8 / WPF TaskPane，`SwDrawingToolsAddin` |
| 后处理 | Python 3 + ezdxf + LibreDWG（`dwg2dxf` / `dxf2dwg`） |
| 目标 CAD | AutoCAD 2021；同时关注国产 CAD 兼容性 |
| 当前工程 | `D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin` |
| 关键文件 | `Services\DwgExportService.cs`、`Services\DrawingLayerService.cs`、`Services\DwgProfileService.cs`、`tools\polish_dwg.py`、`config\dwg-style-profile.json`、`Views\ToolPaneView.xaml(.cs)`、`Views\DwgMappingWindow.xaml.cs` |

---

## 2. 当前「一键导出 DWG」完整链路

### 2.1 UI 入口

`Views/ToolPaneView.xaml` → `DWG 导出` Tab：

- 只读显示样式配置路径。
- 输出目录输入框；留空则输出到 SLDDRW 同目录。
- “浏览”选择目录。
- “打开映射设置…”打开独立 WPF 弹窗；任意有效修改立即写回活动配置并重建活动映射。
- “生成映射文件”用于调试追溯，不是一键导出前置条件。
- “一键导出 DWG”调用 `Export_Click` → `DwgExportService.Export(profilePath, outputFolder)`。
- `ResultBox` 输出映射路径、比例、分层数、后处理日志、最终 DWG 路径。

### 2.2 C# 主链路（`DwgExportService.Export`）

1. 校验活动文档存在、类型为工程图、已保存为 `.SLDDRW`。
2. 读当前图纸比例：`ISheet.GetProperties2()`，失败回退 `IView.ScaleRatio`；1:5 → `factor=5`。
3. 加载 `dwg-style-profile.json`，调用 `DwgProfileService.EnsurePolishSpec` 生成/刷新 `active-polish.json`，把比例写入后处理配置。
4. 生成完整映射文件 `map-<stamp>.txt`（保留追溯）和 SW 运行时副本 `map-<stamp>-sw.txt`：
   - SW 会重写 `[Entities]` 段，所以运行时副本只保留最小规则：`几何体 → 01粗实线层`。
   - 配置里的 30 条实体映射保留在完整文件里，供后处理/人工参考。
5. 生成 `drawfontmap.fragment-<stamp>.txt`；仅 `export.fonts=0`（SHX 标准模式）时才尝试合并到 Program Files 下的 `drawfontmap.txt`，失败只告警不中断。
6. `doc.Save()` 一次，保证导出的是最新图纸。
7. 在 SLDDRW 同目录建临时副本 `<base>-dwgtmp-<stamp>.slddrw`，用 `OpenDoc6` 静默打开；用户原图不动。
8. `DrawingLayerService.Apply(exportDoc, entityLayers)`：
   - 逐视图、逐标注设 `IAnnotation.Layer`。
   - 尺寸/形位公差 → 08；文本/表格 → 11；中心线/中心标记 → 05；引线 → 09；装饰螺纹 → 02；块 → 01。
   - 收集 `NotePositions` 侧车（`type/height/font/parts`），供 Python 做公差框定位与逐行字高校准。
9. 可选 `DrawingFontService.Apply`：配置 `export.output_font` 非空时临时替换文字格式。
10. `SavePrefs` → `ApplyMapPrefs`：临时设置 SW 全局偏好，且只记录实际改动项：
    - `swDxfMapping`、`swDXFDontShowMap`、`swDxfUseSolidworksLayers=true`
    - `swDxfVersion`、`swDxfOutputFonts`、`swDxfOutputLineStyles`
    - `swDxfOutputNoScale=1`（固定按图纸比例导出；几何 1:1，图框/标注按图纸比例放大）
    - `swDxfMappingFileIndex=0`、`swDxfMappingFiles=运行时映射副本`
11. `exportDoc.SaveAs4(targetPath, swSaveAsCurrentVersion, swSaveAsOptions_Silent, ...)` 生成 DWG。
12. `RestorePrefs` 只还原改过的偏好；若偏好里残留 `.json` 映射路径，强制改为 `workspace\maps\active-map.txt`，防止 SW 把 JSON 配置覆盖成 `SW990001` 文本。
13. 关闭临时 DWG/SLDDRW 路径并删临时副本，`ActivateDoc3` 回用户原图。副本上的图层改动随副本销毁，不再逐项还原、不再二次保存。
14. `ApplyPolish` 启动 Python 子进程跑 `tools/polish_dwg.py`，成功后把成品覆盖回 `targetPath`：
    - stdout/stderr 固定 UTF-8，`PYTHONIOENCODING=utf-8`、`PYTHONUTF8=1`。
    - 超时 180s；失败只提示，不删除 SW 原生 DWG。
    - `active-polish.json` 中 `enabled=false` 时直接跳过。

### 2.3 Python 后处理（`tools/polish_dwg.py`）

`dwg2dxf → ezdxf 处理 → dxf2dwg → 覆盖 DWG`。核心动作：

- `regroup_layers` / `merge_legacy_layers`：0 层几何 → 01/04/05；旧非标层并入国标层；图层 0 清零。
- `fix_entity_colors` / `fix_hatch_colors`：实体颜色尽量 BYLAYER；剖面块 INSERT 与剖切字母改 BYLAYER，块内几何保留 BYBlock。
- `apply_template_styles`：按模板库样式统一文字/标注/引线/表格样式。
- `fix_dimension_text` / `normalize_number_text`：`187.50→187.5`、`170,00→170`；混合公差文本不动。
- `calibrate_tolerance_frames`：按 SW 侧车锚点/逐段字高校正 TOLERANCE。
- `staticize_tolerance_frames`：按 GB/T 1182 动态重建固定框：`H=2h`、首格 `H×H`、符号按包围盒居中、文字双居中。
- `convert_legacy_gtol_blocks`：把 SW 多行原生块 `SW_GTOL_*` 也转成固定框。
- `normalize_roughness_symbols`：按 GB/T 131 重定义 27 个粗糙度块：`H1=1.4h`、`H2=3h`、60°，保留数值/插入点。
- `explode_sw_wrapper_blocks`：炸开 SW 包装块（NOTE/HATCH/CENTERMARK/DATUMTAG/DOWELSYMBOL/PROJECTIONARROW/BROKEN 等），只保留 11 个 `SW_GTOL_FIX_*` + 27 个 `SW_SFSYMBOL_*` 块。
- `calibrate_note_text_heights`：按侧车 `parts` 逐段校准，避免用整段默认值误改。
- `sync_dimstyles_to_sheet_scale`：`dimtxt=原值/factor`、`dimscale=factor`，1:5 与 1:10 视觉字高一致。
- `apply_drawing_scale_vars`：`DIMLFAC=1`、`INSUNITS=4`、`DIMDSEP=46` 等。
- 转换优先 AC1024(R2010) + UTF-8 保存；本机 LibreDWG 对 AC1024 段错误时降级 AC1018(R2004) 重试。AC1015 产物 AutoCAD 2021 报“解密数据时出错”，不可用。

### 2.4 当前活动配置要点

`config/dwg-style-profile.json`：

- 图层：0 + 01–12 + 内框层 + 外框层；01 白/Continuous/0.50，02 绿/Continuous/0.30，04 黄/HIDDEN/0.30，05 红/CENTER/0.30，06 ACI246/CENTER/0.30，07 ACI211/PHANTOM/0.30，08 黄/Continuous/0.30，09 绿/Continuous/0.30，10 绿/Continuous/0.30，11 黄/Continuous/0.30，内框白/1.00，外框绿/0.50。
- `export.fonts=1`（TrueType），`line_styles=0`，`dwg_version=swDxfFormat_R2010`，`use_mapping=true`，`output_font=""`。
- `postprocess.text.font_kind=ttf`、`prefer_source_font=true`、`fallback_fonts=[hyswlongfangsong.ttf, simfang.ttf]`；SHX 模式保留为可选。
- `postprocess.dim.decimals=2`、`zero_suppress=10`、`dsep=46`、`text_color=2`（用户要求黄色）、`text_height=3.5`。
- 模板样式 `sync_dimscale_to_sheet=true`。

---

## 3. 必须保留的硬约束（验收判据）

### 3.1 功能与数据边界

- 只处理当前活动工程图；非工程图 / 未保存图纸必须给出明确中文错误。
- 目标 DWG 文件名 = SLDDRW 基名；同名时追加 `_yyyyMMdd-HHmmss`。
- 用户当前 SLDDRW 不换路径、不二次保存、不被关闭后重开。
- 导出失败不能留下临时 SLDDRW；后处理失败要保留 SW 原生 DWG 并给可读日志。
- 映射配置改动即时生效；重启插件后仍读取最新活动配置。
- 安装/重装保留用户已编辑配置，只刷新国标默认配置。

### 3.2 图层、颜色、线型、线宽

- 01–12 + 内外框层的颜色/线型/线宽按配置回读正确。
- 尺寸线、尺寸文字、形位公差 → 08 标注层；非尺寸文本 → 11 文本层。
- 剖面线 → 10；引线/投影箭头 → 09；中心线/中心标记 → 05；隐藏线 → 04。
- 图层 0 无可见几何残留；旧非标图例合并后从图层表删除。
- 实体颜色/线型/线宽尽量 BYLAYER(256)；显式色覆盖图层色的情况要消除，08 与 11 文字均黄色 ACI 2。
- 全图线宽只允许 0.5（粗）和 0.25（细）两档。

### 3.3 字体与标注

- AutoCAD 2021 中中文必须可读；禁止默认 `.ttc` 集合字体；禁止默认 SHX 导致豆腐块。
- TrueType 优先保留 SW 原字体，缺失/不兼容时回退长仿宋。
- 标注显示为 `4`、`187.5`，不出现 `4,00`、`187.50`。
- `DIMDSEP=46`、`DIMZIN=10`、`DIMDEC=2`、`DIMLFAC=1`、`INSUNITS=4`。
- 纸面字高 3.5mm，按图纸比例换算；1:5 → 模型字高 17.5，`DIMSCALE=5`。
- 注释逐段字高必须来自侧车 `parts`；不得用整段默认值误改。

### 3.4 形位公差与粗糙度

- 原生 `TOLERANCE` 全部静态化为独立固定块，DXF 回读 `TOLERANCE=0`。
- GB/T 1182：`H=2h`、首格正方形、第二格按内容自适应、基准格按字母宽自适应、符号与文字同高且居中。
- 多行原生 `SW_GTOL_*` 块也必须转换为固定框（当前 11 个）。
- GB/T 131：粗糙度短臂 `1.4h`、长臂 `3h`、60°，数值保留（当前 27 个）。
- 只允许保留 `SW_GTOL_FIX_*` 与 `SW_SFSYMBOL_*` 两类块；其余 SW 包装块炸成原生实体。

### 3.5 稳定性与兼容性

- SW 映射文件偏好永远不能指向 `.json`；否则 SW 会把 JSON 配置覆盖成 `SW990001`。
- Python 子进程日志不能出现 GBK/UTF-8 乱码。
- 后处理缺 Python/ezdxf/LibreDWG 时降级：保留原生 DWG + 中文提示，不崩溃。
- DXF 版本：优先 AC1024 + UTF-8；仅本机 LibreDWG 段错误时降级 AC1018；禁止 AC1015。
- DLL 热部署可采用时间戳副本 + HKCU CodeBase；HKLM 需要管理员，不能作为唯一路径。
- 修改脚本/C#/配置后必须跑 `build.ps1`、`CoreSmoke`、`PaneSmoke`，并核对源码 / `bin` / `%LOCALAPPDATA%` 三处脚本 MD5 一致。

---

## 4. 已踩过的坑（不要重复建议）

| # | 坑 | 结论 |
|---|---|---|
| 1 | SW 2022 `[Entities]` 映射段不生效，被重写为单条几何体规则 | 不依赖它做标注分层；用 `IAnnotation.Layer` + `swDxfUseSolidworksLayers=true` |
| 2 | `CreateLayer2` 对每个标注重复调用 | 用 HashSet 去重、只创建一次 |
| 3 | 导出后 `CloseDoc` + `OpenDoc6` 重开原 SLDDRW | 用源目录临时副本导出，用户原图不重开 |
| 4 | `SaveAs4` 后再次 `doc.Save()` 并逐项还原图层/字体 | 副本方案下不需要，已删除第二次保存与逐项还原 |
| 5 | `swDxfMappingFiles` 指向 JSON 被 SW 回写成 INI | 恢复偏好时把 `.json` 路径强制改为 `active-map.txt` |
| 6 | `simsun.ttc` 在 AutoCAD 中数字/中文空白 | 用单文件 TTF；SHX 仅在目标机器确认有时使用 |
| 7 | `gbenor.shx` + `gbcbig.shx` 在 AutoCAD 2021 中文豆腐块 | 默认 TrueType，SHX 可选 |
| 8 | Python stdout UTF-8、C# 按 GBK 读 | 两端统一 UTF-8，脚本也 `reconfigure` |
| 9 | `dxf2dwg` 对 AC1032/AC1027/AC1024 段错误 | 优先 UTF-8 + AutoCAD COM；本机 LibreDWG 失败才降级 AC1018 |
| 10 | AC1015 产物 AutoCAD 2021 打不开 | 禁用 |
| 11 | DXF 文字对齐点经 LibreDWG 往返归零导致叠字 | 固定框文字用纯 `insert` + 手动居中 |
| 12 | 公差符号块视觉中心不是块基点 | 用 `ezdxf.bbox` 算中心，`insert = cell_center - bbox_center * scale` |
| 13 | `GetTextFormat(0).CharHeight` 对复合注记返回整段默认值 | 必须用 `GetTextAtIndex/GetTextHeightAtIndex` 逐段采集 |
| 14 | 显式 `dimclrt` 覆盖图层黄色 | 08 层设黄、样式色设 ByLayer(256) |
| 15 | SW 原生块把 NOTE/HATCH/CENTERMARK 等包成 INSERT | 后处理统一炸开，只留两类国标块 |
| 16 | 多行公差框走 `SW_GTOL_*` 块而非 TOLERANCE | 必须单独转换，否则漏 1 个旧尺寸框 |
| 17 | `EnsurePolishSpec` 只在文件不存在时生成 | 配置更新不会生效；改为每次导出刷新 |
| 18 | `AppendSubObject` 生成 `text:`/`dim:` 无引号 JSON | 已修复并加 CoreSmoke 断言，勿回退 |

---

## 5. 已完成的优化（作为基线，不要当成新建议）

- P0：图层创建 HashSet 去重；取消逐标注重复 `CreateLayer2`。
- P0：临时副本导出替代 `CloseDoc` + `OpenDoc6`；用户原 SLDDRW 不重开。
- P1：导出前一次 `doc.Save()`；取消导出后第二次保存与逐项还原。
- P1：全局偏好只写/还原实际变更项；`.json` 映射路径防护。
- P1：`active-polish.json` 每次导出刷新；`enabled=false` 可跳过 Python 往返。
- 后处理：统一 UTF-8；数值尾随 0 清理；剖面线 BYLAYER；GB 公差框/粗糙度；包装块炸开。
- 验证：CoreSmoke / PaneSmoke 全绿；真实 DWG 实测 259–270 个 DIMENSION、11 固定公差块、27 粗糙度块、图层 0 清零、AutoCAD 2021 可打开。

---

## 6. 当前痛点 / 希望 ChatGPT 重点优化

### 6.1 性能

- 真实图纸导出仍慢于 SW 原生“另存为 DWG”。已确认 Python 后处理约 0.72s（29.7KB 样本），主要耗时在 COM 循环与文档处理。
- 请分析 `DrawingLayerService.Apply`、字体替换、偏好读写、临时副本打开/关闭、后处理子进程启动，给出可量化的优化顺序。
- 特别关注：能否进一步减少逐标注 COM 往返？能否批量设置图层？能否把侧车采集与图层设置合并？临时副本是否必须打开在工程图里？

### 6.2 稳定性

- 偏好改写与还原仍有全局副作用；异常路径是否可能泄漏偏好？
- 临时副本、DWG 目标文件、Python 临时 DXF/DWG 的清理是否足够健壮？
- `SaveAs4` 失败、Python 超时、LibreDWG 段错误、AutoCAD 不可用等分支如何统一降级且不误导用户？

### 6.3 结构

- C# 与 Python 之间靠 `active-polish.json` + 临时 JSON 侧车耦合，字段多且历史包袱重。请评估是否应定义明确 schema/版本，并给出兼容策略。
- `polish_dwg.py` 已 2800+ 行，函数很多。请给出模块拆分建议，但不能改变现有功能顺序。
- 配置 Profile、后处理 spec、活动映射、字体片段之间职责重叠，请给出单一事实源建议。

### 6.4 交互

- 用户希望“一键”而非多步配置；当前映射弹窗项很多。请给出默认档位/高级档位的 UI 收敛方案。
- 结果日志目前是纯文本堆叠。请给出结构化日志设计（阶段、耗时、计数、警告、错误、产物路径），同时保留可复制文本。

### 6.5 验证

现有 `workspace/round2/VERIFICATION_CHECKLIST.md` 已定义 P/S/D/Q/V/R 六组：

- P：构建、冒烟、语法/JSON、三处 MD5、COM 注册、插件加载。
- S：打开工程图、侧车采集、导出 DWG、GTol 锚点、比例与注解缩放开关。
- D：图层三属性、固定公差框、标注样式/比例、文本与尺寸线距离、比例一致性、标注层↔文本层。
- Q：六类实体按 `max(3, ceil(N/10))` 抽样，合计 ≥10，固定随机种子。
- V：AutoCAD 图层管理器、公差框、标注区域截图。
- R：二次冒烟、经验归档、报告。

请基于该清单给出自动化程度更高的验证方案，并指出哪些项必须保留人工/目视。

---

## 7. 明确不要做什么

- 不要建议重新出图、重建视图、重排标注；必须基于原参考图纸。
- 不要建议直接改源 SLDDRW 的图层/字体后保存；只能用临时副本或可完全还原。
- 不要建议默认切回 SHX 字体或 `.ttc` 字体。
- 不要建议依赖 AutoCAD COM 作为生产硬依赖；只能作为可选高精度转换路径。
- 不要建议降级到 AC1015；不要无条件降级到 AC1018。
- 不要建议取消后处理后还声称满足国标线宽/公差框/粗糙度要求。
- 不要建议把 11 个固定公差框或 27 个粗糙度符号也炸开。
- 不要建议用全局偏好“整机式”覆盖再无条件还原；只改实际变更项。

---

## 8. 一句话需求

> 保留现有国标出图结果，把 SolidWorks 2022 工程图一键导出 DWG 做快、做稳、做可验证：少一次 COM 往返就少一次，任何优化都不能让图层 0 复活、标注错层、中文乱码、公差框变形、粗糙度失真或源 SLDDRW 被污染。
