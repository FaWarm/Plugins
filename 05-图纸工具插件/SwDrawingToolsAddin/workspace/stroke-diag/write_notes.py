# -*- coding: utf-8 -*-
import io

log_day = r'D:\09-功能测试（临时文件）\SW插件研究\.workbuddy\memory\2026-12-17.md'
entry = '''

## 21:15 文字压线判据实图穷举与隐藏视图过滤（D05 收敛到 5 项，已装 7a030a91…）

- 剩余 6 项 D05 逐张截图核实（orig.slddrw = 桌面 CJ03000218滑座.slddrw，sha256 818a712d…）：
  - 视图12 RD6 "60"：被 RD10 竖线 x=1295.43 穿过字形内部（1600px 截图 + 像素簇证实）→ 真压线。
  - 视图12 RD9 "255"：RD10 x=1295.43、RD4 x=1296.38 两条竖线均穿过字形范围 → 真压线。
  - 局部视图 II RD19 "3"：RD22 横线 y=422.711 端点 x=1049.928 落在字形框左上边沿，与字形顶部间隙≈0.03mm（栅格上行382/行383紧贴，无空白行）→ 按贴线计压线；布局可向下避让 0.5mm。
  - 剖面视图 C-C RD9：`IView.GetVisible()` 返回 False（隐藏视图），且视图位于图框外 x=-695..-441 → 误报源。
- 修复：新增隐藏视图过滤（`view.GetVisible()==false` 跳过）——DrawingCheckService（同时 hiddenViews 从 ScannedViews 扣除）、PageScopeService.SheetViews、PerViewLayoutProbe。
- 重测（orig.slddrw，视图16/标注298/隐藏28，实际文字303/线段898/圆弧19/精确配对4870）：E0 W17 I9；D01=0 D02=1 D03=9 D05=5 D07=11 E01=0。D05=视图11 RD22(冲突RD32)、视图11 RD28(冲突RD29)、视图12 RD6(冲突RD10)、视图12 RD9(冲突RD4/RD10)、局部视图II RD19(冲突RD22)；隐藏 C-C 的 9 个标注被排除（D07 20→11、D03 13→9）。
- 布局（PerViewLayoutProbe，SW_FIX_LINES=1，含隐藏跳过）：11 个可见有标注视图/298 标注，moved=3 skipped=52：视图11 RD22 右 (619.1,739.0)->(610.1,739.0) 9.0mm；RD28 左 (431.0,621.6)->(430.5,621.6) 0.5mm；局部II RD19 上 (1053.0,422.2)->(1053.0,421.7) 0.5mm；视图12 RD6/RD9 因视图整体在图纸右边界外受留边限制保留原位待复核；RD11/RD15 等不再误动。
- 定位实测（CheckProbe --locate）：`LOCATE D05 RD22；冲突线属于：RD32 selected=2`，只选中文字所属标注+冲突线所属标注。
- 单元测试：CoreSmoke 新增竖排实图回归（RD6 中心换算/被 RD10 竖线穿过/自身尺寸线不误报；RD9 两竖线穿过；RD19 贴线计入 + 0.9mm 外平行线不误报）。CoreSmoke OK、PaneSmoke OK。
- 安装：关闭 SW（ExitApp 后进程退出有延迟，首次 install.ps1 复制 DLL 被占用失败；确认无 SLDWORKS 进程后重装成功）；备份 backup-20261217-210938.dll；新 DLL sha256 7a030a91c4032b08b8900713dfb062c36becdaea9a65241a9cd2f57d93933e08（282112B，21:05 构建）；stamp=20261217-210938；重启 SW PID 22184（21:10:00），桌面任务窗格“图纸工具”正常加载，GetAddInObject 正常；新进程 CheckProbe 复核视图16/标注298/D05=5。
- 交付包同步：payload/SwDrawingToolsAddin.dll、manifest.json（dll_sha256 7a030a91…、dll_version_stamp 20261217-2105、files 条目）、zip 覆盖（3254 项 testzip OK，约 94.96MB）。
- 经验归档：D:/AI/00-经验总结/20261217-SW插件文字压线判据与国标布局校准.md（含索引）。
'''
with io.open(log_day, 'a', encoding='utf-8') as f:
    f.write(entry)

exp = r'D:\AI\00-经验总结\20261217-SW插件文字压线判据与国标布局校准.md'
note = '''# SW 插件文字压线判据与国标布局校准：字形框、锚点法向与隐藏视图

- 日期：2026-12-17
- 项目/环境：SW 图纸工具插件（SolidWorks 2022 + C# Add-in + Python COM 诊断）；样本 `CJ03000218滑座.slddrw`
- 标签：#SolidWorks插件 #图纸检查 #文字压线 #GB-T-4458 #尺寸布局 #COM #像素标定
- 关联：`05-图纸工具插件/SwDrawingToolsAddin/Models/TextGeometryModels.cs`、`Services/TextGeometryReader.cs`、`Services/DrawingCheckService.cs`、`Services/PageScopeService.cs`、`Tests/CoreSmoke.cs`、`workspace/stroke-diag/check_new6.txt`、`layout_final2.txt`

## 背景

用户反馈三类问题：①检查/布局的“定位”应只选中文字标注和冲突线所属标注；②真压线（截图 2/3）漏报、文字在尺寸线旁无压线（RD11/RD15）却误报；③要求对本图穷举各种“文字-图线”相对关系，直到检查与布局符合预期，并按 GB/T 4458.4 优化布局。

## 根因·关键结论

1. **SolidWorks 文字位置点不是文字框中心/底边中点，而在文字框底边下方约 0.22×字高**：`GetTextPositionAtIndex` 是标注点；正确中心 = `anchor + u*(Width/2) + v*(Height*(0.5+0.22))`，`u=(cosA,sinA)`、`v=(-sinA,cosA)`。竖排 90° 文字中心在锚点左侧 0.72×字高（实图 RD19 “3”：锚点 x=1052.996，字形 x≈1049.03..1051.78，理论 1050.48 吻合）。旧实现只加 `u*(Width/2)`，竖排文字框整体向右偏 2.52mm，导致真压线漏报/误报。
2. **`GetTextInBoxWidthAtIndex` 是含字距留白的宽框**：按 `GetTextAtIndex` 实际显示字符串用 `TrimToInk` 收紧（数字 0.38h/字符、汉字 0.92h、`<占位>` 0.65h、空格 0.30h…），再用 `GlyphCore` 法向内缩 0.115×字高（实际墨迹高≈0.79×字高）与沿字向 0.04×字高；数字实图校准：两字符墨迹宽≈2.60mm、高≈2.75mm（3.5 字高）。
3. **压线只看标注自身实际图线**：`IDisplayData.GetLineAtIndex3 / GetArcAtIndex`；视图投影多段线含被遮挡/隐藏边，不能用于 D05/布局障碍。隐藏尺寸不参与。
4. **隐藏视图不显示也不检查**：`IView.GetVisible()==false` 的视图（实图“剖面视图 C-C”，且位于图框外）其标注/图线必须整体跳过；否则会报出用户根本看不到的 D05/D07/D03，还让布局做无效移动。视图链 `IGetFirstView/GetNextView` 和 `ISheet.GetViews()` 都包含隐藏视图，两处都要过滤。
5. **“贴线”与“压线”**：图线仅从字形框边角外 0.02mm 擦过、栅格上与字形顶部紧贴无空白行（RD19）判为贴线压线；真正离字形有可见间距（RD11/RD15）不得误报。布局对贴线按最小 0.5mm 步进避让即可。
6. **定位**：`FocusBox` 为文字框+冲突线并集扩容；只选中 `item.Annotation` 与 `ConflictAnnotations`（按对象去重），选中数必须等于目标数。

## 做法

- `TextGeometryModels.cs`：`TextRect.ShrinkAxis`；`TextLineRules` 常量 `NormalGapFactor=0.22/AlongPadFactor=0.04/NormalPadFactor=0.115/PreciseOverlapRatio=0.25`；`FromAnchor`、`TrimToInk`、`GlyphCore`、`Crosses(rect,seg/arc)`、`InkOverlapRatio`。
- `TextGeometryReader.Read`：`pos*1000` 米→毫米后 `FromAnchor`+`TrimToInk`；`FromDisplay` 同口径。
- `DimLayoutEngine.FindLineConflicts`：传原始文字框（`RectsOf`）给内部再缩框的 `Crosses`，避免二次缩框漏检边缘压线；非线性（半径/直径/角度）默认保持原位，开启 `FixLineConflicts` 且确有压线时按最小位移避让；偏移文字保留原位。
- `DrawingCheckService`：D05 汇总各标注实际线段/圆弧采样为 `sheetLines`，逐项排除自身标注后判定；`Detail` 明示字形口径与冲突线所属；`Locate` 只选文本+冲突线所属标注并以 `FocusBox` 缩放。新增隐藏视图过滤并计入 `hiddenViews` 从 `ScannedViews` 扣除。
- `PageScopeService.SheetViews` 与 `Tests/PerViewLayoutProbe.cs`：跳过 `GetVisible()==false` 的视图。
- 诊断：`CheckProbe.exe <slddrw> <out.txt> [--locate]`；`PerViewLayoutProbe.exe <slddrw>`（环境变量 `SW_FIX_LINES=1`、`SW_LAYOUT_VERBOSE=1`、`SW_VIEW_FILTER`、`SW_INCLUDE_NONLINEAR=1`）。

## 验证

- 样本原图（sha256 `818a712d…`）新检查：视图16/标注298/隐藏28，实际文字303/线段898/圆弧19/精确配对4870；E0 W17 I9；D01=0 D02=1 D03=9 D05=5 D07=11 E01=0。D05 五项均截图/像素实证：视图11 RD22、RD28；视图12 RD6（RD10 竖线穿过“60”字形内部）、RD9（RD4/RD10 竖线穿过“255”）、局部视图 II RD19（贴线）。
- 布局（`SW_FIX_LINES=1`）：11 可见有标注视图/298 标注，moved=3 skipped=52：RD22→右 9.0mm、RD28→左 0.5mm、RD19→上 0.5mm（实际向下离开横线）；RD6/RD9 因视图12整体在图纸右边界外受留边限制保留待复核；RD11/RD15 等不再移动。
- 定位（`--locate`）：`LOCATE D05 RD22；冲突线属于：RD32 selected=2`。
- 单测：`CoreSmoke OK`（新增竖排实图回归：RD6/RD9/RD19 及 0.9mm 对照组）、`PaneSmoke OK`。
- 本机安装：备份 `backup-20261217-210938.dll` → 安装 `7a030a91c4032b08b8900713dfb062c36becdaea9a65241a9cd2f57d93933e08`（282112B）→ stamp `20261217-210938` → 重启 SW PID 22184（21:10:00）任务窗格“图纸工具”加载 → 新进程 CheckProbe 复核 D05=5。离线包 zip 同步（3254 项 testzip OK，包内 DLL 同哈希）。

## 坑与规避

- **像素标定别按请求框直接换算**：`ViewZoomTo2`+`SaveBMP(800,800)` 实际可见范围受窗口宽高比影响（实测约 35.3px/mm，而非 16mm/800=50px/mm），且可能有原点偏移；必须用已知图线（如竖线 x=1052.996→像素列473、两横线间距 1.5mm→53px）反推比例与原点。曾因误用 50px/mm 把 RD19 的“3”误看成在尺寸线右侧。
- `ViewZoomTo2` 到图框外负坐标或隐藏视图区域时 `SaveBMP` 可能整张空白；验证隐藏视图应先用 `GetVisible()`，或仅在副本上临时移入图框再截图。
- `ExitApp()` 返回后 SLDWORKS 进程可能尚未退出，立即运行 `install.ps1` 会因 DLL 被占用失败；等进程从列表消失后再复制/重装。
- `TextRect.Hits` 的端点接触 eps=0.001 与 `ProperIntersects` 不同：压线判定用矩形-线段相交（端点触及字形区也算），不要直接复用 `ProperIntersects`。
- 项目 `Tests/StrokeDiag.cs` 未纳入 `build.ps1` 测试程序集列表（旧诊断反射脚本），改 API 后无需强行编译；正式回归走 `CoreSmoke`/`CheckProbe`/`PerViewLayoutProbe`。
- `PerViewLayoutProbe` 中 `Environment` 与 `SolidWorks.Interop.sldworks.Environment` 冲突，需写 `System.Environment`。
'''
with io.open(exp, 'w', encoding='utf-8') as f:
    f.write(note)

idx = r'D:\AI\00-经验总结\2026-12.md'
row = '\n| 2026-12-17 | SW插件文字压线判据与国标布局校准：锚点法向0.22h/竖排-0.72h、TrimToInk+GlyphCore 字形框、只对标注实际图线、隐藏视图跳过；滑座原图 D05 收敛5项且逐张实证，布局移动3项；SaveBMP 像素需按已知图线标定 | #SolidWorks插件 #图纸检查 #文字压线 #GB-T-4458 #尺寸布局 #COM | [20261217-SW插件文字压线判据与国标布局校准.md](20261217-SW插件文字压线判据与国标布局校准.md) |\n'
with io.open(idx, 'a', encoding='utf-8') as f:
    f.write(row)
print('appended')
