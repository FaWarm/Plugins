# -*- coding: utf-8 -*-
import io

p = r"D:/09-功能测试（临时文件）/SW插件研究/.workbuddy/memory/2026-12-20.md"
s = io.open(p, encoding="utf-8").read()
add = """- 用户反馈「日志内部有报错，导出的 UI 没看出来」：根因 ① `AcadSharpDwgVerifier.Verify` 先写 `"status": "failed"` 占位、成功再追加 `"status": "passed"`，同一 verify-*.log 两个 status 且 JSON 损坏（失败分支还只写 error 不写 status）；② `ExportFinished` 只对 result==null 弹框，核验 Failed/RecoveryFailed/Messages 中失败信号不呈现在 UI；③ ACadSharp 英文提示 `Unlisted object...UnknownNonGraphicalObject` 写在 `统计：read:` 里像报错。
- 修复：Verifier 初始只写 input、按结果写唯一 status，三失败分支补 status=failed+error；`AcadSharpDwgProcessor.NoteText` 将未知非图形对象提示改中性中文「读取提示：忽略未知非图形对象（不影响导出）」；`ToolPaneView.xaml` 底部增 `AlertBar`/`AlertText`（默认 Collapsed，红=错误/橙=提示），LiveLogBox 下移一行；`xaml.cs` 新增 `ShowAlert(text,error)`、`CollectExportIssues(result)`（核验失败/恢复失败/ERROR/失败文本/字体映射未合并），`ExportFinished` 失败红条+状态红字+MessageBox（DWG 保留复核）、非阻断提示橙条、通过清条绿字；`ToolConfig_LogPosted` 收 `[ERROR]` 抬到告警条；`BatchRunFinished` 批量失败/部分成功显示告警条（不弹窗）。
- 测试：`CoreSmoke` 断言核验缺失 DWG 证据只有唯一 status=failed；`PaneSmoke` 反射断言 CollectExportIssues 抽「缺层」、通过无告警、ShowAlert 可见/清除折叠，并渲染 `alert-visible.png`；`PaneLive` 断言通过时告警条隐藏。
- 验证：DLL 397,312 B sha256 `fcb8dc43ed3d9889de586f29df16498a8d22fadbef1241c737e162ae7cd56b2a`（副本 `SwDrawingToolsAddin.20261220-1035.dll`，stamp `20261220-1035`），SW 10:35:30 ConnectToSW done；`CJ03000218滑座-告警修复测试.SLDDRW` PaneLive RC=0（批量失败隔离 OK/导出 Passed 约 20s/alert hidden），DWG 391,619 B/3098 实体，自检 25/25 PASS，CoreSmoke/PaneSmoke OK；新证据 `verify-039c375b…log` status 出现 1 次且 json.loads 成功，旧证据 10:27 仍 2 次（修复前产物）；告警截图 `workspace/alert-check/alert-visible.png`。
- 离线包 stamp `20261220-1038`、57 项 44,803,048 B，VERIFY_OK（56 文件 0 不一致）；备份 `workspace/package/backup/before-alert-fix/` 与 zip；功能清单增「异常告警条」行；经验 `D:/AI/00-经验总结/20261220-SW插件日志报错与UI异常可见性修复.md`，索引已追加。
"""
if "日志报错与 UI 异常可见性修复" not in s:
    io.open(p, "w", encoding="utf-8").write(s.rstrip("\n") + "\n" + add)
    print("appended")
else:
    print("exists")

p2 = r"D:/09-功能测试（临时文件）/SW插件研究/.workbuddy/memory/MEMORY.md"
s2 = io.open(p2, encoding="utf-8").read()
head = "## 当前状态（2026-12-20 10:24 更新）"
add2 = """- 日志报错与 UI 异常可见性（10:38）：核验 JSON 改为按结果写唯一 status（旧实现 failed 占位+passed 追加致双 status/JSON 损坏），失败分支补 status=failed；ACadSharp 未知非图形对象提示改中性中文；`ToolPaneView.xaml(.cs)` 底部增 `AlertBar`/`ShowAlert`/`CollectExportIssues`，核验 Failed/RecoveryFailed/ERROR 日志/批量失败抬到 UI 红条 + 状态红字 + MessageBox（通过清条绿字）；`CoreSmoke`/`PaneSmoke`/`PaneLive` 增断言。DLL 397,312 B sha256 `fcb8dc43ed3d9889de586f29df16498a8d22fadbef1241c737e162ae7cd56b2a`（stamp `20261220-1035`），SW 10:35:30 done；PaneLive 导出 Passed + alert hidden、自检 25/25、新证据 status 唯一且 JSON 可解析；包 stamp `20261220-1038` VERIFY_OK；经验 `20261220-SW插件日志报错与UI异常可见性修复.md`。
"""
if head in s2 and "日志报错与 UI 异常可见性（10:38）" not in s2:
    s2 = s2.replace(head, "## 当前状态（2026-12-20 10:38 更新）\n" + add2 + "\n- 历史：导出页清理与底部实时日志（10:24）", 1)
    io.open(p2, "w", encoding="utf-8").write(s2)
    print("memory updated")
else:
    print("memory exists or head missing")
