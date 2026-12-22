# -*- coding: utf-8 -*-
import io

p = r"D:/AI/00-经验总结/20261219-SW插件人工标注默认样式与导出一致.md"
s = io.open(p, encoding="utf-8").read().replace("ADacSharp", "ACadSharp")
io.open(p, "w", encoding="utf-8", newline="\n").write(s)

idx = r"D:/AI/00-经验总结/2026-12.md"
s = io.open(idx, encoding="utf-8").read().rstrip("\n")
row = "| 2026-12-19 | 人工标注默认样式与导出一致：根因=header当前DIMSTYLE=ISO-25→STANDARD(GBENOR.SHX/GBCBIG.SHX,dimtxt2.5,dimscale1,clrt0)≠导出SLDDIMSTYLE*(SLDTEXTSTYLE0/4=HYSWLONGFANGSONG.TTF,dimtxt3.5,dimscale5,clrt2)；dim.text_style被ApplyDimSpec忽略致SLDDIMSTYLE21/30仍引STANDARD；模板text_styles把Standard覆盖为SHX；模板default_dim_style线性标注在SW导出图不存在。修=ApplyDimSpec写text_style；新增ApplyDefaultAnnotationStyles归一化ISO-25/Standard/当前/模板样式且STANDARD字体同步目标、header当前标注样式指向主导SLDDIMSTYLE；图层配置优先级保留。自检加F3默认样式与导出一致(24→25项)。实测默认样式测试副本PaneLive导出通过：3098实体、DETAIL-I84/II60、ISO-25/Standard/35个SLDDIMSTYLE全部SLDTEXTSTYLE0/HYSWLONGFANGSONG、header当前SLDDIMSTYLE3、25/25PASS；DLL 5665a985…/包stamp20261219-1645 VERIFY_OK | #SolidWorks #DWG #ACadSharp #DIMSTYLE #TEXTSTYLE #默认样式 #自检 | [20261219-SW插件人工标注默认样式与导出一致.md](20261219-SW插件人工标注默认样式与导出一致.md) |\n"
if "人工标注默认样式与导出一致" not in s:
    io.open(idx, "w", encoding="utf-8", newline="\n").write(s + "\n" + row)
    print("index appended")
else:
    print("index already has")

log = r"D:/09-功能测试（临时文件）/SW插件研究/.workbuddy/memory/2026-12-19.md"
s = io.open(log, encoding="utf-8").read()
entry = """

## 16:47 人工标注默认样式与导出一致（默认标注/文字样式未改）

- 用户反馈：当前打开的 CAD 图（`…-UI测试-1343.dwg`）手动标注样式与定义不一致、字体风格不同，判断默认样式没改。
- 诊断（新增 `Tests/StyleDumpDiag.cs`）：旧导出 header `CurrentDimensionStyleName=ISO-25`，其文字样式 `STANDARD=GBENOR.SHX/GBCBIG.SHX` dimtxt2.5/dimscale1/clrt0；导出标注实际 `SLDDIMSTYLE*`→`SLDTEXTSTYLE0/4=HYSWLONGFANGSONG.TTF` dimtxt3.5/dimscale5/clrt2；`SLDDIMSTYLE21/30` 仍引 STANDARD；`STANDARD` 被模板文本样式覆盖为 SHX；`dim.text_style` 在 `ApplyDimSpec` 中未实现；模板 `default_dim_style=线性标注` 在 SW 导出图不存在导致 header 未切换。
- 修复 `AcadSharpDwgProcessor.cs`：`ApplyDimSpec` 读取 `dim.text_style` 赋 `style.Style`；新增 `FindDimStyle`/`FindDominantDimensionStyle`/`ApplyDefaultAnnotationStyles`（在 `ApplyDrawingScaleVars` 后、`ApplyLayerTextStyles` 前）——归一化 header 当前标注样式、模板默认、Standard、ISO-25 的 dim 规格与目标文字样式；STANDARD 字体/大字体/宽度/倾斜同步目标文字样式；主导 `SLDDIMSTYLE3` 也统一并设为 header `CurrentDimensionStyleName`；`ApplyLayerTextStyles` 对 `08标注层` 显式字体时同步 STANDARD。新增 `PolishSpecDiag`（直接对 DWG 跑 Process）并入 build.ps1。
- 自检：`tools/selfcheck.py` 新增 F3「默认标注/文字样式与导出一致」（DimColorDiag STYLE 行 + FrameDiag TEXTSTYLE，校验 SLDDIMSTYLE*/ISO-25/Standard 引用 dim.text_style 且 STANDARD 字体=目标），24→25 项；`workspace/功能清单与自检规范.md` 同步 F3 与 25 项说明；旧 1343 文件 F3 FAIL，新导出 PASS。
- 验证：build 成功；DLL 373,760 B sha256 `5665a985becb95a847db3d99220ec6f381c2c096c80f927aacb27434cb7ea8c8`；本机覆盖（版本副本 `SwDrawingToolsAddin.20261219-1640.dll`，stamp `20261219-1640`），SW PID 51600 16:41:22 `ConnectToSW done`；从原始未改图复制 `…-默认样式测试.SLDDRW`，`_OpenKeep`+`PaneLive --export` RC=0（Layout298/Check27/Region16/批量隔离OK/导出核验Passed 19.2s/分层999/后处理806ms）；新 DWG 3098 实体，DETAIL-I 84 / DETAIL-II 60，`CurrentDimensionStyleName=SLDDIMSTYLE3`，STANDARD/ISO-25/Standard/35个SLDDIMSTYLE 全 `SLDTEXTSTYLE0/HYSWLONGFANGSONG.TTF dimtxt3.5 dimscale5 clrt2`；`selfcheck` **25/25 PASS**；CoreSmoke/PaneSmoke OK。
- 离线包：DLL 同步，manifest stamp `20261219-1645` / built_at `2026-12-19T16:45:58+08:00` / dll_sha256 `5665a985…`，57 项 / 44,794,256 B，verify `VERIFY_OK`（56 文件 0 不一致）；备份 `backup/before-manual-style-fix/`、`SwDrawingToolsAddin-Setup-before-manual-style-fix.zip`。
- 经验：`D:/AI/00-经验总结/20261219-SW插件人工标注默认样式与导出一致.md`；索引已追加。
- 备注：win32com 附加 AutoCAD 读取时 RPC 拒绝（AutoCAD 正忙，用户正在用），未强扰；新导出在桌面 `CJ03000218滑座-默认样式测试.dwg`，需提醒用户重开确认手动标注。
"""
if "人工标注默认样式与导出一致（默认标注/文字样式未改）" not in s:
    io.open(log, "w", encoding="utf-8", newline="\n").write(s.rstrip("\n") + entry)
    print("log appended")
else:
    print("log already")
