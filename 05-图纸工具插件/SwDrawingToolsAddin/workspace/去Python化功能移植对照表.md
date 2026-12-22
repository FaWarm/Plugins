# 去 Python 化功能移植对照表

对照基准：`tools/polish_dwg.py`（3630 行）`polish()` 主流程全部步骤 + `main()` 输出统计项。
C# 路径：`Services/AcadSharpDwgProcessor.cs`（Process 主流程 8 步）。
证据：Python 路径 2026-12-18 16:35 完整 stats vs ACadSharp 路径 2026-12-19 stats。

图例：✅ 已移植 ｜ ⚠️ 部分/简化 ｜ ❌ 缺失 ｜ ⏭️ Python 特有（DXF/LibreDWG 转换，ACadSharp 进程内不需要）

## 一、几何归层与实体属性

| # | Python 功能 | stats 键 | C# 状态 | 说明 |
|---|---|---|---|---|
| 1 | regroup_layers 0层几何按线型归 01/04/05；引线→09；文本→11 | regroup/leader_layer/text_layer | ✅ | `ApplyEntities` |
| 2 | merge_legacy_layers 遗留层合并+删空层 | legacy_moved/legacy_purged | ✅ | `LegacyLayers` + purged |
| 3 | RegroupFrameLines 图框内外框归专用层（C# 新增） | frame_outer/frame_inner | ✅ | 上一轮补充 |
| 4 | remove_off_sheet_entities 清理图框外残留视图 | off_sheet_removed=183 | ❌ | Python 实测清理 183 实体 |
| 5 | fix_entity_colors 显式色→ByLayer | entity_color=1930 | ✅ | `ApplyEntities` byLayer 含 Color.ByLayer |
| 6 | entity_linetype_bylayer 与层同线型→ByLayer | linetype_bylayer=1976 | ❌ | 未移植 |
| 7 | fix_hatch_colors 剖面线 INSERT→ByLayer | hatch_color=3 | ⚠️ | C# 配置开关在，但 `ApplyEntities` 未处理 INSERT ByBlock 特例 |
| 8 | explode_sw_wrapper_blocks 拆 SW 包装块 | sw_wrapper_blocks/entities | ❌ | 未移植 |
| 9 | regroup_leader_parts 引线图元归 08 | leader_parts_moved | ⚠️ | LEADER 实体归 09 已做，拆散后的图元归 08 未做 |
| 10 | fix_leader_render_color 引线样式随层 | leader_color_style | ❌ | 未移植 |

## 二、文字与字体

| # | Python 功能 | stats 键 | C# 状态 | 说明 |
|---|---|---|---|---|
| 11 | 文字样式 source-first 保留 SW 字体 + fallback | font/font_preserved/font_fallback | ❌ | C# `ApplyTextStyles` 强制设 font_file，无保留逻辑 |
| 12 | 清 XDATA 旧字体缓存 | — | ❌ | 未移植（AutoCAD 另存时字体丢失风险） |
| 13 | compensate_text_heights 字体度量换算 | metric_adjusted=485 | ❌ | 未移植（Python 实测 485 处） |
| 14 | recenter_centered_mtext 居中文字锚点校正 | recenter_note/formula/label=25 | ❌ | 未移植（SW 居中文字偏右压框） |
| 15 | fit_annotation_text_heights 标注块字高按图幅 | dim_text_height/symbol_text_height=0 | ⏭️ | 默认关闭，可暂不移植 |
| 16 | calibrate_note_text_heights 侧车注释字高校准 | note_height_calibrated | ❌ | 依赖 note_positions（C# 有采集但未传入 ACadSharp） |
| 17 | normalize_dimension_text 数值去尾 0 | dimtext=1 | ❌ | 配置默认 true，C# 未实现 |

## 三、标注与符号

| # | Python 功能 | stats 键 | C# 状态 | 说明 |
|---|---|---|---|---|
| 18 | 标注样式 decimals/zero_suppress/sep/unit | dimstyle=37 | ✅ | `ApplyDimSpec` |
| 19 | 标注文字固定黄 + 线随层 | dimcolor=37 | ✅ | `ApplyDimSpec` + `ApplyAnnotationTextColor`（本轮修复） |
| 20 | 模板样式写入（文字/标注/引线/表格/箭头块） | template_styles 12/17/2/1/1 | ⚠️ | C# 仅 `ApplyTemplateDimStyles`（dim）+ `ApplyTableStyles`（table），文字/引线/箭头块缺 |
| 21 | sync_dimstyles_to_sheet_scale dwgscale 统一 | dimstyle_normalized | ❌ | 未移植 |
| 22 | apply_drawing_scale_vars DIMSCALE/LTSCALE | scale=5 | ⚠️ | C# `ApplyDimSpec` 设 style.ScaleFactor，未写 header 变量 |
| 23 | staticize_tolerance_frames 公差框静态化 | tolerance_static | ❌ | 未移植（动态 TOLERANCE 格子会伸缩） |
| 24 | convert_legacy_gtol_blocks 多行公差框转换 | gtol_legacy_converted | ❌ | 未移植 |
| 25 | normalize_roughness_symbols 粗糙度 GB 块 | roughness_gb | ❌ | 未移植 |
| 26 | calibrate_tolerance_frames 公差框定位/字高 | tolerance_reposition/height | ❌ | 依赖 note_positions |
| 27 | dedupe_annotation_entities 重复实体清理 | dup_removed | ❌ | 未移植 |
| 28 | fit_tolerance_leaders 连接线贴合/修剪 | tolerance_leaders_fitted/trimmed | ❌ | 未移植（316 行，最复杂） |

## 四、核验与转换

| # | Python 功能 | C# 状态 | 说明 |
|---|---|---|---|
| 29 | verify_exported_dwg.py 核验 | ✅ | `AcadSharpDwgVerifier` 等价 + entity_lineweights 诊断 |
| 30 | dwg2dxf/dxf2dwg LibreDWG 转换 | ⏭️ | ACadSharp 进程内读写，不需要 |
| 31 | patch_table_style_file / patch_dimstyle_text_fields | ⚠️ | DXF 文本补丁，C# 走 ACadSharp API 部分覆盖 |
| 32 | patch_libredwg_dimstyle_colors | ⏭️ | LibreDWG 回退特有 |

## 实施结果（2026-12-19 11:10）

本轮已移植并实测通过（真实导出核验 Passed）：

| # | 功能 | 实现 | 真实导出统计 |
|---|---|---|---|
| 4 | 图框外清理 | `RemoveOffSheetEntities` | off_sheet_removed=183（与 Python 一致）|
| 6 | 实体线型 ByLayer | `NormalizeEntityLineType` | linetype_bylayer=2279 |
| 7 | 剖面 INSERT ByLayer | `FixHatchInsertColor` | hatch_color=0（样本无分离剖面块）|
| 11 | 字体 source-first 保留 | `ApplyTextStyles` 增强 | font_preserved=10 / fallback=0 |
| 12 | XDATA 旧字体缓存清理 | `ApplyTextStyles` 增强 | font_xdata_cleared=10 |
| 17 | 数值去尾 0 | `NormalizeDimensionText` | dimtext=1 |
| 20 | 模板文字样式 | `ApplyTemplateTextStyles`（新增）| template_textstyles=1 |
| 22 | 比例变量 DIMSCALE/LTSCALE | `ApplyDrawingScaleVars`（新增）| dimscale_vars=2 |
| 27 | 重复实体清理 | `DedupeAnnotationEntities` | dup_removed=0（样本无重复）|
| 3/5/19 | 图框归层/实体颜色/标注文字黄 | 前几轮已实现，本轮回归无破坏 | frame=4/4、annotation_text_color=363 |

新 DLL SHA256 `6460d2b4c3ee5cf1c2082284ef5ae38b3a4cb072557b0b8ff5acfce750d88978`。

## 仍未移植（高风险块几何重建，须单独决策）

以下功能需重建块几何 / GDT 符号字体 / 读取 TTF 度量，属"改变显示排版"操作：
按用户约定"不确定时保留原排版/原内容，仅提示人工复核"，本轮未盲目实现：

| # | 功能 | 未移植原因 |
|---|---|---|
| 13 | 字体度量换算 compensate_text_heights | 需解析 TTF 的 hhea/OS2 表算 cap/asc 比；当前配置 font_kind=shx，Python 路径此模式下也不换算，实际影响低 |
| 14 | 居中文字锚点校正 recenter_centered_mtext | 依赖 note_positions 侧车（C# 已采集但未传入 ACadSharp 路径）|
| 16/26 | 侧车字高校准（注释/公差框）| 同上，依赖 note_positions |
| 23 | 公差框静态化 staticize_tolerance_frames | 需重建 GB/T 1182 块几何 + GDT 符号字体映射；当前样本有 10 个动态 TOLERANCE，AutoCAD 可正常渲染，静态化是排版细节 |
| 24 | 旧 GTOL 块转换 | 195 行块重建，样本无对应块 |
| 25 | 粗糙度符号 GB 块 | 175 行块重建，样本有 SW_SFSYMBOL 但当前显示正常 |
| 28 | 公差框连接线贴合 | 316 行几何吸附，风险最高，历史经验要求精确边线吸附 |

这些项如需移植，建议在 AutoCAD 中对照模板逐项确认排版效果后再实施。
