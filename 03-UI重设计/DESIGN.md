# 模板库工作台 · 交互重设计契约

-  Audience / job：机械设计工程师，在 SolidWorks 内反复执行「选模板 → 打开副本 → 改关键尺寸 → 出图同步 → 交付」。
-  Scope：TaskPane 主面板（窄 ~280px / 宽 ~440px）+ 模板与图纸管理弹窗（宽 ~1100px）。本阶段只产出交互原型，不改动项目代码。
-  Evidence：现有截图 `pane_smoke.png` / `manager_smoke.png` / `manager_drawing_smoke.png` / `manager_category_smoke.png`，源码 `SwTplPane.cs`、`LibraryManagerForm.cs`，以及 README 中记录的布局演进。
-  Consequential assumptions：面板宽度仍由 SolidWorks 控制；所有 SolidWorks 操作仍在主 UI 线程同步执行；本原型用模拟数据，不代表真实性能或授权状态。
-  Confirmed decisions（2026-12-15 人工确认）：①四阶段不可跳步，每阶段确认后自动进入下一阶段；②保留同步前差异预览；③参数按 sketch/特征分组、每组默认折叠、人工展开修改；④模板源提升为管理窗一级分区、图纸台账去掉裸 JSON；⑤四个管理分区均提供批量操作；⑥重构目标改为 WPF 呈现（WinForms 外壳承载）。

## 1. Visual Theme
层级顺序：**当前对象（选中模板 + 会话状态）→ 当前阶段的主操作 → 参数/差异内容 → 全局入口（管理/刷新）→ 状态反馈**。
密度 compact（窄面板）到 balanced（管理窗），不采用营销式大标题或卡片嵌套。观察（现状）：双工具栏 + 彩色分组 chip + 列表/详情分栏，层级平铺、状态靠单行日志暗示；分组颜色（3D 蓝 / 2D 青 / 交付 琥珀）无系统含义。提案：中性底 + 单一蓝强调；分组用文字 + 间距，不用彩色 chip；阶段用可见的编号步骤条；状态用语义色 + 图标 + 文案，不靠颜色单独表达。无品牌资产可复用，采用临时文字标识「模板工作台」，不发明 logo。

## 2. Color Palette
| Role | CSS var | Value | Usage |
| --- | --- | --- | --- |
| canvas | --canvas | #F1F5F9 | 面板背景 |
| surface | --surface | #FFFFFF | 卡片/表格/输入框 |
| surface-2 | --surface-2 | #F8FAFC | 分区底纹、只读格 |
| border | --border | #E2E8F0 | 分隔线 |
| border-strong | --border-strong | #CBD5E1 | 控件边框 |
| text-primary | --text-1 | #0F172A | 标题、值 |
| text-secondary | --text-2 | #475569 | 说明、标签 |
| text-tertiary | --text-3 | #64748B | 元数据 |
| primary | --primary | #2563EB | 主操作填充/焦点环 |
| primary-hover | --primary-hover | #1D4ED8 | hover/active |
| primary-soft | --primary-soft | #EFF6FF | 阶段激活底 |
| success | --success | #15803D | 成功、已保存 |
| warning | --warning | #B45309 | 部分失败、未保存 |
| danger | --danger | #DC2626 | 删除、错误 |
| info | --info | #1D4ED8 | 提示、进行中 |
语义状态都用「图标 + 文字 + 色彩」三重编码。对比度：正文 #0F172A on #FFFFFF ≈ 16:1；#475569 on #FFFFFF ≈ 7.5:1；白字 on #2563EB ≈ 5.2:1（均为已知配色的估算，未逐项仪器测量，落地时需复核）。

## 3. Typography
-  Family：`"Microsoft YaHei UI", "Segoe UI", system-ui, sans-serif`；数值/编码用 `tabular-nums`。无第三方字体依赖、无授权负担。
-  Roles（窄面板基础 13px，管理窗 14px）：标题 15/600/1.3；分区标题 13/600/1.4；正文/控件 13/400-500/1.5；数值 13/600 tabular；元数据 12/400/1.4。
-  字距统一 0；编码（D1@草图1）与路径等长文本用省略号 + title/悬停全文，不截断关键值；CJK 与 Latin 混排不机械加空格。

## 4. Component Styles
-  Button：高 32（窄）/34（宽），圆角 6，主按钮填充蓝、次按钮描边、危险按钮文字红；禁用态降透明并保留可读标签。
-  Pill / Badge：圆角 999，12px，图标 + 文字；状态色 + 文案（如「已连接」「未保存」）。
-  Stepper：4 段，只作状态指示、不可点击跳转；状态 = 完成(勾) / 当前(蓝底) / 未到(灰)。步骤条下方常驻规则说明「不可跳步，确认后自动推进」。
-  ParamGroup：按 `profile.json → dimensions[].sketch`（无 sketch 时回退到 `feature`）分组；每组默认折叠，头部显示项数 / 已改数 / 派生只读标记，展开后才是可编辑输入；切模板时重置为全折叠。
-  ParamRow：参数名 / 值输入 / 单位 / 行内「定位」图标按钮；改动值加左侧强调条 + 「已改 X→Y」标记；派生参数只读 + 锁图标说明；未开副本时全部只读。
-  DiffCard：保留差异预览；计数组（尺寸变更/补插/删除/标题栏）+ 可勾选动作预览；确认后写入并自动推进，结果态为成功/部分成功横幅。
-  BatchBar（管理窗）：每个分区表头上方固定「全选 + 已选 N/M + 分区相关批量按钮」；默认禁用批量按钮直到有勾选；删除/移除类批量操作二次确认并点名数量与后果；模板批量启用/停用直接改变台账状态。
-  Table（管理窗）：首列复选框 + 固定表头 + 状态徽标 + 行选中态；空态插画留白 + 明确下一步。
-  Dialog：遮罩 + 1100px 面板，圆角 8，轻投影；危险确认需点名对象与后果。
-  Tooltip：说明性微文案（阶段规则、分组规则、字段说明、批量提示）默认不直接占据页面，收进 `title` / info 图标悬停提示；状态、错误、结果与危险警告仍直接可见。

## 5. Layout
-  TaskPane：`Header(身份+连接态+管理)` → `Stepper` → `ContextCard(当前模板)` → `StageContent` → `StatusBar`。窄：单列纵向；宽：上下文卡与内容可两列。分隔用间距/浅色分区，不用彩色 chip。
-  阶段内容：①模板列表（搜索 + 分类/源筛选 + 卡片）→ 确认模板并打开工作副本 → ②参数（按草图/特征分组、默认折叠、展开修改、应用/保存/确认并继续）→ ③图纸（差异预览 → 可勾选 → 确认同步并继续）→ ④交付（图号 + 目录 + 文件名预览 → 确认交付）。每阶段确认后才推进，确认状态可见于步骤条。
-  Manager：`左侧导航(模板/图纸台账/分类/模板源)` + `工具条(主操作靠右，长尾收进「更多」)` + `批量条(全选/已选/批量动作)` + `数据表` + `右侧检查器`；图纸台账用结构化同步详情替代裸 JSON（保留「查看原始 JSON」折叠）。
-  Spacing：4 / 8 / 12 / 16 / 24；内容区 padding 16（宽）/12（窄）。

## 6. Depth And Elevation
仅弹窗、下拉菜单、toast 使用投影（0 8px 24px rgba(15,23,42,.16)）；常态面板用 1px 边框与浅色分区，不用层叠卡片或装饰阴影。

## 7. Cautions
-  禁止：彩色分组 chip 制造伪语义、所有操作同权重、删除与保存同视觉、裸 JSON 直出、状态只放容易被忽略的日志行、图标按钮无文字/无 aria-label。
-  禁止：把 SolidWorks 操作放进异步线程（死锁历史）；本原型仅演示交互，不得据此声称已连接或已测性能。
-  已定：阶段 2/3 不允许跳过；无关联图纸的模板不能走完四阶段流程，阶段 1 确认时即阻止并说明原因。
-  风险：批量删除/移除只改台账，不删磁盘文件；必须在确认文案中写明。批量启用/停用会改变模板可选性，需要即时刷新 TaskPane 列表。

## 8. Responsive Behavior
-  280px：单列、步骤条压缩为序号 + 短名、上下文卡纵向、参数行允许换行、主操作吸底。
-  440px：上下文与内容局部两列，搜索/筛选同行。
-  Manager 1100px：左导航 + 表 + 检查器三栏；<900px 时检查器下移、长尾按钮进「更多」。
-  键盘：Tab 焦点环可见、Esc 关闭弹窗、Enter 触发主搜索；reduced-motion 下去除过渡。加载/空/错误/成功/恢复态均在原型中可触发。

## 9. Agent Prompt Guide
实现时按本契约的 token 与九章顺序落地：先搭阶段外壳与状态模型（单一状态源，含 `confirmed[4]` 推进门），再做参数/差异/交付三段内容与状态反馈，最后接回 `TplDirectService` 既有方法（`OpenTemplate/SetParam/Locate/Undo/Save/DrawingDiff/DrawingApply/SaveAsToFolder` 与 Manager 的源/分类/图纸维护），保持同步调用语义。验收清单：四阶段只能由确认动作推进、点击步骤条无效；参数每组默认折叠、切模板重置；每步具备默认/悬停/焦点/禁用/加载/成功/错误/空态；窄 280 与宽 440 均不截断关键值；管理窗四分区可切换、筛选生效、全选/勾选/批量操作生效、危险操作二次确认；状态反馈语义化且可恢复。当前验证状态：交互原型静态自检 + 浏览器预览截图；真实 SolidWorks 交互与可访问性尚未执行，需在重构后补测。

## 10. 技术承载（WPF 路线，2026-12-15 确认）
-  结论：可行。SolidWorks `ITaskpaneView.AddControl` 需要一个 COM 可见的 WinForms `UserControl`，因此采用 **WinForms 外壳 `SwTplPaneHost : UserControl` + `ElementHost` 承载 WPF `TaskPaneView`**；管理窗改为 WPF `Window`，由宿主在 STA 线程 `ShowDialog()`。
-  本机证据：`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\{PresentationFramework,PresentationCore,WindowsBase,WindowsFormsIntegration}.dll` 均存在；`C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\` 也有对应引用程序集。
-  构建约束：当前 `build.ps1` 用 `csc.exe` 直接编译，不编译 XAML；重构时要么改为 MSBuild/WPF 项目，要么用纯代码构建 WPF 可视化树（推荐后者以保留现有 csc/smoke 链路）。需在 `build.ps1` 的 `$refs` 中追加上述四个 WPF 程序集，并为 `PaneSmoke/ManagerSmoke` 提供 WPF/STA 启动路径。
-  注册表不变：TaskPane 控件 ProgID/CLSID 仍指向 `SwTplAddin.SwTplPane`（改为 ElementHost 外壳类，ProgID 与 GUID 保持兼容），`SwTplConnect` 入口与安装脚本无需改 GUID。
-  主要风险：WPF `Application.Current`/资源字典在 SolidWorks 进程内的初始化、`ElementHost` 的焦点与键盘传递、DPI 缩放、模态窗口的 owner、smoke 测试从 WinForms 控件改为 WPF 元素。先用最小 ElementHost 探针在真实 SolidWorks 中验证，再迁移 UI。
-  视觉契约不变：第 1–9 章的 token、组件、状态与交互规则原样适用于 WPF 实现；不要用 WPF 默认主题覆盖本契约。

## 11. 重构落地清单（2026-12-15 完成）
代码已按本契约重构，改动集中在 `02-模板库服务/addin/SwTplAddin/`：
- 新增 WPF 视图层：`WpfTheme.cs`（主题 token / 控件工厂 / tooltip）、`TaskPaneView.cs`（四阶段工作台，单一状态源 + confirmed[4] 推进门）、`ManagerData.cs`（从旧管理窗抽出的纯数据层，SQL/路径工具逐条复用）、`ManagerWindow.cs` + `ManagerWindow.Views.cs` + `ManagerWindow.Views2.cs`（WPF 管理窗四分区 + 批量条 + 二次确认 + 图纸台账结构化详情）。
- 改写 `SwTplPane.cs` 为 COM 外壳（UserControl + ElementHost 承载 TaskPaneView），**GUID `B3C9F1D2-…` / ProgID `SwTplAddin.SwTplPane` 与旧版完全一致**，install 脚本与注册表 GUID 未改。
- `build.ps1` 追加 System.Xaml + 四个 WPF 引用程序集与六个新源文件；保持 csc 直编译与五个 smoke exe。
- 管理窗入口 `LibraryManagerForm`（WinForms 旧实现）保留在源码中作回退，但 TaskPaneView 已改为打开 WPF `ManagerWindow`。
- smoke 适配：`PaneSmoke` 走 WPF/ElementHost 路径 + `TaskPaneView` 公开驱动面 + 无 SW 时抑制弹窗降级；`ManagerSmoke` 用 WPF 公开面 + `RenderTargetBitmap` 截图。

### 验证结果（2026-12-15）
- 编译：`build.ps1` 全绿，SwTplAddin.dll + 5 个 smoke exe 均生成。
- 无 SolidWorks 环境：ManagerSmoke 4 分区 / 23 模板 / 23 图纸 / 2 分类 / 1 源 / 路径校验全 PASS；PaneSmoke 模板加载 / 阶段门控 / 错误语义可见 PASS。
- 真实 SolidWorks 2022：`install.ps1` 部署后重启，`live_sw_pane.ps1` 截图确认 TaskPane 渲染为 WPF 四阶段工作台（ElementHost 焦点/DPI/COM 连接正常）；PaneSmoke 走通打开副本→改参→图纸差异自动推进（0→1→2）；DirectSmoke 全链路 PASS（open/set/locate/undo/save/drawing diff/apply/save-as/close，11.4s）；LinkSmoke PASS（11 参数 / 3 关键 / level=full）。
- 部署方式：`install.ps1` 把 bin 下所有 DLL 复制到 `%LOCALAPPDATA%\SwTplAddin`，WPF 程序集由 GAC 解析无需随附；升级 DLL 被占用时须先关闭 SolidWorks。
- 遗留：可访问性（键盘 Tab 顺序、屏幕阅读器）未做仪器化测试；交付阶段（阶段 3 SaveAsToFolder）在 smoke 中未自动跑到（PaneSmoke 到阶段 2 截图即止），但 DirectSmoke 已验证 SaveAsToFolder 服务方法本身可用。

## 12. 真实页面二次布局优化（2026-12-15 下午）
在真实截图复核后，对 WPF 页面做了显示与布局再优化；交互契约（四阶段门控、不可跳步、差异预览、默认折叠、四分区批量）不变。

### 12.1 TaskPane 四阶段工作台
- 步骤条由按 `ScrollViewer.ActualWidth` 估算宽度改为 `UniformGrid` 四等分，随面板宽度真实铺满；步骤提示统一走主题 tooltip。
- 新增 360px 窄/宽断点：跨断点才重排，避免输入过程中因尺寸抖动丢焦点。窄面板阶段 1 操作条为「三等分次按钮 + 整行主按钮」，宽面板保持四按钮同行。
- 状态栏改为可换行文本 + 全文 tooltip，长错误不再被单行省略；另存目录输入框改为星号 + 浏览按钮，路径全文进 tooltip。
- 模板卡片/上下文卡：编码单独成行，名称仅在与编码不同时显示，避免真实数据里「编码＝名称」造成重复；参数标题显示总数与已改数，说明文案全部进 tooltip。
- 差异预览勾选框与同步按钮补充 tooltip / 整行宽度，错误与结果仍直接可见。

### 12.2 管理窗四分区
- `<1120px` 时检查器由右侧分栏改为表格下方分栏；宽窗左右分栏，窄窗上下分栏，避免表格被检查器挤到只剩半屏。
- 表格列改为权重星号 + 最小宽度；模板管理把「模型/图纸/缩略图」三列合并为可扫读的「文件」短标记，完整状态在行 tooltip 与检查器中；图纸台账、分类管理、模板源尾部列不再被挤出视口。
- 批量选择以 DataGrid 选中项为唯一真源，「全选」调用 `SelectAll/UnselectAll`；0 勾选时除「校验文件/路径校验」外批量按钮禁用，已选计数与实际选中一致。
- 图纸检查器改为结构化「图号 / 时间 / 结果」字段，原始 JSON 仅保留折叠查看；说明性文案进 tooltip。模板检查器路径改为多行并可 tooltip 查看全文。
- 管理窗状态栏同步支持换行与全文 tooltip。

### 12.3 弹窗
- 错误/警告/二次确认从 WinForms `MessageBox` 改为 WPF `TplMessageWindow`：语义图标、可换行正文、滚动长文本、明确主按钮；危险确认仍点名对象与后果。日志落盘行为不变。

### 12.4 验证
- `build.ps1` 编译通过；仅保留 3 个既有未使用字段警告（`_drawingOpened`、`_sourceMode`、`_filterSource`）。
- `ManagerSmoke` PASS：4 分区 / 23 模板 / 18 图纸台账 / 2 分类 / 1 模板源 / 路径校验通过；四分区新截图显示尾部列与批量状态均可见。
- `PaneSmoke` PASS：打开带图纸模板 → 12/10 参数 → 改参 → 图纸差异，阶段 0→1→2 自动推进；窄 320px 阶段 0 截图确认步骤条、筛选、卡片与主按钮不溢出。
- 冒烟驱动增强：`SmokeOpenFirstWithDrawing()` 会跳过无图纸模板并依次尝试未打开的模板；重复冒烟若 SolidWorks 仍保留同名工作副本，打开会被服务层按设计拦截，这属于文档占用而非 UI 回归。窄阶段 1 的两行操作条已按断点实现，但未在本次重复冒烟中再次截图验证。

## 13. 工程化：XAML 化与 Visual Studio 解决方案（2026-12-15 晚）
应「要在 VS 里手动编辑、生成式 UI 易出错」的诉求，把此前纯 C# 拼控件页面改为真正的 XAML + code-behind，并新增 sln/csproj。

### 13.1 工程结构
- 新增 `SwTplAddin.sln` + `SwTplAddin.csproj`：.NET Framework 4.8 / x64 WPF 类库，VS2022 可直接打开、可视化编辑 XAML、编译调试。GUID/ProgID/CLSID 与注册表保持一致，COM 注册脚本无需改动。
- 构建链切换：`build.ps1` 由直接调用编译器改为调用 MSBuild 编译含 XAML 的 csproj；5 个冒烟程序仍用编译器单独编译，但改为引用编好的 `SwTplAddin.dll`（不再重复编译全部源码）。一键更新安装.bat 调用链不变。
- XAML 页面：
  - `Theme.xaml`：颜色/字体/按钮/输入框/卡片/表格/批量条样式（资源字典）。
  - `TaskPaneView.xaml`：四阶段工作台骨架 + 模板卡片/参数行/参数分组/上下文卡 DataTemplate；C# 仅保留状态机与服务调用。
  - `ManagerWindow.xaml`：主框架（四分区导航 + 内容宿主 + 状态栏）。
  - `TemplatesView.xaml` / `DrawingView.xaml` / `CategoryView.xaml` / `SourceView.xaml`：四个分区各自独立 UserControl，表格列、批量条、检查器全部写在 XAML；数据填充与事件在各自 code-behind。
  - `TplMessageWindow.xaml`：错误/警告/确认弹窗。
- `ViewOptions.cs`：CategoryOpt / StatusOpt 下拉选项共享类型。

### 13.2 数据绑定
- 模板卡片列表用 `ObservableCollection` + DataTemplate 绑定；参数行用 `ParamVm(INotifyPropertyChanged)` 绑定 Value/DisplayName/Hint/BoxBorder，派生尺寸只读由 IsReadOnly 绑定；参数组用 Expander + 嵌套 ItemsControl；四个分区表格列用字典索引器绑定语法 `{Binding [key]}`。
- 交互契约不变：四阶段不可跳步、确认后自动推进、差异预览勾选、参数按草图分组默认折叠、四分区批量操作、说明性文案进 tooltip。

### 13.3 迁移中的修正
- WPF 根元素在 Resources 合并字典生效前解析 StaticResource 会失败 → 背景色改到内部 Grid；Grid 无 FontFamily 属性 → 字体统一由各控件样式提供。
- DataGrid 字段名 `Grid` 与类型名冲突 → 改名 `TemplateGrid`；按钮内混排 Segoe MDL2 图标在 UiFont 下显示方框 → 去掉装饰图标，仅保留纯文字（说明进 tooltip）。
- `x:Name` 与 C# 属性 `StatusText` 冲突 → 控件改名 `StatusLabel`。

### 13.4 验证
- MSBuild + XAML 标记编译通过，0 警告。
- `ManagerSmoke` PASS：4 分区、行数、勾选列、检查器编辑控件、分类新建/保存状态机、带图纸导入（`drawing_path` 确实写入）全部通过；四分区截图渲染正常。
- `PaneSmoke` PASS：阶段门控、无 SW 错误可见、阶段推进断言通过；截图确认步骤条/卡片/按钮/状态栏无溢出。
- 遗留：真实 SolidWorks 中需关闭 SW 后重新运行一键更新安装.bat 部署新 DLL，才能在插件面板看到 XAML 版本。
