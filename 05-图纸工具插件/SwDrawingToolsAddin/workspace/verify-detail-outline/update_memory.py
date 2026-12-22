# -*- coding: utf-8 -*-
import io

p = r'D:/09-功能测试（临时文件）/SW插件研究/.workbuddy/memory/2026-12-19.md'
sec = u"""
## 13:50 局部视图轮廓丢失修复（GetPolylines7 破坏视图几何缓存）

- 用户反馈「局部视图的轮廓没有了」。诊断链：12:55 导出备份（SW SaveAs4 原始产物）仅 2962 实体（DETAIL-I/II 几何 2/1），10:48 好样本 3281（57/37）；`RawExportProbe` 直出原始图副本正常 → 桌面所有 `UI测试-*.SLDDRW` 副本在插件分析+保存后已降级；`FlowBisect`/`SvcProbe`/`ApiProbe` 逐层隔离：analyze/check/region 任一分析后 `Save3` 即把 2.01MB 图纸写成 ~1.93MB 且丢失局部视图/部分投影视图几何，单 API 隔离锁定 `IView.GetPolylines7`（对活动图纸调用；不置脏但保存落盘损坏，重绘/EditRebuild3/ForceRebuild3/ViewZoomtofit2 均无法恢复；`GetPolyLinesAndCurves` 无损但数据不等价不能替代）。
- 修复：新增 `Services/ProjectionSession.cs`——`Enter(sw, doc)` 在作用域内把活动图纸复制为同目录临时副本 `*-projtmp-<8位guid>.SLDDRW` → OpenDoc6 静默打开 → 遍历全部图纸页/视图缓存 → 立即 `ActivateDoc3` 切回原图；`ReadProjection` 用 `TryReadPolylines` 从副本同名+类型+外框匹配视图调用 `GetPolylines7`，仍用原视图 `GetXform()` 映射；`Dispose` 关副本/删临时/恢复原活动图；四个分析入口（`DimLayoutService.Analyze`、`DrawingCheckService.Scan`、`DrawingRegionService.Scan`、`PageScopeService.Analyze`）`using(ProjectionSession.Enter(...))` 包裹 Core；服务构造 `RememberSw` 供诊断直调兜底；副本失败按 MissingGeometryViews 降级，绝不对活动图调 GetPolylines7。新增诊断工具 `DocCtl/FlowBisect/ApiProbe/SvcProbe` 及 `EntityListDiag/ViewInfoProbe/BlockDumpDiag/RawExportProbe` 入 build.ps1。
- 验证：DLL 371,200 B SHA256 `3cf8f9d4990b84eccf28e75c5e24d8cca4b6ce0f0c0e5e8aa0532c5e782111cc`；本机安装一致、SW PID 19640 13:42:20 `ConnectToSW done`；原始图未动（2,016,501 B/10:48）；从原始图新副本 `…-UI测试-1343.SLDDRW` 跑完整 PaneLive（分析298/检查27/区域16/批量失败隔离/导出 Passed 19.3s）：保存后副本 2,018,187 B、raw 导出 3281、DETAIL-I 57/II 37，最终 DWG 3098 实体、DETAIL-I 84(01粗实线层55)/DETAIL-II 60(36) 与 10:48 好样本一致；同副本连续 analyze×2+pages+check+region 5 轮保存后仍 3281/57/37；CoreSmoke/PaneSmoke OK；selfcheck 24/24 PASS；离线包同步 DLL，manifest stamp `20261219-1346` / built_at `2026-12-19T13:46:58+08:00`，57 项 44,793,165 B `VERIFY_OK`；旧 DLL/zip 备份 `workspace/package/backup/before-detail-outline-fix/` 与 `SwDrawingToolsAddin-Setup-before-detail-outline-fix.zip`。
- 经验：`D:/AI/00-经验总结/20261219-SW插件局部视图轮廓丢失—GetPolylines7破坏视图几何缓存.md`。
"""
with io.open(p, 'r', encoding='utf-8') as f:
    txt = f.read()
if 'GetPolylines7 破坏视图几何缓存' not in txt:
    with io.open(p, 'a', encoding='utf-8', newline='\n') as f:
        f.write(sec)
    print('daily appended')

p2 = r'D:/09-功能测试（临时文件）/SW插件研究/.workbuddy/memory/MEMORY.md'
with io.open(p2, 'r', encoding='utf-8') as f:
    m = f.read()
old_head = u'## 当前状态（2026-12-19 12:50 更新）\n'
new_head = (u'## 当前状态（2026-12-19 13:50 更新）\n'
 u'- 局部视图轮廓丢失修复（13:50）：`IView.GetPolylines7` 对活动图纸调用会破坏 SW 视图几何缓存（不置脏但保存后 SLDDRW 2.01MB→1.93MB、DWG 丢局部视图 I/II 及部分投影几何，重绘/重建不可恢复；`GetPolyLinesAndCurves` 无损但不等价）。新增 `Services/ProjectionSession.cs`：分析作用域内复制同目录临时副本 `*-projtmp-*.SLDDRW` → 静默打开 → 缓存视图 → 立即 `ActivateDoc3` 切回原图 → `ReadProjection` 从副本匹配视图调用 GetPolylines7；`DimLayoutService.Analyze`/`DrawingCheckService.Scan`/`DrawingRegionService.Scan`/`PageScopeService.Analyze` 四入口加 `using(ProjectionSession.Enter(...))`；服务构造 `RememberSw` 供诊断直调兜底；失败降级 MissingGeometryViews 不碰原图。DLL 371,200 B SHA256 `3cf8f9d4990b84eccf28e75c5e24d8cca4b6ce0f0c0e5e8aa0532c5e782111cc`；本机安装一致，SW PID 19640 13:42:20 ConnectToSW done。实测 1343 副本完整 PaneLive（298/27/16/失败隔离/导出 Passed 19.3s）：保存后 2,018,187 B、raw 3281、DETAIL-I 57/II 37；最终 DWG 3098、DETAIL-I 84(01粗实线层55)/II 60(36) 同 10:48 好样本；连续 analyze×2+pages+check+region 5 轮保存仍 3281/57/37；CoreSmoke/PaneSmoke OK；selfcheck 24/24 PASS；离线包 stamp `20261219-1346`、built_at `2026-12-19T13:46:58+08:00`、57 项 44,793,165 B VERIFY_OK；旧 DLL/zip 备份 `backup/before-detail-outline-fix/`。诊断工具 `DocCtl/FlowBisect/ApiProbe/SvcProbe/EntityListDiag/ViewInfoProbe/BlockDumpDiag/RawExportProbe` 已入 build.ps1；证据 `workspace/verify-detail-outline/`。原始图 `滑座.slddrw` 完好未动（2,016,501 B/10:48），损坏的 `UI测试-*` 旧副本不可修复需从原图重出。\n'
 u'- 历史（12:50 图层文本样式）：`layers[]` 新增 `text_font/text_bigfont/text_height/text_width/text_oblique`（-999 继承/0 正体）；`ApplyLayerTextStyles` 每层新建 `SLDLAYER_TEXT_n` 并设字高×图纸比例/宽度/倾斜，08标注层同步全部 `DimensionStyles`；自检扩为 24 项；DLL `13cc233b…` 367,104 B、包 stamp `20261219-1250` VERIFY_OK；CoreSmoke/PaneSmoke OK。\n'
 u'- 历史（12:22 前）：图层文本颜色 UI（`layers[].text_color`）、图框内外框线宽、标注颜色/去 Python 化移植等见 `2026-12-19.md` 与 2026-12 经验索引。\n'
 u'## 先前状态记录\n')
if old_head in m and u'局部视图轮廓丢失修复' not in m:
    m = m.replace(old_head, new_head, 1)
    with io.open(p2, 'w', encoding='utf-8', newline='\n') as f:
        f.write(m)
    print('memory updated')
else:
    print('memory head match:', old_head in m, 'already:', u'局部视图轮廓丢失修复' in m)
