# 模板库服务（M1 + M2 + M3）

一期零件级模板库：M1 导入与索引；M2 C# Add-in 进程内直连（TaskPane）；
M3 2D 图纸同步（增量补/删标注、标题栏信息、图号另存）。

当前工作区**只保留 .NET / C# 实现**：TaskPane 在 SolidWorks 进程内直接读写 SQLite 台账，
通过早绑定 Interop 调用 SolidWorks COM；不再经过 Python FastAPI、Token、HTTP/JSON
或 pywin32 COM Executor。工作区内的 Python 网关源码、测试脚本和缓存已移除，
只保留已导入的模板库数据、历史报告与 C# 源码。不改动源样本目录；
所有编辑只发生在 `template_lib/workspace/` 副本上。

> MCP 封装位于工作区之外：`D:\AI\MCP\SwDotNetCtrl-Mcp`，复用本项目的 C# 直连源码。

## 目录

```text
02-模板库服务/
├── M1-导入报告-20261214.md          # M1 历史导入报告
├── M2-插件与网关报告-20261214.md    # M2 历史验收报告（含旧网关阶段记录）
├── M3-2D同步报告-20261214.md        # M3 历史验收报告
├── README.md
├── addin/SwTplAddin/                # C# Add-in（ISwAddin + TaskPane + 进程内直连服务）
│   ├── SwTplAddin.cs                # Add-in 入口、菜单与 TaskPane
│   ├── SwTplPane.cs                 # TaskPane UI
│   ├── TplDirectService.cs          # 直连服务层：SQLite 台账 + SolidWorks 会话操作
│   ├── SwDirect.cs                  # SolidWorks 早绑定 COM 操作
│   ├── SwComHost.cs                 # 专用 STA 线程，串行化所有 SolidWorks API 调用
│   ├── DirectDb.cs                  # 直读 templates.db（System.Data.SQLite.dll）
│   ├── DirectJson.cs                # 字典/JSON/安全校验工具
│   ├── DirectConfig.cs              # direct.json / TPLLIB_ROOT 配置
│   ├── DirectDrawingSync.cs         # M3 图纸差异与增量计划（C# 实现）
│   ├── build.ps1                    # 编译、复制依赖、生成 direct.json
│   ├── install.ps1 / uninstall.ps1  # 普通安装（HKCU）/ 注销
│   ├── install-admin.ps1             # 管理员安装：HKLM 注册，使插件在 Add-ins 对话框可见
│   ├── PaneSmoke.cs                 # TaskPane UI 冒烟宿主（PaneSmoke.exe）
│   ├── ManagerSmoke.cs              # 管理弹窗冒烟宿主（ManagerSmoke.exe）
│   ├── LinkSmoke.cs                 # 新增模板尺寸自动关联验收（LinkSmoke.exe，临时库副本）
│   └── DirectSmoke.cs               # M2+M3 直连链路实机验收宿主（DirectSmoke.exe）
└── template_lib/                    # 产物：库文件 + templates.db + parts/<code>/ + workspace/
```

## 常用命令

PowerShell（在 `addin/SwTplAddin` 目录执行）：

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
powershell -ExecutionPolicy Bypass -File install.ps1
# 以管理员身份再执行一次（SolidWorks 插件对话框只读取 HKLM）：
powershell -ExecutionPolicy Bypass -File install-admin.ps1
# 或直接双击 install-addin-hklm.reg 并在 UAC 中确认，效果相同
powershell -ExecutionPolicy Bypass -File uninstall.ps1

bin\PaneSmoke.exe     # UI：列表/参数/缩略图/动作区
bin\ManagerSmoke.exe  # 独立弹窗：模板管理 / 图纸台账 / 分类管理三个页签
bin\LinkSmoke.exe     # 尺寸自动关联：临时库副本上把 basic 模板关联为 full（不污染真实台账）
bin\DirectSmoke.exe   # M2+M3：打开副本→改参→定位→撤销→保存→图纸→差异→同步→图号另存→关闭
bin\DeliverTest.exe "RP-11-16(马达90W,1350转)" "%USERPROFILE%\Desktop\SW-Tpl-Test" 3
                      # 交付演示：改一个关键尺寸(+3mm)→定位→图纸差异/同步→零件+图纸另存到桌面
```

`DirectSmoke.exe` 会真实打开/关闭 workspace 副本，不触碰主库，并自动关闭上次遗留的
`direct-smoke` 文档。

MCP 服务端（独立项目）：

```powershell
powershell -ExecutionPolicy Bypass -File "D:\AI\MCP\SwDotNetCtrl-Mcp\build.ps1"
& "D:\AI\MCP\SwDotNetCtrl-Mcp\bin\SwDotNetCtrl-Mcp.exe" --selfcheck
```

## 直连服务（M2 + M3）

- 入口：`TplDirectService` 在 Add-in 进程内提供模板列表、详情、图片、打开副本、改参、
  定位、撤销、保存、关闭，以及图纸打开/差异/状态/应用/同步信息/图号另存。
- 性能：去掉 HTTP 回环、Token 文件轮询、跨进程 JSON 往返和 Python 解释器驻留；
  SQLite 与 SolidWorks 操作均在当前进程完成。
- COM 线程：`SwComHost` 用专用 STA 线程串行化所有 SolidWorks API 调用。
- COM 绑定：`SwDirect` 使用 `SolidWorks.Interop.sldworks/swconst/swpublished` 早绑定；
  `OpenDoc6` / `ActivateDoc3` / `SaveAs3` / `InsertModelAnnotations3` /
  `CustomPropertyManager[""]` 等签名已按本机 Interop 元数据核对。
- SQLite：`DirectDb` 使用 SolidWorks 安装目录下的 `System.Data.SQLite.dll`，短连接 + WAL；
  `direct.json` 指定 `service_root/library_root`，环境变量 `TPLLIB_ROOT` 可覆盖模板库根目录。
- 平台：SolidWorks 2022 与本机 SQLite 提供程序均为 x64，`build.ps1` 固定 `/platform:x64`。
- 安全：打开副本前校验库文件 SHA256 与台账一致；图片/文件路径限制在 `template_lib` 内；
  所有会话操作先校验“SolidWorks 活动文档 == 该会话副本”；编辑只落在 workspace 副本。
- 台账：`edit_session` 记录 `copy_path/user/started_at/ended_at/changes_json/saved`，
  M3 增加 `drawing_path/drawing_no/drawing_sync_json`；
  `changes_json` 保存每次改参 before/after（撤销即回写上一值）。
- 副本目录：`template_lib/workspace/<user>/<模板目录>-<时间戳>/`，与主库物理隔离。
- 验收宿主：`PaneSmoke.exe` 验证 UI 数据加载；`DirectSmoke.exe` 直接调用直连服务跑完
  M2+M3 全链路（含图号另存）。

## Add-in 安装与加载

- **必须安装到 ASCII 路径**：`mscoree` 解析 `CodeBase` 时无法处理中文路径，
  因此 `install.ps1` 会把 DLL 复制到 `%LOCALAPPDATA%\SwTplAddin` 再注册；源码仍留在工作区。
- `install.ps1` 优先把新程序集复制为标准的 `SwTplAddin.dll`，并让注册表 `CodeBase`
  指向它；只有在 DLL 被运行中的 SolidWorks 锁定时才回退到 `SwTplAddin.direct.dll`。
  下次关闭 SolidWorks 后重跑 `install.ps1` 会删除残留的版本化程序集并恢复正常文件名。
- **HKCU（普通安装 `install.ps1`）**：
  - `Software\SolidWorks\AddInsStartup\{GUID}` 默认值为 `1`，决定随 SolidWorks 启动加载；
  - `Classes\CLSID\{GUID}\InprocServer32`（mscoree + Assembly/Class/CodeBase）。
- **HKLM（管理员安装 `install-admin.ps1`）**：
  - `SOFTWARE\SolidWorks\AddIns\{GUID}` 默认值为 `1`，并提供 `Title` / `Description`；
  - `SOFTWARE\Classes\CLSID\{GUID}` 与 ProgID 注册。
  - **SolidWorks 的 Tools > Add-ins 对话框只读取 HKLM。** 只做 HKCU 注册时，插件可以
    通过启动项加载，但不会出现在插件列表中，看起来像“插件丢失”。
- 如果重启后插件不显示：
  1. 先以普通权限运行 `install.ps1`；
  2. 再以管理员身份运行 `install-admin.ps1`；
  3. 确认 `HKLM\SOFTWARE\SolidWorks\AddIns\{GUID}` 默认值为 `1`，且 `CodeBase` 指向
     `%LOCALAPPDATA%\SwTplAddin\SwTplAddin.dll`。
- 注册后重启 SolidWorks 才会自动加载；未重启时也可用
  `addin/SwTplAddin/live_sw_pane.ps1` 把直连 Add-in 挂到正在运行的 SolidWorks 做验证。
- **零件模板库主页面只显示状态为“启用”(active) 的模板**；草稿/停用模板不在主页面出现，
  但仍可在“模板与图纸管理”弹窗中查看与维护（弹窗显示全部）。模板状态在 UI 上一律显示为
  中文“草稿 / 启用 / 停用”，数据库仍存 `draft / active / retired`。管理弹窗“停用/启用”
  按钮在启用与停用间切换，直接决定模板是否出现在主页面；编辑区“状态”下拉也可改。
  主页面日志会分别显示“已启用模板数”和“全部模板数”。
- TaskPane 自适应布局：面板宽度由 SolidWorks 控制（通常约 240px）。窄面板自动切换为
  **上下布局**（列表在上、详情在下），宽面板保持左右分栏；参数表“值/单位”列设最小宽度，
  标题与参数说明带 ToolTip，避免文字被截断后无法查看。
- 工具栏为**按语义绘制的 20x20 透明 PNG 图标按钮**（`icons/btn_*.png`，按钮 26x24，
  **每个按钮**鼠标悬停均显示中文 ToolTip；图标缺失回退文字按钮时也保留提示），
  两行排列，并用色块标签分组，显著压缩窄面板占用：
  - 第一行 **3D**：打开副本（文档+箭头）/ 定位尺寸（靶心）/ 撤销（回转箭头）/
    保存副本（软盘）/ 关闭副本（叉）｜ **刷新**：刷新模板列表（循环箭头）。
  - 第二行 **2D**：打开图纸（蓝图）/ 差异检查（双文档对比）。
- 下方尺寸预览区集中放当前上下文相关的操作，按三行对齐排列：
  - **尺寸**：应用尺寸 / 图纸同步（图标 + 短文字，完整 ToolTip）。
  - **图号**：新图号输入框 + 另存图纸按钮。
  - **交付**：目标文件夹输入框（默认 `%USERPROFILE%\Desktop\SW-Tpl-Test`）+ 浏览按钮 + 另存到按钮，
    可把当前会话的零件副本和图纸副本一起交付到桌面测试目录（不改动主库）。
  上方工具栏只保留浏览/定位/保存/同步检查类操作，避免按钮和输入框混排。
- 图标资源由 `D:\AI\MCP\SwDotNetCtrl-Mcp\tools\make_icons.py`（PIL 构建工具，非运行时依赖）
  生成到 `bin/icons/`，`build.ps1` 自动调用，`install.ps1` 复制到安装目录。
  TaskPane 选项卡改用 `CreateTaskpaneView3` 提供 20/32/40/64/96/128 六档图标
  （256 色，灰色透明键），旧版 SolidWorks 回退到 16x18/16 色 `plugin_tab.bmp`；
  Add-in Manager 通过注册表 `Icon Path` 使用 16x16 的 `plugin_16.png`，
  菜单仍用 `plugin_menu.bmp`。此前 32x32 BMP 不符合 API 规范，会被显示成默认文件夹图标。
- 模板缩略图可**点击放大**：弹出独立大图窗口，滚轮以光标为锚点缩放、左键拖动平移、
  放大/缩小/适应窗口/1:1 按钮均带 ToolTip，双击或 Esc 关闭（`ImageViewerForm.cs`）。
  尺寸截图仍由数据层记录与校验，但不再占用 TaskPane 高度显示预览。
- 所有 SolidWorks 按钮操作在**主 UI 线程就地同步**执行（Add-in 进程内），
  操作前显示“正在…（SolidWorks 可能短暂无响应）”。**不能**把 SolidWorks API 放到
  `Task.Run`/独立 STA 线程，否则 `OpenDoc6`/`SaveAs3` 会与主线程 UI 泵死锁。
  MCP 是独立进程，COM 由系统 marshal，仍走 `SwComHost` 的 STA 串行线程。
- 底部日志区压缩为**单行**，只显示最新一条消息（含“正在…”状态），不再堆叠历史行，
  也不再叠加独立状态栏；底部尺寸截图预览已移除，为参数表留出更多高度。
- **参数详情只读保护**：未打开零件副本时参数表“值”列只读（灰底提示），只能浏览模板基线值；
  点“打开零件副本”后才可编辑。打开/关闭副本时会同步切换整列的读写状态。
- **3D 按钮下沉**：打开副本、定位尺寸、撤销、保存副本、关闭副本从顶部工具栏移到缩略图右侧的
  下一栏，紧邻标题/元信息；顶部只保留“刷新 / 管理”，2D 与交付按钮仍在参数表下方。
  缩略图+标题+3D 按钮这一头部区高度压缩为 96px（原 116px），把腾出的空间让给参数表。
- TaskPane 顶部新增**管理**按钮，打开独立的“模板与图纸管理”弹窗：
  - **模板管理**：搜索/分类筛选，新增导入（复制源模型/图纸到 `template_lib/parts` 并计算 SHA256），
    编辑编码/名称/分类/状态/路径/摘要，停用与启用，删除台账记录（库文件保留，需二次确认），
    重新校验与修复模型/图纸 SHA256，重新关联库内文件。
  - **新增即自动关联尺寸**：导入零件后会自动打开库内副本，提取全部尺寸并校验每个尺寸是否可被
    `model.Parameter(name)` 定位（可驱动尺寸才记为可编辑），按“草图尺寸优先取前 3 个”标记关键参数，
    写入 `template_param`，并把 `param_level` 从 `basic` 提升为 `full`（参数关联状态），
    使新模板立即可用于主页面的改参/定位/图纸同步。无 SolidWorks 或零件打不开时自动降级，
    保留 `basic` 并提示稍后重试。对已有的 `basic` 模板，可点工具栏 **关联尺寸** 按钮补做。
    关联逻辑在 `TplDirectService.LinkTemplateParams` / `SwDirect.PartLinkSnapshot`，幂等（重建前先清旧关联）。
  - **零件缩略图自动生成**：导入模板与“关联尺寸”都会顺带从 SolidWorks 获取零件预览视图，
    写入 `template_lib/parts/<code>/thumb.png`（PNG）并更新 `thumbnail_path`，主页面缩略图随即刷新。
    优先用 `ISldWorks.GetPreviewBitmapFile` 读取 SLDPRT 内嵌预览位图（无需打开文档、不干扰当前编辑），
    老文件无内嵌预览时回退为打开副本→等轴测→适应窗口→抓图形区。
    SolidWorks 的预览 BMP 是 8 位 RLE 且不带调色板，`SwDirect.RepairPreviewBmp` 会补上
    Windows 默认 256 色表后再转 PNG，避免 GDI+ 把 RLE 数据当色表导致整幅变红。
    缩略图失败不影响尺寸关联；工具栏另有 **缩略图**（单个重抓）与 **补全缩略图**（批量补齐缺失项）按钮，
    模板列表新增“缩略图”列显示 有/无/缺失。
  - **图纸台账**：列出所有带图纸的模板、最近图号、最近同步时间与结果，支持关联/校验/修复图纸、
    清理失效路径、打开图纸目录，并展示最近一次 `drawing_sync_json`。
  - **分类管理**：列出分类编码/名称/排序/引用模板数，支持新增、改名/改编码、删除（有模板引用的
    分类禁止删除）、上移/下移调整显示顺序；模板编辑区“分类”框右侧也有“新建”按钮，可直接
    按名称创建新分类并立即选中，无需切到分类页。
  - 编辑区采用固定行高，模型/图纸路径框与“浏览”按钮齐平；“保存资料”收进浅色操作条。
    路径过长时悬停可查看完整值。弹窗只读写 `templates.db` 与 `template_lib` 内副本，
    不修改源样本目录、不调用 SolidWorks COM。
- 差异检查把“尺寸增删改、新/消失特征、待补插、待删孤儿、标题栏字段变更”写进日志区。
  个别模板的补插尺寸名来自图纸视图标注（含 `@工程图视图N`），无法在零件中定位时会
  记录 `insert_warning` 并跳过补插，继续完成删孤儿/标题栏/保存，不中断同步。

## 2D 同步（M3）

- **副本基线**：图纸副本与零件副本放同一 workspace 目录，SolidWorks 按同目录同名自动重绑；
  仍指向库内路径时用 `ReplaceReferencedDocument` 兜底，并校验所有视图引用都等于零件副本。
  复制前后对主库 part/drawing 双 sha256 校验，主库只读。
- **差异**：模板基线与当前副本对比（尺寸 added/removed/changed、特征 new/gone），
  图纸侧统计 annotated/missing/orphan —— 只对“新调整的特征或尺寸”规划补插，
  原图未标注的尺寸不会被补进来；孤儿（模型已不存在的标注）列入删除计划。
- **应用**：删除孤儿标注（按 视图+注释+模型尺寸 三元组精确定位）→ 临时把计划内尺寸标记“出图”
  并 `InsertModelAnnotations3(..., 32768, ...)` 补插 → 恢复标记 → 把计划外插入项（插入前后
  三元组差集）立即删除 → 标题栏 名称/重量 写图纸自定义属性（`$PRP` 链接重建刷新）→ 保存图纸副本。
  材料/比例本期不动。
- **图号**：插件输入新图号 → 写标题栏“图号” → 另存 `<新图号>.SLDDRW` → 更新台账
  `edit_session.drawing_path/drawing_no`；零件文件名不变。
- **台账**：`drawing_sync_json` 记录最后一次差异/应用的动作摘要；插件“保存副本”同时保存零件与图纸。
- **边界**：SolidWorks 无法自动放置的尺寸（孔向导内部草图、边角/圆角等）会保留在 missing
  并如实报告“未补插”；新增可见特征的实体尺寸可正常补插（实机案例 `D1@M3Extra`）。

## 导入规则（M1，历史数据已入库）

- 只收 `.SLDPRT`（一期零件级）；`.SLDASM` 进 `import_issue`（`assembly_skipped`）。
- 配对：先在零件同目录找同名 `.SLDDRW`，再按“全半角括号/空格归一后的基名”全库匹配；
  仍无则 `drawing_path=NULL`，不阻断导入。
- 复制入库：`template_lib/parts/<安全目录名>/` 保留原始文件名（图纸靠同名引用模型），
  复制前后 SHA256 双校验；打开的是库内副本，源目录只读。
- 参数分级：有驱动尺寸→`full`；只有参考/派生尺寸→`partial`；无尺寸→`dumb`。
- 关键参数与截图：草图尺寸优先，截图底部带 `尺寸名 = 值` 标签；
  选中失败记 `capture_failed` 但不阻断。
- 断点续跑：按 `model_sha256` 去重，重跑跳过已入库文件。
- 失败可解释：每个失败文件写 `import_issue(issue, detail)`，批次统计落 `import_batch.stats_json`。

## 数据

- `template_lib/templates.db`：SQLite（WAL），表结构见设计文档第 4 节，
  另加 `template.source_path`、`param_shot.caption`、`import_issue.detail`。
- `template_lib/parts/<code>/`：模型/图纸 + `shots/*.png` + `thumb.png` + `profile.json`。
- `template_lib/workspace/<user>/...`：Add-in 打开的可编辑副本（可手动清理，不影响台账）。
- 截图记录 `model_sha256`，模型变化后可判定过期并重拍。

## 报告

以下为历史验收记录；对应 Python 脚本已从工作区移除，报告保留供追溯。

- [M1-导入报告-20261214.md](M1-导入报告-20261214.md)：93 个零件配对 100%，导入 20 个，
  379 参数 / 72 张截图，`verify` 20/20。
- [M2-插件与网关报告-20261214.md](M2-插件与网关报告-20261214.md)：旧版网关阶段离线 16/16、
  实机链路 18/18、定位抽样 15/15，以及 Add-in 编译/注册/实机挂载验证。
- [M3-2D同步报告-20261214.md](M3-2D同步报告-20261214.md)：旧版链路实机全链路 35/35、
  改参同步抽样 10/10（100%，未涉标注 0 丢失/0 改动）、新增特征补插与删特征清孤儿各验证、
  图号/标题栏/台账一致、主库 sha256 不变。
- C# 直连改造：`csc` 编译通过；`PaneSmoke.exe` 20 个模板 / 15 行参数 /
  主页面 1 条启用模板 / 12 行参数 / 缩略图与动作区加载全部通过；`ManagerSmoke.exe` 管理弹窗
  3 个页签 / 21 条模板（全部状态）/ 21 条图纸 / 分类列表 PASS；
  `LinkSmoke.exe` 尺寸自动关联 PASS：basic→11 尺寸/3 关键参数/full（约 5 秒，临时库副本）；
  `DirectSmoke.exe` M2+M3 直连链路 PASS（约 13–15 秒/轮，
  含图号另存与关闭）；`live_sw_pane.ps1` 在运行中的 SolidWorks 挂载成功。
- MCP 封装：`D:\AI\MCP\SwDotNetCtrl-Mcp` 暴露 40 个工具（含尺寸关联与缩略图获取），自检与标准 MCP 客户端调用通过。
