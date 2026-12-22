# SolidWorks 插件开发参考：DWG 图纸工具与工程图布局

生成日期：2026-12-21  
适用对象：基于 SolidWorks 2022 x64 的工程图插件、DWG/DXF 导出插件、CAD 后处理工具  
参考工程：SwDrawingToolsAddin（图纸工具插件）  
当前包标记：`20261221-0844`  
当前 DLL：397,312 字节，SHA256 `fcb8dc43ed3d9889de586f29df16498a8d22fadbef1241c737e162ae7cd56b2a`

> 本文档面向后续复用开发。内容来自当前交付包的源码、配置、安装脚本、构建脚本、离线包结构与实际验证记录，重点说明“用了什么接口、为什么这样用、哪些坑必须避开”。

---

## 0. 文档使用方式

### 0.1 适用场景

如果你要开发以下类型的工具，可以直接复用本文的架构与接口清单：

- SolidWorks 工程图（SLDDRW）批量/单张导出 DWG
- 对 SolidWorks 标注、注释、形位公差、表格、视图进行只读分析或有限修改
- 用 ACadSharp 在进程内读写 DWG，替代 Python / ezdxf / LibreDWG 外部链
- 复用国标图层、线宽、颜色、字体、标注样式配置体系
- 做 COM 插件的安装、注册、日志、UI 异常可见性、离线包工程化交付

### 0.2 阅读顺序建议

1. 先看第 1 章了解整体链路。
2. 再看第 2、3 章了解插件宿主与 UI 线程模型。
3. 开发具体功能时查第 4 章 SolidWorks API 接口清单与第 5 章服务详解。
4. 配置样式时查第 6 章配置契约。
5. 做 DWG 读写时查第 7 章 ACadSharp 接口与顺序依赖。
6. 打包交付前查第 8、9 章构建、测试、复用清单和踩坑清单。

---

## 1. 系统总览

### 1.1 硬性运行环境

| 项 | 要求 | 说明 |
|---|---|---|
| 操作系统 | Windows 64 位 | SolidWorks 2022 自身要求 |
| SolidWorks | 2022 x64，已安装并激活 | 插件宿主，无法内置 |
| .NET Framework | 4.8 x64 | Win10/11 通常自带；老系统需先安装 |
| 管理员权限 | 安装时建议 | 写 HKLM 自动加载；不提权也能写 HKCU，但可能需在加载项里手动勾选 |
| AutoCAD | 非必需 | 当前版本默认不依赖 AutoCAD |
| Python / ezdxf / pywin32 / LibreDWG | 非必需 | 当前默认走 ACadSharp 进程内后处理；仅手动切回旧链时才需要 |

### 1.2 技术栈

| 层 | 技术 |
|---|---|
| 插件宿主 | .NET Framework 4.8 x64 COM 加载项（`ISwAddin`） |
| UI | WinForms `UserControl` 外壳 + WPF `ElementHost` + WPF 任务窗格 |
| SolidWorks 互操作 | `SolidWorks.Interop.sldworks.dll`、`swconst.dll`、`swpublished.dll` |
| DWG 读写 | ACadSharp 3.8.67（`ACadSharp.dll` + `System.Memory` / `System.Buffers` / `System.Runtime.CompilerServices.Unsafe`） |
| 配置 | JSON（`dwg-style-profile.json`、`template_styles`、`postprocess`） |
| 日志 | 线程安全文件日志 + 静态事件广播到 UI |
| 构建 | MSBuild x64 Debug + `csc.exe` 编译诊断/冒烟程序 |
| 交付 | 自提权 `install.bat` + `install.ps1` + 注册表兜底 `.reg` + 字体/配置/图标/DLL |

### 1.3 代码模块地图

| 目录 | 职责 |
|---|---|
| `Addin/` | COM 入口 `ISwAddin`、任务窗格 COM 外壳 |
| `Views/` | WPF 任务窗格、映射设置窗口、导出进度窗、主题样式 |
| `Models/` | 数据契约：布局、检查、区域、页范围、批量、样式配置模型 |
| `Services/` | 全部业务逻辑：导出、后处理、核验、配置、字体、检查、布局、批量 |
| `Tests/` | 冒烟测试与只读诊断探针（构建脚本逐个编译成 exe） |
| `config/` | 国标样式配置、检查规范说明、映射说明 |
| `tools/` | 历史 Python 脚本（默认路径不再使用，保留作回退参考） |
| `icons/` | 菜单、任务窗格、按钮图标 |
| `workspace/package/` | 离线安装包与清单 |

### 1.4 四条核心链路

#### 1.4.1 插件启动链路

```text
SolidWorks 启动
  → 读取 HKCU/HKLM Addins + CLSID 注册
  → new SwDrawingToolsConnect
  → ConnectToSW(ISldWorks, cookie)
      ├─ FontProvisionService.EnsureAll() 运行时补字体
      ├─ SetAddinCallbackInfo2()
      ├─ AddMenuItem4() 添加“图纸工具(&D)”菜单
      ├─ CreateTaskpaneView3()/CreateTaskpaneView2()
      ├─ AddControl("SwDrawingToolsAddin.Pane")
      └─ ShowView()
  → SwDrawingToolsPane（COM 可见 WinForms 外壳）
  → ElementHost.Child = ToolPaneView（WPF）
```

#### 1.4.2 单张 DWG 导出链路

```text
UI 导出按钮
  → 前置检查：非只读、有未保存改动时询问 Yes/No/Cancel
  → 后台 STA 线程 ResolveWorkerSw()
  → DwgExportService.Export(profile, output, saveApproved, outputName, progress)
      1. 加载 profile，读取图纸比例，生成 active-polish.json
      2. 生成 SW 映射文件 + 运行时映射副本 + 字体映射片段
      3. 保存原图（仅一次）
      4. 同目录建立临时 SLDDRW 副本，OpenDoc6 打开
      5. 临时关闭 EnableGraphicsUpdate，标注分层/替换输出字体
      6. 快照并改写 SW 偏好（映射、字体、线型、版本、NoScale）
      7. SaveAs4 导出 DWG
      8. finally：恢复偏好、关闭副本、删除临时文件、重新激活原图
      9. DwgPostProcessor.Run()：默认 ACadSharp 进程内后处理
      10. DwgVerificationService.Run()：默认 ACadSharp 核验
  → Dispatcher 回填 UI：进度窗 Complete + 告警条/状态/完整日志
```

#### 1.4.3 工程图布局链路

```text
选中视图
  → DimLayoutService.Analyze()
      ├─ DrawingDimensionReader.Read() 读取尺寸与文字
      ├─ ProjectionSession 在临时副本上读 GetPolylines7
      ├─ TextGeometryReader.Read() 读取实际文字框/尺寸线/圆弧
      ├─ AutoLayoutPlanner.Plan() 国标自动分层
      ├─ DimLayoutEngine.Plan() 压线/重叠/避让求解
      └─ CheckRules 查重与单位检查
  → UI DataGrid 预览，勾选
  → DimLayoutService.Apply()：IAnnotation.SetPosition2()
  → Undo() / Save()
```

#### 1.4.4 分析与核验链路

```text
标注检查 DrawingCheckService.Scan()
  → 只读扫描当前页，输出 D01~D07 等问题与人工复核清单
  → 可定位到具体标注并聚焦冲突区域

视图范围 DrawingRegionService.Scan()
  → 纸张/图框/视图本体/标注越界/表区识别

页范围 PageScopeService.Scan()/Analyze()
  → 当前页/指定页/全部页比例读取，分析后恢复原活动页

导出核验 DwgVerificationService.Run()
  → ACadSharp 读回 DWG
  → 实体数/图层数/标注样式数/图层线宽/颜色位编码
  → 写 workspace/export/verify-*.log（唯一 status）
```

---

## 2. 插件宿主与 COM 注册

### 2.1 身份标识

| 项 | 值 |
|---|---|
| 加载项 GUID | `{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}` |
| 任务窗格 GUID | `{E5C1A8F4-6D20-4B73-9A05-1C8F2E4D7B69}` |
| Addin ProgID | `SwDrawingToolsAddin.Connect` |
| Pane ProgID | `SwDrawingToolsAddin.Pane` |
| COM 类 | `SwDrawingToolsAddin.SwDrawingToolsConnect`、`SwDrawingToolsAddin.SwDrawingToolsPane` |
| AssemblyVersion | `1.0.0.0`（COM 注册身份，禁止随意改） |
| AssemblyFileVersion | `1.1.0.0`（构建追踪，可改） |

> 复用要点：COM 注册身份由 `AssemblyVersion` 决定。版本升级时保持 `AssemblyVersion` 不变，用 `AssemblyFileVersion` 或包 stamp 追踪构建，否则旧注册会失效。

### 2.2 `ISwAddin` 实现

`SwDrawingToolsConnect : ISwAddin` 提供：

| 方法 | 作用 |
|---|---|
| `ConnectToSW(object ThisSW, int Cookie)` | 保存宿主引用和 cookie；注册回调；加菜单；创建任务窗格；返回 true |
| `DisconnectFromSW()` | 删除任务窗格、释放 COM 引用、清空静态实例 |
| `ShowToolsPane()` | 显示/复用任务窗格；失败时用 `SendMsgToUser2` 提示 |

`ConnectToSW` 中的关键调用：

- `FontProvisionService.EnsureAll(false)`：运行时补字体，失败不阻断加载。
- `ISldWorks.SetAddinCallbackInfo2(0, this, cookie)`：注册菜单回调。
- `ISldWorks.AddMenuItem4(swDocDRAWING, cookie, "图纸工具(&D)", -1, "ShowToolsPane@SwDrawingToolsAddin", ...)`：仅在工程图文档显示菜单。
- `ISldWorks.CreateTaskpaneView3(icons[], "图纸工具")`：优先用 PNG 多尺寸图标；失败回退 `CreateTaskpaneView2(bmp, ...)`。
- `ITaskpaneView.AddControl(PaneProgId, "")`：加载 COM 可见的 WinForms 外壳。
- `ITaskpaneView.ShowView()`：显示任务窗格。

### 2.3 任务窗格外壳

`SwDrawingToolsPane` 是 `[ComVisible(true)]` 的 `UserControl`：

```csharp
[Guid("E5C1A8F4-6D20-4B73-9A05-1C8F2E4D7B69")]
[ProgId("SwDrawingToolsAddin.Pane")]
public class SwDrawingToolsPane : UserControl
{
    private readonly ElementHost _host;
    private readonly ToolPaneView _view;

    public SwDrawingToolsPane()
    {
        Dock = DockStyle.Fill;
        AutoScaleMode = AutoScaleMode.Dpi;
        _view = new ToolPaneView();
        _host = new ElementHost { Dock = DockStyle.Fill, Child = _view };
        Controls.Add(_host);
    }
}
```

复用要点：SolidWorks 任务窗格原生接受 COM 控件，WPF 不能直接作为 COM 控件加载。用 `ElementHost` 承载 WPF 是最稳的桥接方式。

### 2.4 注册表结构

安装脚本同时写 HKCU 和 HKLM：

| 路径 | 作用 |
|---|---|
| `Software\SolidWorks\Addins\{AddinGuid}` | 加载项开关、标题、描述、图标 |
| `Software\SolidWorks\AddInsStartup\{AddinGuid}` | 启动自动加载 |
| `Software\Classes\CLSID\{AddinGuid}\InprocServer32` | COM 激活，`mscoree.dll` + `RuntimeVersion=v4.0.30319` + `CodeBase` |
| `Software\Classes\CLSID\{PaneGuid}\InprocServer32` | 任务窗格控件激活 |
| `Software\Classes\SwDrawingToolsAddin.Connect` / `.Pane` | ProgID → CLSID 映射 |

`CodeBase` 指向安装目录中的 DLL，不指向 zip 解压位置。安装目录固定为 `%LOCALAPPDATA%\SwDrawingToolsAddin`，路径保持 ASCII，避免 `mscoree` 对中文路径的兼容问题。

### 2.5 安装/卸载脚本要点

**按系统拆成两套脚本 + 智能入口**（Win10 / Win11 控制台行为差异无法用一套 bat 同时满足）：

- `install.bat` / `uninstall.bat`：智能入口，读注册表 `ProductName` 判断系统，`Windows 11` → `*-win11.bat`，`Windows 10` → `*-win10.bat`；读不到产品名时按 `CurrentBuild >= 22000` 兜底。**优先产品名而非构建号**：部分机器产品名是 Win10 但内核构建号是 Win11 段（如本机 `Windows 10 Home China` + build 26200），这类机器表现 Win10 的 conhost 闪烁行为，必须按 Win10 处理。用户也可直接双击带后缀的脚本跳过判断。
- `install-win11.bat` / `uninstall-win11.bat`：令牌检测 `[WindowsPrincipal].IsInRole(Administrator)` + `powershell -Command "Start-Process -FilePath $env:SWDT_BAT -Verb RunAs"` 自动提权。Win11 终端宿主稳定，无闪烁。这是最初验证可行的原始方案。
- `install-win10.bat` / `uninstall-win10.bat`：`fltmc` 检测（返回码 0=管理员，9009 时回退 `net session`）+ **手动提权**——不自动弹 UAC，而是 pause 提示用户右键"以管理员身份运行"或用管理员 PowerShell 跑 `install.ps1`。Win10 传统 conhost 会为每次 powershell.exe 调用弹出/重绘窗口，自动提权无论用 Start-Process 还是 vbs 都会闪窗/闪退，手动提权彻底绕开该进程。

- 通用要点：日志写包目录 `install-log.txt` + `%TEMP%\SwDrawingToolsAddin-install.log`、`-install-ps.log`、`-install-ps-console.log`；检查 `files\install.ps1` / `files\uninstall.ps1`、`files\install-hklm.reg` 是否存在，防止只解压两个 bat；调用 `install.ps1` 后若 HKLM 注册缺失则 `regedit /s install-hklm.reg` 并轮询约 15 秒；所有失败分支 `pause`。

- **踩坑（提权机制演进，务必按此顺序理解）**：
  1. `net session` 判断管理员 → 依赖 LanmanServer 服务，目标机禁用后反复误判并闪窗。
  2. powershell 令牌检测 + `Start-Process -Verb RunAs` → Win11 稳定，但 Win10 每次 `powershell.exe -Command` 都重绘 conhost 窗口。
  3. `wscript + elevate.vbs`（`Shell.Application.ShellExecute "cmd.exe", "/c ...", "", "runas", 1`）→ `wscript` 虽是 GUI 宿主不闪窗口，但 `ShellExecute runas` 启动的提权 cmd 挂到原控制台，原 bat 退出时连带关闭窗口，表现为"提权成功却窗口一闪而过"（日志 `UNINSTALL_OK` 但看不到 pause）；且 vbs 纯 LF 换行也可能解析异常。**已弃用**。
  4. `Start-Process -Verb RunAs` + `-WindowStyle Hidden` → 仍无法根治 Win10 闪退（本机实测仍闪）。
  5. 当前：按系统拆分，Win11 恢复方案 2，Win10 改手动提权。核心结论——**Win10 上不要试图从 bat 自动提权，让用户右键管理员运行是唯一稳定路径**。

`install.ps1` 五步：

1. 递归复制 payload 到 `%LOCALAPPDATA%\SwDrawingToolsAddin`（字体、配置、图标多层目录必须整树复制）。
2. 写 HKCU + HKLM 的 Addins / AddInsStartup / CLSID 注册。
3. 安装缺失字体到用户目录，已存在只补注册不覆盖。
4. 尝试合并 `drawfontmap.txt` 片段（找不到片段时提示首次导出后生成，不失败）。
5. 逐项输出 `OK / MISSING` 验证。

`uninstall.ps1` 五步：

1. 删除 HKCU/HKLM 注册，HKLM 失败时生成 `uninstall-hklm.reg` 兜底。
2. 默认保留字体；`-RemoveFonts` 才删除本包安装的用户级字体。
3. 默认保留 `drawfontmap.txt`；`-RestoreFontMap` 才还原备份。
4. 默认保留安装目录；`-RemoveFiles` 才送回收站，失败则重命名为 `.uninstalled-<时间戳>`。
5. 逐项输出 `REMOVED / PRESENT` 验证。

---

## 3. UI 功能与线程模型

### 3.1 任务窗格结构

`ToolPaneView` 顶部标题 + 三个主选项卡 + 底部状态栏：

| 选项卡 | 主要功能 |
|---|---|
| 尺寸布局 | 分析选中视图、自动布局、应用勾选、撤销、保存、多页分析、隐藏尺寸清理 |
| DWG 导出 | 输出目录、映射设置、当前图纸导出、批量文件导出、批处理报告 |
| 标注检查 | 规则检查、定位问题、导出报告、视图范围识别、辅助视图标记、范围报告 |

### 3.2 尺寸布局页

主要按钮：

- `AnalyzeButton`：分析选中视图的尺寸与压线，结果写入 `DimGrid`。
- `AutoLayoutButton`：按国标自动分层排布，只预览不直接改图。
- `ApplyButton`：应用勾选调整。
- `UndoButton`：撤销本次布局。
- `SaveButton`：保存图纸。
- `LocateDimButton` / `LockButton` / `ToggleAllButton`：定位、锁定、全选。
- `OnlyMoves`：仅显示建议移动与查重项。
- `RemoveHiddenButton`：预览并移除完全隐藏的参考尺寸，需要勾选“允许移除隐藏尺寸”。

布局参数：

| 参数 | 默认 | 含义 |
|---|---|---|
| GapMm | 4 | 分离几乎重合尺寸时保留的最小间隙 |
| MaxMoveMm | 15 | 单个尺寸允许移动上限 |
| MarginMm | 5 | 纸张留边 |
| AutoFirstMm | 7 | 最内层尺寸线到视图轮廓距离 |
| AutoSpacingMm | 7 | 相邻尺寸线间距 |
| AutoMaxMoveMm | 60 | 国标自动分层允许的最大位移 |
| AvoidPadMm | 可配置 | 避让区外扩 |

### 3.3 DWG 导出页

- 输出目录留空时使用源图目录。
- 映射设置打开 `DwgMappingWindow`，修改即时保存。
- 当前图纸导出走后台 STA 线程 + `ExportProgressWindow`。
- 批量页支持多行粘贴路径、添加文件、重试次数、允许保存改动、失败即停止、取消队列、导出批处理报告。
- 导出页已移除长期空置的大结果文本框；结果进入单行实时日志与完整日志文件。

### 3.4 映射设置窗口

`DwgMappingWindow` 选项卡：

| 选项卡 | 可编辑内容 |
|---|---|
| 导出选项 | DWG 版本、字体模式、线型模式、输出字体、使用映射、NoScale（UI 保留但导出固定按图纸比例） |
| 图层/颜色/线型 | 图层名、线色 ACI、文本颜色、文本字体/大字体、字高、宽度因子、倾斜、线型、线宽 |
| 字体映射 | CAD 字体 ↔ Windows 字体、宽度 |
| 实体→图层 | SolidWorks 实体类型到目标图层 |
| 文字/标注样式 | 后处理开关、TrueType/SHX、回退字体、小数位、消零、颜色、文字高度、默认样式名、默认文字样式、归一化开关、几何归层、ByLayer |
| 模板文字样式 | 名称、字体文件、大字体、字高、宽度因子、倾斜角 |
| 模板标注样式 | 全局比例、文字高度、箭头、界线偏移/超出、文字间隙、基线间距、小数位、测量比例、文字样式、箭头块 |
| 模板引线样式 / 模板表格样式 | 引线/表格外观字段 |

### 3.5 底部状态栏与异常可见性

底部三行：

1. `AlertBar`：默认 `Collapsed`，有异常信号时显示红/橙条。
2. 状态文本 + `OpenLogFolderButton`。
3. `LiveLogBox`：单行横向滚动，保留最近 6 条。

关键机制：

- `ToolConfig.Log()` 写文件后触发 `LogPosted` 静态事件。
- `ToolPaneView` 构造时订阅，卸载时取消订阅。
- 非 UI 线程通过 `Dispatcher.BeginInvoke` 切回 UI。
- 含 `[ERROR]` 的日志自动抬到告警条。
- `CollectExportIssues(result)` 从核验状态、恢复失败、消息文本中抽取异常信号：
  - 核验失败
  - `RecoveryFailed`
  - `样式处理失败：` / `导出核验失败：` / `导出清理或恢复失败：`
  - `[ERROR]` 或包含“失败：”
  - 字体映射未合并（非阻断提示，单独呈现）
- 严重失败弹 `MessageBox.Error`；非阻断提示只抬告警条。
- 通过时清告警并显示绿色状态。

### 3.6 线程与 COM 注意事项

- 导出在后台 `Thread` 上运行，`ApartmentState = STA`。
- `ResolveWorkerSw()` 优先复用 `SwDrawingToolsConnect.Instance.SwApp`；否则 `Marshal.GetActiveObject("SldWorks.Application")`；再失败用 `Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"))`。
- 进度窗用 `Show()` + `Owner.IsEnabled = false` 实现视觉模态，不用 `ShowDialog()`，避免阻塞 Dispatcher。
- `ExportProgressWindow` 引用由 `ToolPaneView.LastExportProgressWindow` 静态持有，便于无 WPF Application 的测试进程定位。
- UI 线程只能做轻量前置检查；COM 重活在后台线程，结果通过 `Dispatcher.BeginInvoke` 回填。

---

## 4. SolidWorks API 接口清单

以下接口均来自当前源码实际调用，按对象分类。

### 4.1 插件与宿主

| 接口 | 主要调用 | 用途/注意 |
|---|---|---|
| `ISwAddin` | `ConnectToSW`, `DisconnectFromSW` | COM 插件入口 |
| `ISldWorks` | `ActiveDoc` | 获取当前文档 |
| `ISldWorks` | `SetAddinCallbackInfo2` | 注册菜单回调 |
| `ISldWorks` | `AddMenuItem4` | 添加工程图菜单 |
| `ISldWorks` | `CreateTaskpaneView3` / `CreateTaskpaneView2` | 创建任务窗格，多尺寸图标优先 |
| `ISldWorks` | `SendMsgToUser2` | 弹出 SolidWorks 风格提示 |
| `ISldWorks` | `OpenDoc6` | 打开临时副本，统一 `swOpenDocOptions_Silent` |
| `ISldWorks` | `CloseDoc` | 关闭导出副本/批次工作副本 |
| `ISldWorks` | `ActivateDoc3` | 导出后重新激活原图；先比对路径避免无谓调用 |
| `ISldWorks` | `GetUserPreferenceToggle` / `SetUserPreferenceToggle` | 读写 DXF 映射开关、Don't show map、Use SW layers |
| `ISldWorks` | `GetUserPreferenceIntegerValue` / `SetUserPreferenceIntegerValue` | 读写版本、字体模式、线型模式、NoScale、映射索引 |
| `ISldWorks` | `GetUserPreferenceStringListValue` / `SetUserPreferenceStringListValue` | 读写 DXF 映射文件列表 |
| `ITaskpaneView` | `AddControl`, `ShowView`, `DeleteView` | 任务窗格控件生命周期 |

### 4.2 文档与图纸页

| 接口 | 主要调用 | 用途/注意 |
|---|---|---|
| `ModelDoc2` | `GetType`, `GetPathName`, `GetTitle` | 判断工程图、取路径、日志标题 |
| `ModelDoc2` | `IsOpenedReadOnly`, `GetSaveFlag` | 导出前安全门 |
| `ModelDoc2` | `SaveAs4` | 导出 DWG；只作用在临时副本 |
| `ModelDoc2` | `Save3` | 保存工程图；检查 errors/warnings 与 `GetSaveFlag()` |
| `ModelDoc2` | `ActiveView` → `IModelView.EnableGraphicsUpdate` | 批量赋值 `IAnnotation.Layer` 时关刷新，999 次约 53s → 降 62% |
| `ModelDoc2` | `GraphicsRedraw2` | 恢复图形更新后重绘 |
| `ModelDoc2` | `ClearSelection2`, `ViewZoomTo2`, `ViewZoomToSelection` | 定位标注/问题 |
| `ModelDoc2` | `SelectionManager` | 选中标注、取绘图视图 |
| `ModelDoc2` | `Extension` | `GetPersistReference3`、`DeleteSelection2` |
| `DrawingDoc` | `GetCurrentSheet`, `ActivateSheet`, `GetSheetNames` | 多页分析与恢复活动页 |
| `DrawingDoc` | `GetFirstView` / `IGetFirstView` | 遍历所有视图 |
| `ISheet` | `GetProperties2` | 读取图纸比例，索引 2/3 为分子/分母 |
| `ISheet` | `GetViews` | 读取页内视图 |
| `ISheet` | `GetSize` | 纸张尺寸，单位米 → ×1000 转 mm |
| `ISheet` | `GetName` | 页名 |

### 4.3 视图与标注

| 接口 | 主要调用 | 用途/注意 |
|---|---|---|
| `IView` | `GetAnnotations` | 读取视图内标注 |
| `IView` | `GetDisplayDimensions` | 读取显示尺寸 |
| `IView` | `GetOutline` | 视图外框；兼容 4 元素和 6 元素数组，统一转 mm |
| `IView` | `GetPolylines7` | 投影折线；**禁止对活动图纸直接调用**，见 9.1 |
| `IView` | `GetXform` | 视图中心与比例，映射投影坐标到图纸 mm |
| `IView` | `IGetNextView` | 遍历视图链 |
| `IView` | `Type`, `Name`, `Visible`, `ScaleRatio` | 分类、显示、比例 |
| `IView` | `ReferencedDocument`, `ReferencedConfiguration` | 构造测量身份键 |
| `IAnnotation` | `GetType` | 标注类型码，映射到国标图层 |
| `IAnnotation` | `Layer` | 导出前分层；配合 `swDxfUseSolidworksLayers=true` |
| `IAnnotation` | `Visible` | 隐藏尺寸识别 |
| `IAnnotation` | `GetPosition` / `SetPosition2` | 读取/移动标注，单位米 ↔ mm |
| `IAnnotation` | `GetName`, `Select3` | 唯一定位、选中 |
| `IAnnotation` | `GetAttachedEntities3` | 构造附着实体身份键 |
| `IAnnotation` | `GetTextFormatCount`, `GetTextFormat`, `SetTextFormat`, `GetUseDocTextFormat` | 临时替换/还原字体 |
| `IAnnotation` | `IGetDisplayData` | 读取标注实际显示线/文字/圆弧 |
| `IDisplayDimension` | `GetAnnotation` | 取关联标注 |
| `IDisplayDimension` | `GetDimension2` | 读取尺寸值，已是图纸单位 mm |
| `IDisplayDimension` | `GetText(part)` | 读取显示文字；SW2022 自定义文字在 1~4 分项 |
| `IDisplayDimension` | `GetNameForSelection` | 唯一选择名 |
| `IDisplayDimension` | `Type2`, `OffsetText` | 尺寸类型、是否偏移文字 |
| `IDisplayDimension` | `IsReferenceDim` | 隐藏参考尺寸清理 |
| `DisplayData` | `GetTextCount`, `GetTextAtIndex`, `GetTextPositionAtIndex`, `GetTextAngleAtIndex`, `GetTextHeightAtIndex`, `GetTextInBoxWidthAtIndex` | 实际文字框 |
| `DisplayData` | `GetLineCount`, `GetLineAtIndex3` | 尺寸线/界线/引线线段 |
| `DisplayData` | `GetArcCount`, `GetArcAtIndex` | 圆弧尺寸线 |
| `IDimension` | `FullName` | 测量身份键 |
| `ITextFormat` | `TypeFaceName` | 输出字体替换 |
| `SelectionMgr` | `GetSelectedObjectCount2`, `GetSelectedObject`, `GetSelectedObject6`, `GetSelectedObjectsDrawingView2` | 选中对象与绘图视图核对 |
| `ModelDocExtension` | `GetPersistReference3`, `DeleteSelection2` | 持久化引用与删除选中项 |

### 4.4 常用枚举

| 枚举 | 用途 |
|---|---|
| `swDocumentTypes_e.swDocDRAWING` / `swDocPART` | 文档类型判断 |
| `swSaveAsOptions_e.swSaveAsOptions_Silent` | 静默保存/导出 |
| `swOpenDocOptions_e.swOpenDocOptions_Silent` | 静默打开副本 |
| `swUserPreferenceToggle_e.swDxfMapping`、`swDXFDontShowMap`、`swDxfUseSolidworksLayers` | DXF/DWG 映射偏好 |
| `swUserPreferenceIntegerValue_e.swDxfVersion`、`swDxfOutputFonts`、`swDxfOutputLineStyles`、`swDxfOutputNoScale`、`swDxfMappingFileIndex` | 导出偏好 |
| `swUserPreferenceStringListValue_e.swDxfMappingFiles` | 映射文件路径 |
| `swAnnotationVisibilityState_e.swAnnotationVisible` / `swAnnotationHidden` | 标注可见性 |
| `swDimensionType_e` | 尺寸类型名 |
| `swMessageBoxIcon_e` / `swMessageBoxBtn_e` | SolidWorks 提示框 |

---

## 5. 业务服务详解

### 5.1 `ToolConfig`：路径、日志与事件

职责：

- 统一安装目录：`%LOCALAPPDATA%\SwDrawingToolsAddin`
- 子目录：`config/`、`workspace/`、`workspace/maps/`、`workspace/fonts/`、`workspace/backup/`
- 主配置：`config/dwg-style-profile.json`
- 日志：`workspace/addin.log`，超过 512 KB 轮转为 `addin-yyyyMMdd-HHmmss.log`
- 所有文本读写 UTF-8 无 BOM
- `LogPosted` 事件广播每条日志给 UI

关键契约：

```csharp
public static event Action<string> LogPosted;
public static void Log(string level, string message);
public static void LogError(string context, Exception ex);
```

复用建议：任何插件都应把日志写入固定目录并做轮转；后台线程和 UI 线程并发写日志必须加锁；订阅者异常不能影响日志落盘。

### 5.2 `ToolsJson`：轻量 JSON 读写

提供 `ParseAny`、`Stringify`、`Str`、`Int`、`Num`、`Array`、`Bool`。用途是避免引入额外 JSON 库，同时把配置值类型归一化。

复用建议：配置解析器必须能处理字符串形式的数字（UI 文本框常见），并提供 fallback；手写 JSON 生成器必须能被 `ParseAny` 反序列化，不能只做字符串包含断言。

### 5.3 `DwgProfileService`：配置与 spec

职责：

- 加载/保存 profile，导入/导出模板样式到 UI 模型
- 校验图层、字体、实体映射
- 生成 SW 映射文件所需数据
- `EntityLayers(profile)`：读取 UI 可编辑的“实体→图层”
- `RefreshShxFontFiles(profile)`：扫描本机 SHX 字体库
- `EnsurePolishSpec` / `BuildPolishJson`：生成 `active-polish.json`

`BuildPolishJson` 默认 `text`：

| 键 | 默认值 | 说明 |
|---|---|---|
| font_kind | `ttf` | TrueType 模式 |
| prefer_source_font | true | 源字体非空则保留 |
| compensate_text_height | true | 字高补偿 |
| fallback_fonts | `hyswlongfangsong.ttf`,`simfang.ttf` | 回退字体 |
| font_file | `hyswlongfangsong.ttf` | 主字体 |
| font_display | `汉仪长仿宋体` | 显示名 |
| shx_font | `gbenor.shx` | SHX 模式字体 |
| shx_bigfont | `gbcbig.shx` | SHX 大字体 |
| style_prefix | `SLDTEXTSTYLE` | 原生文字样式前缀 |

`BuildPolishJson` 默认 `dim`：

| 键 | 默认值 | 说明 |
|---|---|---|
| decimals | 2 | 小数位 |
| zero_suppress | 10 | 隐藏多余 0 |
| color_mode | `bylayer` | color_mode 默认；当前 profile 可设 fixed |
| text_color | 2 | 黄色（ACI） |
| text_height | 3.5 | 纸面字高 mm |
| fit_text_height | false | 是否按文字长度调整 |
| decimal_separator | 46 | ASCII 码，字符 `.` |
| linear_unit | 2 | 十进制 |
| style_prefix | `SLDDIMSTYLE` | 原生标注样式前缀 |
| text_style | `SLDTEXTSTYLE0` | 标注引用文字样式 |
| normalize_defaults | true | 归一化默认样式 |
| default_dim_style | `线性标注` | 默认标注样式 |
| default_text_style | `Standard` | 默认文字样式 |
| normalize_dim_styles | `Standard,ISO-25` | 待归一样式名 |
| sync_standard_text_style | true | 同步 Standard 字体 |

关键坑：`decimal_separator` 是 ASCII 码整数，不是字符。解析必须统一走 `DecimalSeparatorFromConfig`：先尝试整数码（0<code<256），否则取字符串首字符。曾因 `Str(...)[0]` 把 `46` 变成 `'4'`，导致 `53.72` 显示 `53472`。

### 5.4 `DwgMappingBuilder`：SW 映射文件与字体片段

生成格式参考 SOLIDWORKS to DXF/DWG Mapping（SW990001）：

```text
[Version]
SW990001

[Layers]
<图层名> = <ACI颜色>, <线型码>

[Entities]
<实体名> = <颜色>, <线型>, <目标图层>

[Colors]
0 -> 0
```

字体片段每行：`<CAD字体> <Windows字体> <宽度>`。

注意：SolidWorks 会重写映射文件的 `[Entities]` 段，只保留最后一条规则。`DwgExportService.BuildRuntimeMap()` 因此给 SW 的是运行时副本，只保留“几何体 → 01粗实线层”，完整映射仍保留在工作区供追溯。

### 5.5 `DwgExportService`：导出主服务

公共入口：

```csharp
ExportResult Export(string profilePath, string outputFolder);
ExportResult Export(string profilePath, string outputFolder, bool saveApproved);
ExportResult Export(string profilePath, string outputFolder, bool saveApproved, string outputName);
ExportResult Export(string profilePath, string outputFolder, bool saveApproved, string outputName, Action<string> progress);
```

流程与关键约束：

1. **前置检查**：活动文档必须是工程图、已保存、非只读；`saveApproved=false` 且仍有未保存改动时直接抛异常。
2. **比例读取**：优先 `ISheet.GetProperties2()`，失败回退 `IView.ScaleRatio`。`factor = denominator / numerator`（1:5 → 5，2:1 → 0.5）。
3. **配置产物**：完整映射、运行时映射、字体片段、active spec。
4. **保存原图**：只在确认后保存一次。
5. **临时副本**：同目录创建 `<base>-dwgtmp-<guid>.slddrw`，保证图纸引用零件的相对路径不变。
6. **关刷新**：临时把 `IModelView.EnableGraphicsUpdate=false`，结尾恢复并 `GraphicsRedraw2()`。
7. **标注分层**：`DrawingLayerService.Apply(exportDoc, entityLayers)`，并采样 `NotePositions`。
8. **字体替换**：`DrawingFontService.Apply(exportDoc, outputFont)`（副本上操作，无需手动还原）。
9. **偏好快照/恢复**：只恢复 `PrefSnapshot.Changed` 中实际改过的项，减少 COM 往返。
10. **NoScale 固定**：`swDxfOutputNoScale=0`，即按图纸比例导出，模型空间保持 1:1 真实尺寸，图框/文字按图纸比例放大。旧 `no_scale` 配置不再允许切到纸面模式。
11. **SaveAs4**：生成 DWG，检查 ok、errors、文件存在且非空。
12. **清理恢复**：恢复偏好、关闭 DWG/临时 SLDDRW、删除临时文件、重新激活原图；任何失败置 `RecoveryFailed=true` 并写日志。
13. **后处理**：`DwgPostProcessor.Run()`。
14. **核验**：`DwgVerificationService.Run()`。
15. **阶段耗时**：全部写入 `result.Stages`。

### 5.6 `DwgPostProcessor`：默认 ACadSharp，旧 Python 回退

默认路径：

```csharp
if (AcadSharpEnabled())
{
    var sharp = AcadSharpDwgProcessor.Process(targetPath, specJson);
    if (sharp.Ok) { result.PolishComplete = true; return; }
}
```

`AcadSharpEnabled()`：默认 true；仅当 `config/depythonize.json` 存在且 `{"acadsharp": false}` 时关闭。

旧 Python 回退仅为兼容性保留：

- 脚本：`tools/polish_dwg.py`
- 解释器顺序：`InstallDir\python\python.exe` → `python` → `py -3`
- UTF-8 契约：`PYTHONIOENCODING=utf-8`、`PYTHONUTF8=1`、标准输出/错误按 UTF-8 解码
- 当前离线包**没有**内置 `python/` 和 `tools/`，因此若手动关闭 ACadSharp 会回退失败。默认配置下不受影响。

### 5.7 `AcadSharpDwgProcessor`：进程内 DWG 后处理

公开入口：`Result Process(string targetPath, string specJson)`。

执行顺序（顺序有依赖，不能随意调整）：

1. `DwgReader` 读取 DWG，收集前 8 条提示。
2. 读 `drawing_scale.factor`。
3. `FrameBounds(doc)`：归层前先算图框 bbox。
4. `RegroupFrameLines`：外框/内框线归层，必须在 `ApplyLayerSpec` 前。
5. `ApplyLayerSpec`：图层颜色、线型、文字颜色、线宽。
6. `ApplyEntities`：实体归层、字体、字高、颜色、ByLayer。
7. `RemoveOffSheetEntities`：删除完全落在图框外的实体。
8. `ApplyTextStyles`：原生文字样式。
9. 对 `SLDDIMSTYLE*` 调 `ApplyDimSpec`。
10. `ApplyTemplateTextStyles`：模板文字样式写入（先于标注样式，因为标注引用文字样式与箭头块）。
11. `ApplyTemplateDimStyles`：模板标注样式写入。
12. `ApplyDrawingScaleVars`：同步 `$DIM*` 变量与 `DIMSCALE/LTSCALE`。
13. `SyncDimStylesToSheetScale`：归一 SW 原生标注样式外观，保留测量语义字段。
14. `ApplyDefaultAnnotationStyles`：默认样式/header 当前样式一并归一。
15. `ApplyLayerTextStyles`：按图层覆盖字体/字高/宽度/倾斜（放在全局之后，图层优先）。
16. `ApplyAnnotationTextColor`：标注文字颜色；必须遍历 `_D*` 块内 TEXT/MTEXT，顶层 `doc.Entities` 看不到。
17. `ApplyLayerTextColors`：图层文本颜色，调用在全局之后。
18. `NormalizeDimensionText`：去尾零。
19. `NormalizeEntityLineType`：实体线型随层。
20. `FixHatchInsertColor`：剖面线 INSERT 随层。
21. `DedupeAnnotationEntities`：重复标注实体清理。
22. `ApplyTableStyles`：表格样式。
23. `DwgWriter` 写 staged 文件。
24. 备份到 `workspace/backup` 并轮转，再覆盖目标 DWG。
25. 无条件清理 staged 临时文件。

复用要点：

- ACadSharp 对象大量使用反射读写属性，绕开版本差异与只读属性限制；跳过 `Name/Handle/Owner` 等身份属性，只读的 `*Name` 用专门写法。
- `LineWeightType`、`Color`、`ZeroHandling`、`CSMath.XYZ` 等类型要按实际版本验证，不要凭旧版 API 猜。
- `CadHeader.CurrentDimensionStyle` 只读，要改 `CurrentDimensionStyleName`。
- 写入前先备份，失败保留原始 DWG 与证据。
- 未知对象提示已中性化为“读取提示：忽略未知非图形对象（不影响导出）”，避免把正常兼容性提示误报为失败。

### 5.8 核验：`DwgVerificationService` / `AcadSharpDwgVerifier`

默认走 ACadSharp 核验；只有 `AcadSharpEnabled()==false` 且默认脚本路径匹配时才走 Python 脚本。

ACadSharp 判据：

- 实体数 > 0
- 图层数 > 0
- 标注样式数 > 0
- 图层线宽与 spec 一致，容差 0.006 mm
- 标注样式 `dimclrd/dimclre/dimclrt` 色索引在 0~256
- 输出 `VERIFY_OK entities=... layers=... dimstyles=... entitylw=...`

证据文件：`workspace/export/verify-<guid>.log`，JSON 中只写一次 `status`：

- 成功：`"status": "passed"`
- 失败：`"status": "failed"` + `"error"`

历史坑：曾先写 `failed` 再追加 `passed`，导致 JSON 有两个 status；已改为最终唯一写入。

核验失败不覆盖 DWG、不自动重试，保留产物和证据供人工复核。

### 5.9 `BatchExportService`：批量导出

- 顺序处理，每张图独立计时与失败隔离。
- 工作副本：`MakeWorkCopy()` 在同目录生成唯一文件名，避免 SW 拒绝同名文档，也避免改用户当前打开的原件。
- 单张仍走 `DwgExportService.Export(..., saveApproved:false, ...)`，不绕过安全门。
- 取消是协作式：当前图导出结束后生效，不中途破坏文档状态。
- `MaxRetries`、`SaveDirty`、`StopOnError` 可配置。
- 状态：成功、验证失败、部分成功、失败、取消。
- 报告：`BatchReport.ToText()` / `WriteReport()`。

### 5.10 `DrawingLayerService`：标注分层

把 SW 标注类型码映射到国标图层：

| 类型码 | 标注类型 | 目标图层 |
|---|---|---|
| 1 | 装饰螺纹线 | 02细实线层 |
| 2/3/4 | 基准/尺寸 | 08标注层 |
| 5 | 形位公差 | 08标注层 |
| 6 | 注释 | 11文本层 |
| 7/8/9/10 | 符号/焊接/销钉 | 08标注层 |
| 11 | 多转折引线 | 09参考引线层 |
| 12 | 块 | 01粗实线层 |
| 13/15 | 中心符号线/中心线 | 05中心线层 |
| 14/18 | 表格注解/修订云 | 11文本层 |
| 19 | PMI | 08标注层 |

`NotePositions` 采样 `swNote` 与 `swGTol` 的文字、锚点、实际字高、字体和逐段文字；坐标单位米、图纸坐标；GTol 用 `GetTextPoint()`（框左上角），Note 用 `GetPosition()`。

### 5.11 `DrawingFontService`：临时字体替换

遍历所有视图的 `IAnnotation`，对每个 `ITextFormat` 设置 `TypeFaceName`，再 `SetTextFormat(index,false,format)`。记录 `UsedDocumentFormat` 与原字体，支持还原。导出在副本上操作，因此不用逐项还原也可保证原图不变。

### 5.12 `FontMapInstaller` 与 `FontProvisionService`

`FontMapInstaller`：

- `DefaultFontMapPath` = `<SW 安装目录>\data\drawfontmap.txt`
- `CheckWriteCondition()` 先探测可写性和备份目录，再决定是否合并。
- `Apply()` 幂等去重（按 `CAD字体|Windows字体`），追加前备份原文件到 `workspace/backup/drawfontmap.original.txt`。
- 失败返回可读原因，不阻断导出。

`FontProvisionService`：

- 从 `fonts/font-manifest.json` 读清单。
- 检查注册表 HKCU/HKLM Fonts + 系统/用户字体目录。
- 缺失才复制到 `%LOCALAPPDATA%\Microsoft\Windows\Fonts` 并写 HKCU 注册。
- 已存在只补注册，不覆盖被 FontCache/Office/CAD 占用的文件。
- 失败不抛异常，插件加载时兜底调用一次。

### 5.13 布局与检查服务

| 服务 | 职责 |
|---|---|
| `DimLayoutService` | 分析、应用、撤销、定位、锁定、保存、清理隐藏尺寸；`CurrentSheet()` 统一取页名 |
| `AutoLayoutPlanner` | 国标自动分层：小尺寸在内、大尺寸在外、平行尺寸线等距；只处理外部水平/竖直线性尺寸 |
| `DimLayoutEngine` | 压线/重叠/避让求解；`CanPlace()` 综合判断文字框越界、避让区、邻视图、图线、文字重叠 |
| `CheckRules` | D01 文字重叠、C01 重复标注、A05 单位、D02 交叉、D03 间距等规则 |
| `DrawingCheckService` | 扫描当前页，输出问题与人工复核清单，支持定位 |
| `DrawingRegionService` | 识别纸张、图框、视图本体、标注越界、表区，分类辅助视图 |
| `PageScopeService` | 当前页/指定页/全部页扫描与分析，结束后恢复原活动页 |
| `AvoidanceService` | 表区、符号说明、邻视图标注避让区；用反射容忍版本差异 |
| `TemplateCells` | 从模板图框线识别表格单元格 |
| `LayoutSpace` | 投影折线映射、线段/圆弧几何、避让与聚焦框 |
| `DrawingDimensionReader` | 尺寸文字、值、身份键、视图外框读取 |
| `TextGeometryReader` | 实际文字框、尺寸线、圆弧读取；锚点换算 |
| `ProjectionSession` | 在临时副本上读 `GetPolylines7`，避免破坏活动图纸缓存 |

### 5.14 数据模型

| 模型 | 关键内容 |
|---|---|
| `LayoutOptions` / `DimItem` / `LayoutReport` | 布局参数、尺寸项、分析结果、撤销项 |
| `CheckOptions` / `CheckIssue` / `CheckReport` | 检查规则、问题、统计 |
| `RegionOptions` / `RegionRect` / `ViewRegion` / `RegionReport` | 范围识别 |
| `PageScopeSpec` / `SheetPageInfo` / `PageReport` | 页范围与比例 |
| `BatchOptions` / `BatchSource` / `BatchItemResult` / `BatchReport` | 批量任务与报告 |
| `FontMapRow` / `LayerMapRow` / `EntityMapRow` / `DimStyleRow` / `TextStyleRow` 等 | 配置 UI 可编辑行，`INotifyPropertyChanged` 自动保存 |
| `ExportResult` | 输出路径、映射/字体片段、核验状态、证据、阶段耗时、消息、恢复失败标记 |

---

## 6. 配置契约

### 6.1 Profile 顶层结构

```text
name
profile_id
standard
source_spec / source_sha256 / extracted_at
line_width_group
export
lines
layers[]
linetypes[]
styles[]
dimstyles[]
entities[]
fonts[]
text
dimension_terminals
notes[]
postprocess
template_styles
```

### 6.2 layers[] 字段

| 字段 | 含义 |
|---|---|
| name | 图层全名，必须用全名而非短名索引器 |
| color | ACI 颜色 0~255 |
| linetype | 线型名，如 Continuous / HIDDEN / CENTER |
| lineweight | 线宽 mm |
| text_color | 文字颜色 ACI，256=随层；缺省按图层语义推导 |
| text_font / text_bigfont | 文字字体/大字体，空串=继承 |
| text_height / text_width | 字高/宽度因子，0=继承 |
| text_oblique | 倾斜角，-999=继承哨兵；0=显式正体 |

### 6.3 `drawing_scale` 语义

```json
"drawing_scale": { "numerator": 1, "denominator": 5, "factor": 5 }
```

- `factor = denominator / numerator`
- 1:5 → 5；2:1 → 0.5
- `DIMSCALE`、`LTSCALE`、标注样式 `dimscale` 同步为该 factor
- `$DIMTXT` 是纸面字高，不能再乘比例
- 实体字高 = 配置字高 × 图纸比例

### 6.4 `template_styles`

包含：

- `text_styles[]`：模板文字样式，当前配置 12 个
- `dim_styles[]`：模板标注样式，当前配置 17 个
- `leader_styles[]`、`table_styles[]`
- `arrow_blocks`：箭头块 `_Open30` / `_Oblique`，缺失时补建
- `default_text_style` / `default_dim_style` / `default_leader_style` / `default_table_style`
- `sync_dimscale_to_sheet`
- `dim_styles_source` / `dim_styles_effective_source` / `dim_styles_effective_at`

当前默认：

- `default_dim_style = "线性标注"`
- `default_text_style = "Standard"`
- `normalize_defaults = true`
- `sync_standard_text_style = true`

### 6.5 配置一致性要求

人工标注与导出标注一致，必须同时满足：

1. header 当前标注样式改为默认样式。
2. 全部 `SLDDIMSTYLE*` 的文字样式引用统一。
3. `STANDARD` 文字样式字体改为 TTF。
4. 模板文字/标注样式覆盖缺失项。
5. `$DIM*` 变量 72 项同步到当前标注样式。
6. 图层配置在全局默认之后应用，保证图层优先。

---

## 7. ACadSharp 接口清单

| 类型 | 用途 |
|---|---|
| `CadDocument` | DWG 文档根 |
| `DwgReader` | 读取 DWG，`OnNotification` 收集提示 |
| `DwgWriter` | 写 staged DWG，`OnNotification` 收集提示 |
| `NotificationEventArgs` | 读取/写入提示 |
| `Entity` | 实体基类；线型、颜色、线宽、图层 |
| `Layer` | 图层表项；颜色、线型、线宽 |
| `TextStyle` | 文字样式；字体、大字体、字高、宽度、倾斜 |
| `DimensionStyle` | 标注样式；`dimtxt/dimasz/dimexo/dimexe/dimgap/dimdli/dimdec/dimlfac/dimtxsty/dimblk/dimldrblk` 等 |
| `BlockRecord` | 块表记录；箭头块与 `_D*` 关联块 |
| `Color` | ACI 颜色 |
| `LineWeightType` | 线宽枚举；与 mm 双向换算 |
| `ZeroHandling` | 消零策略 |
| `CSMath.XYZ` | 点坐标结构；注意是 struct |

复用要点：

- 读取和写入都要 staged 文件，成功后再备份+覆盖。
- 反射复制属性时跳过身份属性，处理只读 `*Name`。
- 块内实体必须遍历 `doc.BlockRecords`，否则标注文字颜色会丢。
- 去重签名需包含实体类型、图层、坐标、文字，避免误删。
- 核验写 JSON 时只写一次 status，保证可解析。

---

## 8. 构建、测试与打包

### 8.1 构建

只能用 PowerShell 调构建脚本：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

`build.ps1` 做：

1. 找 MSBuild（VS2022 Community 或 VS18 Community）。
2. `MSBuild /t:Build /p:Configuration=Debug /p:Platform=x64`。
3. 用 `csc.exe` 编译 `Tests/` 下所有冒烟与诊断程序。
4. 复制 SW Interop DLL 到 `bin/`。
5. 复制 `config/`、`tools/`、`icons/` 到 `bin/`。

项目设置：

- `TargetFrameworkVersion = v4.8`
- `PlatformTarget = x64`
- `LangVersion = 5`
- `OutputType = Library`

### 8.2 测试类别

| 类别 | 代表程序 | 作用 |
|---|---|---|
| 核心冒烟 | `CoreSmoke`、`AcadSharpSmoke` | 配置、spec、ACadSharp 读写基本闭环 |
| UI 冒烟 | `PaneSmoke`、`PaneLive`、`LiveSmoke` | 按钮、日志框、告警条、导出结果迁移 |
| 导出/批量 | `BatchProbe`、`MultiSheetProbe`、`PageScopeProbe` | 批量、多页、页范围 |
| 几何/布局 | `FrameDiag`、`LayoutProbe`、`RegionProbe`、`TextProbe` | 图框、布局、范围、文字 |
| 样式/颜色 | `StyleDumpDiag`、`DimColorDiag`、`PolishSpecDiag`、`ReflectDiag` | 样式 dump、颜色、spec、反射 |
| API 探针 | `SwApiProbe`、`CadApiProbe`、`BlockApiProbe`、`RawExportProbe` | 只读诊断 SolidWorks/ACadSharp 行为 |

### 8.3 离线包结构

```text
SwDrawingToolsAddin-Setup/
├─ install.bat                 安装智能入口（按系统转发）
├─ uninstall.bat               卸载智能入口（按系统转发）
├─ install-win11.bat           安装 - Win11 版（令牌检测 + 自动提权）
├─ uninstall-win11.bat         卸载 - Win11 版
├─ install-win10.bat           安装 - Win10 版（fltmc + 手动提权，不闪窗）
├─ uninstall-win10.bat         卸载 - Win10 版
└─ files/
   ├─ install.ps1
   ├─ install-hklm.reg
   ├─ uninstall.ps1
   ├─ uninstall-hklm.reg
   ├─ 使用说明.md
   ├─ manifest.json
   └─ payload/
      ├─ SwDrawingToolsAddin.dll
      ├─ ACadSharp.dll
      ├─ System.Memory.dll / System.Buffers.dll / System.Runtime.CompilerServices.Unsafe.dll
      ├─ SolidWorks.Interop.*.dll
      ├─ config/
      ├─ fonts/
      └─ icons/
```

`使用说明.md` 已修正早前“内置 Python/LibreDWG”的过时描述，与当前 payload（无 `python/` / `tools/`、默认 ACadSharp 进程内处理）一致。

### 8.4 打包校验

打包脚本逻辑：

- 读 `manifest.json`，按固定顺序写 zip。
- 根目录只允许 `install.bat`、`uninstall.bat`、`install-win10.bat`、`uninstall-win10.bat`、`install-win11.bat`、`uninstall-win11.bat`。
- `manifest.json` 紧跟 `files/install.ps1`。
- 逐文件校验 SHA256 与字节数。
- 校验 DLL 哈希与 `dll_sha256` 一致。
- 输出 `VERIFY_OK`。

当前包：

- 57 个 zip 条目
- 44,803,049 字节
- 56 个 manifest 文件，0 不一致

---

## 9. 复用指南与踩坑清单

### 9.1 高风险 API：只读也可能破坏文档

`IView.GetPolylines7` 对活动图纸调用会破坏视图几何缓存。表现：保存后 SLDDRW 体积缩水，局部视图轮廓在 DWG 与下次打开时丢失，重绘/重建均不可恢复；`GetSaveFlag()` 仍可能是 false，无法作为安全判据。

解决方案：`ProjectionSession`

- 在同目录创建临时副本，保证零件相对路径可解析。
- 在副本上打开并遍历所有 Sheet/View，收集视图。
- 读取投影线后立即切回原图。
- 作用域结束关闭并删除副本。
- 嵌套调用复用外层会话；无会话时用已记录的宿主临时打开一次性副本。

任何“只读诊断”COM API 都应先验证调用前后文件哈希/实体数不变。

### 9.2 显式属性未必是渲染真相

- `IAnnotation.Layer` 赋值后，必须 `swDxfUseSolidworksLayers=true` 才能在导出中保留。
- `LineWeight=-1` 是 ByLayer，不是线宽丢失。
- 标注文字颜色看 `_D*` 块内 TEXT/MTEXT，不是 `DIMSTYLE.dimclrt`。
- `align_point` 非默认时覆盖 `insert`。
- `dimclrt/dimclrd/dimclre` 显式色覆盖图层色。
- `$DIMTXT` 是纸面字高，不能乘比例。

### 9.3 配置值类型与单位契约

- `decimal_separator=46` 是 ASCII 码 `.`，不是字符 `'4'`。
- `text_oblique=-999` 表示继承，0 表示显式正体。
- 字高/宽度 0 表示继承。
- 颜色 256 = ByLayer，0 = ByBlock。
- SolidWorks 坐标单位是米，内部几何计算统一换算为 mm。
- 图纸比例三值必须分清：真实尺寸、放大几何、标注显示。

### 9.4 性能

- 999 次 `IAnnotation.Layer` 赋值触发重绘约 53 秒；用 `EnableGraphicsUpdate=false` 包裹，端到端降约 62%。
- 偏好恢复只恢复实际改过的项，减少无效 COM 往返。
- 临时副本方案消除 `CloseDoc(DWG)+OpenDoc6(原图)` 两个最慢 COM 往返。
- 执行慢时先加分阶段 `Stopwatch`，不要猜瓶颈。

### 9.5 COM 与部署

- `AssemblyVersion` 保持 `1.0.0.0`，否则注册身份失效。
- DLL 被占用时用时间戳副本 + 改 `CodeBase` 指向，不强行删除。
- 安装前确认 SLDWORKS 进程真正退出。
- 提权按系统分两套：Win11 用 powershell `IsInRole` 检测 + `Start-Process -Verb RunAs` 自动提权；Win10 用 `fltmc` 检测 + 手动提权（右键管理员运行）。智能入口优先按 `ProductName` 选版本，避免"产品名 Win10 / 内核 Win11"的机器误判。
- 不要在 Win10 上从 bat 自动提权：`Start-Process`、`wscript + elevate.vbs`、加 `-WindowStyle Hidden` 都实测仍会闪窗/闪退；唯一稳定路径是让用户右键管理员运行。
- 不要用 `net session`（依赖 LanmanServer）；不要用 `wscript + elevate.vbs` 的 ShellExecute runas——提权 cmd 挂原控制台导致窗口一闪而过。
- 中文路径用环境变量传；bat 保持 ASCII-only + CRLF。
- `.reg` 每次安装按实际路径重写。
- HKLM 失败时提供 `.reg` 手动合并兜底。

### 9.6 失败必须可观测

- 核验失败保留 DWG + 证据，不静默通过。
- 脚本缺失/超时/无 `VERIFY_OK` 一律 Failed。
- 非阻断提示与失败分开呈现。
- 后台异常必须抬到 UI 告警条，不能只写日志。
- 日志轮转失败降级为覆盖写，不静默丢日志。
- 证据 JSON 中 status 必须唯一。

### 9.7 交付包

- 改包内脚本后必须重算 manifest 哈希并按旧条目顺序 repack。
- 三处 DLL 哈希对账：源码产物、包内 payload、manifest。
- 从包内 verify，而不是从源码目录 verify。
- stamp 与已安装 DLL 哈希同步。
- 交付包是独立副本；改源码不等于改交付。

### 9.8 其他通用坑

- WPF `Style` 带 `HasItems=False → Collapsed` trigger，换 Style 时不能丢。
- 可编辑表格不要套空表隐藏逻辑。
- `ShowDialog()` 阻塞 Dispatcher；用 `Show()` + `Owner.IsEnabled=false`。
- 无 WPF Application 的测试进程 `Application.Current` 为 null，跨程序集钩子要 public static。
- CSV/JSON 生成器必须能被下游解析器真正解析，不能只查字符串包含。
- 手写配置生成器要做反序列化 selfcheck。

---

## 10. 给新插件的最小复用清单

1. 确定 COM 身份：GUID、ProgID、稳定 `AssemblyVersion`。
2. 实现 `ISwAddin`，注册回调、菜单、任务窗格。
3. 用 WinForms `UserControl` + `ElementHost` 承载 WPF。
4. 建立固定安装目录与 UTF-8 日志/配置体系。
5. 所有 COM 重活放后台 STA 线程，结果 Dispatcher 回填。
6. 对会写文档的操作做前置检查：类型、只读、未保存、路径。
7. 任何临时副本与源图同目录，保证相对引用可解析。
8. 偏好/全局文件修改必须快照、幂等、可恢复、失败可观测。
9. 读取投影几何必须在临时副本上做。
10. 导出后必须独立核验，失败保留证据。
11. 配置值显式契约：类型、单位、哨兵、继承语义。
12. 打包前做哈希对账与从包内校验。

---

## 附录 A：接口速查表

| 场景 | 首选对象/方法 |
|---|---|
| 插件加载 | `ISwAddin.ConnectToSW` |
| 菜单 | `ISldWorks.AddMenuItem4` |
| 任务窗格 | `ISldWorks.CreateTaskpaneView3` + `ITaskpaneView.AddControl` |
| 当前文档 | `ISldWorks.ActiveDoc` |
| 打开/关闭副本 | `ISldWorks.OpenDoc6` / `CloseDoc` |
| 激活原图 | `ISldWorks.ActivateDoc3` |
| 导出 DWG | `ModelDoc2.SaveAs4` |
| 保存工程图 | `ModelDoc2.Save3` |
| 图纸比例 | `ISheet.GetProperties2` → `IView.ScaleRatio` |
| 视图遍历 | `DrawingDoc.IGetFirstView` + `IView.IGetNextView` |
| 尺寸读取 | `IView.GetDisplayDimensions` → `IDisplayDimension` |
| 标注文字 | `IDisplayDimension.GetText(1..4)` → `DisplayData.GetTextAtIndex` |
| 标注移动 | `IAnnotation.SetPosition2` |
| 标注分层 | `IAnnotation.Layer` + `swDxfUseSolidworksLayers=true` |
| 字体替换 | `ITextFormat.TypeFaceName` + `IAnnotation.SetTextFormat` |
| 投影几何（安全） | `ProjectionSession.TryReadPolylines` → `IView.GetPolylines7` |
| 实际线/弧 | `DisplayData.GetLineAtIndex3` / `GetArcAtIndex` |
| 选择定位 | `IAnnotation.Select3` + `ModelDoc2.ViewZoomTo2` |
| DWG 读写 | `DwgReader` / `DwgWriter` |
| DWG 核验 | `AcadSharpDwgVerifier.Verify` |
| UI 告警 | `ToolConfig.LogPosted` + `AlertBar` |

## 附录 B：当前包已知不一致

| 项 | 文档/代码说法 | 实际包 | 影响 |
|---|---|---|---|
| `使用说明.md` 构建日期 | 2026-12-17 | 包 stamp `20261221-0844` | 仅文档过期 |
| Python/LibreDWG | 说明称内置 | payload 无 `python/` 与 `tools/` | 默认 ACadSharp 路径不受影响；手动关闭 ACadSharp 会回退失败 |
| 版本号 | manifest `version=2026-12-18` | 构建/包 stamp 为 2026-12-21 | 建议下次打包同步 |
| `no_scale` 配置 | UI 仍保留 | 导出固定 `NoScale=0` | 保留字段仅为兼容旧配置，不生效 |

---

**结论**：当前插件的核心价值不在于某个单独 API，而在于把“COM 安全操作 → 配置契约 → 进程内 DWG 后处理 → 独立核验 → 异常可见 → 可校验离线包”串成了一条闭环。后续开发其他 SolidWorks/CAD 插件时，优先复用这套链路与清单，而不是从零试错。
