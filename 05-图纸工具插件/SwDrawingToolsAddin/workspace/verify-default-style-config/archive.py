# -*- coding: utf-8 -*-
import io

LOG = r"D:/09-功能测试（临时文件）/SW插件研究/.workbuddy/memory/2026-12-19.md"
EXP = r"D:/AI/00-经验总结/20261219-SW插件默认标注样式可编辑配置.md"
IDX = r"D:/AI/00-经验总结/2026-12.md"

entry = '''

## 17:00 默认标注/文字样式改为可编辑配置

- 用户要求：上一轮「人工标注默认样式与导出一致」规则中的硬编码部分也要作为可编辑配置（UI + 配置文件）。
- `postprocess.dim` 新增可编辑字段：`text_style`（已有，补 UI 编辑）、`default_dim_style`（auto=导出主导 SLDDIMSTYLE* 或指定样式名）、`default_text_style`（auto=STANDARD 或指定样式名）、`normalize_dim_styles`（默认 `Standard,ISO-25`，逗号分隔，留空=仅当前/模板默认样式）、`normalize_defaults`（总开关，默认 true）、`sync_standard_text_style`（STANDARD 字体/大字体/宽度/倾斜同步目标文字样式，默认 true）。
- `ApplyDefaultAnnotationStyles` 按上述字段执行：`normalize_defaults=false` 直接跳过；`default_dim_style` 显式指定时 header 当前标注样式指向该样式（不存在则回退主导）；`default_text_style` 显式指定时 header 当前文字样式指向该样式；stats 增加 `default_text_style/cfg_default_dim/cfg_default_text/cfg_norm/cfg_sync_std`。
- `DwgProfileService.BuildPolishJson` 的 dimDefaults 与 AppendSubObject 键列表加入新字段；两份默认配置 `config/dwg-style-profile*.json` postprocess.dim 写入默认值。
- UI `Views/DwgMappingWindow.xaml(.cs)`「文字/标注样式」标注样式组新增：标注文字样式（可编辑下拉）、默认标注样式、默认文字样式、归一化标注样式名、启用默认样式归一化、STANDARD 字体同步；载入读取、修改自动写回并立即应用（`PostText_DefaultStyle_Changed`）。
- 变体实测（`PolishSpecDiag` 对真实导出副本）：A（default_dim_style=SLDDIMSTYLE21/default_text_style=Standard/text_style=SLDTEXTSTYLE4）→ header 当前标注样式 SLDDIMSTYLE21、全部 SLDDIMSTYLE/ISO-25/Standard 引用 SLDTEXTSTYLE4、STANDARD 字体同步 HYSWLONGFANGSONG.TTF；C（sync=false, norm=SLDDIMSTYLE3）→ STANDARD 保持 GBENOR.SHX、ISO-25 不再归一化；B（normalize_defaults=false）→ `default_dimstyle=disabled`。
- 回归/全流程：build 成功，DLL 379,392 B sha256 `87d4be9929e0f1f1f0da13c6d8993a868f5eb86b3a4a4247516e23741c174c18`，本机覆盖（版本副本 `SwDrawingToolsAddin.20261219-1710.dll`，stamp `20261219-1710`），SW PID 3232 16:49:28 `ConnectToSW done`（asm mtime 16:49:20）。从原图新复制 `CJ03000218滑座-默认样式配置测试.SLDDRW`，`_OpenKeep`+`PaneLive --export` RC=0（Layout298/Check27/Region16/批量隔离OK/导出核验Passed 22.2s）；导出 DWG 3098 实体、DETAIL-I 84/II 60、header `SLDDIMSTYLE3`/`STANDARD`、37 个样式行全部 `SLDTEXTSTYLE0`、selfcheck 25/25 PASS；导出日志 stats 含 `cfg_default_dim=auto;cfg_default_text=auto;cfg_norm=Standard,ISO-25;cfg_sync_std=true`。CoreSmoke（新增默认样式配置读写与活动 spec 断言）/PaneSmoke（新增 6 个控件存在与默认值断言）OK。
- 离线包同步 DLL+两份配置：stamp `20261219-1654`、built_at `2026-12-19T16:54:38+08:00`、57 项 44,796,374 B，`verify_package.py` VERIFY_OK（56 文件 0 不一致）；备份 `backup/before-default-style-config/`、`SwDrawingToolsAddin-Setup-before-default-style-config.zip`。功能清单已更新。
'''

s = io.open(LOG, encoding='utf-8').read()
if '默认标注/文字样式改为可编辑配置' not in s:
    io.open(LOG, 'w', encoding='utf-8', newline='\n').write(s.rstrip('\n') + entry)
    print('log appended')
else:
    print('log exists')

exp = '''# SW 插件默认标注/文字样式可编辑配置（人工标注与导出一致）

- 日期：2026-12-19 17:00
- 项目/环境：SW 插件研究 / `05-图纸工具插件/SwDrawingToolsAddin`（.NET Framework 4.8 x64 WPF，SolidWorks 2022 SP0，ACadSharp 3.8.67）
- 标签：#SolidWorks #DWG #ACadSharp #DIMSTYLE #TEXTSTYLE #默认样式 #可编辑配置 #WPF
- 关联文件：`Services/AcadSharpDwgProcessor.cs`、`Services/DwgProfileService.cs`、`Views/DwgMappingWindow.xaml(.cs)`、`config/dwg-style-profile*.json`、`Tests/CoreSmoke.cs`、`Tests/PaneSmoke.cs`、`workspace/verify-default-style-config/`

## 背景

上一轮修复「人工标注样式与导出一致」时，把归一化名单（Standard/ISO-25）与默认样式目标写在 `ApplyDefaultAnnotationStyles` 里；用户要求这些规则也作为可编辑配置（配置文件 + UI）。

## 根因·关键结论

- 默认样式归一化参数属于导出后处理规格（`postprocess.dim`），应可配置并下发到 `active-polish.json`：
  - `text_style`：标注样式统一引用的文字样式（默认 `SLDTEXTSTYLE0`）。
  - `default_dim_style`：`auto`=导出实体使用最多的 SLDDIMSTYLE*；也可填具体样式名（如 `SLDDIMSTYLE21`）。
  - `default_text_style`：`auto`=STANDARD（已同步字体）；也可填具体文字样式名。
  - `normalize_dim_styles`：逗号分隔需归一化的样式名，默认 `Standard,ISO-25`；留空=仅当前/模板默认样式。
  - `normalize_defaults`：总开关（false 时完全跳过，stats `default_dimstyle=disabled`）。
  - `sync_standard_text_style`：是否把 STANDARD 的字体/大字体/宽度/倾斜同步为目标文字样式。
- `DwgProfileService.BuildPolishJson` 的 `dimDefaults` 与 `AppendSubObject` 键白名单必须同步加字段，否则 UI 写入的配置不会进入活动后处理规格。

## 做法

1. `ApplyDefaultAnnotationStyles` 读取上述字段并分支：显式 `default_dim_style`/`default_text_style` 优先，未找到回退 auto 逻辑；stats 增加 `cfg_*` 便于日志核验。
2. `BuildPolishJson` 补默认值与输出键；两份默认配置 `postprocess.dim` 补默认值。
3. `DwgMappingWindow`「文字/标注样式」页新增 6 个控件（标注文字样式可编辑下拉、默认标注样式、默认文字样式、归一化名单、归一化开关、STANDARD 同步开关）；`TextChanged→PostText_DefaultStyle_Changed` 自动保存并立即应用。
4. 测试：`CoreSmoke` 断言默认 spec 含新字段、`SetPostValue/GetPostValue` 读写一致、自定义值进入活动 spec；`PaneSmoke` 断言 6 控件存在且载入默认值。

## 验证

- 变体实测（对真实导出副本跑 `PolishSpecDiag` + `StyleDumpDiag`）：
  - A：`default_dim_style=SLDDIMSTYLE21`、`default_text_style=Standard`、`text_style=SLDTEXTSTYLE4` → header 当前标注样式 `SLDDIMSTYLE21`、`ISO-25/Standard/SLDDIMSTYLE*` 全部 `SLDTEXTSTYLE4`、STANDARD 字体 `HYSWLONGFANGSONG.TTF`。
  - B：`normalize_defaults=false` → stats `default_dimstyle=disabled`，不做任何修改。
  - C：`sync_standard_text_style=false`、`normalize_dim_styles=SLDDIMSTYLE3` → STANDARD 保持 `GBENOR.SHX/GBCBIG.SHX`，ISO-25 保持未归一化。
- 全流程：新 DLL 379,392 B sha256 `87d4be99…` 安装后 SW 16:49:28 加载；从原图新副本 `…-默认样式配置测试.SLDDRW` 完整 PaneLive 导出通过（22.2s），输出 3098 实体、DETAIL-I 84/II 60、header `SLDDIMSTYLE3`/`STANDARD`、37 样式行全 `SLDTEXTSTYLE0`、自检 25/25 PASS；导出日志 stats `cfg_default_dim=auto;cfg_norm=Standard,ISO-25;cfg_sync_std=true`。
- CoreSmoke/PaneSmoke OK；离线包 stamp `20261219-1654` VERIFY_OK（56 文件 0 不一致）。

## 坑与规避

- `AppendSubObject` 只输出白名单键，新增 `dim` 字段必须同时加入键列表与 `dimDefaults`，否则 UI 写了也不生效且活动 spec 缺键。
- 可编辑 ComboBox 用 `SelectionChanged` + `LostFocus` 双触发写入；加载期用 `_loadingProfile` 防止写回半载入状态。
- 旧的本机/用户配置缺新键时全部走默认值（auto/Standard,ISO-25/true），无需手工迁移。
'''

io.open(EXP, 'w', encoding='utf-8', newline='\n').write(exp)
print('exp written')

idx = io.open(IDX, encoding='utf-8').read().rstrip('\n')
row = '| 2026-12-19 | 默认标注/文字样式可编辑配置：postprocess.dim 新增 default_dim_style/default_text_style/normalize_dim_styles/normalize_defaults/sync_standard_text_style（text_style 补 UI），ApplyDefaultAnnotationStyles 按配置分支，UI 文字/标注样式页可编辑并自动写回；变体实测 A/B/C 与全流程 25/25 PASS、包 stamp 20261219-1654 VERIFY_OK | #SolidWorks #DWG #DIMSTYLE #TEXTSTYLE #可编辑配置 | [20261219-SW插件默认标注样式可编辑配置.md](20261219-SW插件默认标注样式可编辑配置.md) |'
if '默认标注样式可编辑配置' not in idx:
    io.open(IDX, 'w', encoding='utf-8', newline='\n').write(idx + '\n' + row + '\n')
    print('index appended')
else:
    print('index exists')
