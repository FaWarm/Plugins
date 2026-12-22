# SwDotNetCtrl-Mcp

把 `SwTplAddin` 中已经实机验证过的 **.NET 直连 SolidWorks 操作层**封装成 MCP stdio 服务。

- 运行链路：`MCP 客户端 → SwDotNetCtrl-Mcp.exe → TplDirectService/SwDirect → SolidWorks COM`
- 不启动 Python 网关、不读写 Token、不走 HTTP/REST。
- 所有 SolidWorks COM 调用仍固定在 `SwComHost` 的专用 STA 线程串行执行。
- 模板库、SQLite 台账、SHA256 校验、workspace 副本隔离全部复用现有 C# 实现。

## 1. 目录

```text
SwDotNetCtrl-Mcp/
├── build.ps1                  # 编译入口；从 SwTplAddin 同步已验证的直连源码
├── mcp.json                   # MCP 客户端配置示例
├── bin/
│   ├── SwDotNetCtrl-Mcp.exe   # MCP stdio 服务端
│   ├── direct.json            # service_root / library_root
│   └── *.dll                  # SolidWorks Interop + System.Data.SQLite
├── src/
│   ├── Program.cs             # 入口与 --selfcheck
│   ├── McpServer.cs           # JSON-RPC 2.0 stdio 协议层
│   ├── ToolRegistry.cs        # 37 个工具的定义与分发
│   ├── SwDotNetTools.cs       # 工具实现：低层 COM + 模板库服务
│   ├── SwAppStub.cs           # 无 Add-in 进程时的 COM 连接替身
│   └── Direct*.cs / SwDirect.cs / TplDirectService.cs / SwComHost.cs
├── tests/stdio_smoke.jsonl    # 协议冒烟输入
└── logs/tool_calls.jsonl      # 工具调用审计
```

## 2. 编译

前置条件：

- Windows x64，SolidWorks 已安装（本机构建使用 `C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS`）。
- .NET Framework 4.x 的 `csc.exe`：`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`。
- SolidWorks 自带 `System.Data.SQLite.dll` 与 `api\redist\SolidWorks.Interop.*.dll`。

```powershell
powershell -ExecutionPolicy Bypass -File "D:\AI\MCP\SwDotNetCtrl-Mcp\build.ps1"
```

构建脚本会：

1. 从 `02-模板库服务\addin\SwTplAddin` 同步 7 个已验证直连源文件；
2. 以 `/platform:x64` 编译 `SwDotNetCtrl-Mcp.exe`；
3. 复制 Interop 与 SQLite 依赖到 `bin`；
4. 生成 `bin\direct.json`。

自检：

```powershell
& "D:\AI\MCP\SwDotNetCtrl-Mcp\bin\SwDotNetCtrl-Mcp.exe" --selfcheck
```

## 3. 接入 MCP 客户端

使用项目根目录的 `mcp.json`：

```json
{
  "mcpServers": {
    "swdotnetctrl": {
      "command": "D:/AI/MCP/SwDotNetCtrl-Mcp/bin/SwDotNetCtrl-Mcp.exe",
      "args": []
    }
  }
}
```

服务端只通过 stdin/stdout 交换 JSON-RPC 2.0 消息；日志与审计只写 stderr 和 `logs/tool_calls.jsonl`。
SolidWorks 不需要事先由本服务启动，但工具调用前必须已经运行；未运行时 `swdotnet_status` 返回 `connected=false`，不会启动新实例。

## 4. 工具清单（40 个）

### 系统与文档

| 工具 | 说明 |
| --- | --- |
| `swdotnet_server_info` | 服务器版本、配置路径、模板库根、workspace 根、SolidWorks 进程 |
| `swdotnet_status` | SolidWorks 版本、活动文档与类型 |
| `swdotnet_describe_document` | 活动文档标题、路径、类型、保存状态、配置名 |
| `swdotnet_list_documents` | 已打开文档列表并标记活动文档 |
| `swdotnet_open_document` | 打开 workspace 下的 `.sldprt/.sldasm/.slddrw` |
| `swdotnet_activate_document` | 按路径激活已打开文档 |
| `swdotnet_save_document` | 保存活动文档或另存到 workspace |
| `swdotnet_close_document` | 按路径关闭 workspace 文档，`force` 可丢弃修改 |

### 查询与尺寸

| 工具 | 说明 |
| --- | --- |
| `swdotnet_part_snapshot` | 零件尺寸/特征/质量/材料快照 |
| `swdotnet_list_features` | 特征树 |
| `swdotnet_list_dimensions` | 可设置尺寸 |
| `swdotnet_get_mass_properties` | 体积、质量、密度、表面积、质心 |
| `swdotnet_set_dimension` | 改尺寸并读回校验 |
| `swdotnet_locate_dimension` | 进入草图、选中并缩放到尺寸 |

### 图纸低层操作

| 工具 | 说明 |
| --- | --- |
| `swdotnet_drawing_delete_dimensions` | 删除孤儿标注 |
| `swdotnet_mark_dimensions_for_drawing` | 临时标记模型尺寸出图 |
| `swdotnet_restore_dimension_marks` | 恢复出图标记 |
| `swdotnet_drawing_insert_model_dimensions` | 补插标记为出图且尚未标注的尺寸 |
| `swdotnet_drawing_set_info` | 写图纸自定义属性并刷新标题栏 `$PRP` |
| `swdotnet_drawing_save_as` | 图纸另存到 workspace |

### 模板库 M2/M3 服务

| 工具 | 说明 |
| --- | --- |
| `swdotnet_tpl_health` | 模板数、SolidWorks 可达性、运行模式 |
| `swdotnet_tpl_list` | 模板列表，可按 `status` 过滤 |
| `swdotnet_tpl_detail` | 模板详情、参数、图片路径 |
| `swdotnet_tpl_image` | 缩略图/截图，返回 base64 与 mime |
| `swdotnet_tpl_link_dimensions` | 校验并重建模板尺寸关联（`basic`→`full`），自动补零件缩略图 |
| `swdotnet_tpl_capture_thumbnail` | 从 SolidWorks 获取单个零件预览视图，写入 `thumb.png` |
| `swdotnet_tpl_capture_missing_thumbnails` | 批量补全所有缺失缩略图的模板 |
| `swdotnet_tpl_open` | SHA256 校验后打开副本，返回 `session_id` |
| `swdotnet_tpl_session` | 会话台账 |
| `swdotnet_tpl_set_param` | 改参并记录 before/after |
| `swdotnet_tpl_locate` | 定位会话参数 |
| `swdotnet_tpl_undo` | 撤销一次改参 |
| `swdotnet_tpl_save` | 保存零件副本 |
| `swdotnet_tpl_close` | 关闭副本 |
| `swdotnet_tpl_drawing_open` | 打开图纸副本并重定向参考 |
| `swdotnet_tpl_drawing_diff` | 差异计划：删孤儿/补插/标题栏字段 |
| `swdotnet_tpl_drawing_status` | 图纸副本概览 |
| `swdotnet_tpl_drawing_apply` | 应用差异计划并保存图纸 |
| `swdotnet_tpl_drawing_sync_info` | 最近一次同步摘要 |
| `swdotnet_tpl_drawing_save_as` | 按图号另存图纸 |

工具参数均带 JSON Schema；调用 `tools/list` 可获取完整描述。

## 5. 安全边界

- 低层 SolidWorks 写操作（打开/保存/关闭/改参/图纸另存）要求路径位于
  `template_lib/workspace/` 下，避免误改主库模板。
- `swdotnet_tpl_open` 在打开前校验模板文件 SHA256 与台账一致。
- 会话操作会校验“SolidWorks 活动文档 == 会话副本”，不一致会自动激活副本。
- 写操作审计到 `logs/tool_calls.jsonl`；stderr 只用于诊断，不污染 MCP 通道。

## 6. 协议冒烟

```bash
"D:/AI/MCP/SwDotNetCtrl-Mcp/bin/SwDotNetCtrl-Mcp.exe" \
  < "D:/AI/MCP/SwDotNetCtrl-Mcp/tests/stdio_smoke.jsonl" \
  > "D:/AI/MCP/SwDotNetCtrl-Mcp/logs/stdio_smoke.out"
```

本机构建验证结果：

- `initialize` 回显客户端协议版本（原始管道测试用 `2025-06-18`，
  MCP Python 客户端协商为 `2025-11-25`）。
- `tools/list` 返回 40 个工具。
- `swdotnet_server_info` / `swdotnet_tpl_list` / `swdotnet_tpl_health`
  均返回 `isError=false`。
- 模板库读到 20 个模板；当时 SolidWorks 未运行，状态工具正确返回 `connected=false`。
- `tests/mcp_client_smoke.py` 使用标准 MCP 客户端完整跑通
  `initialize → list_tools → call_tool`，退出码 0。

如需实机 M2/M3 测试，先打开 SolidWorks，再按
`swdotnet_tpl_open → swdotnet_tpl_set_param → swdotnet_tpl_drawing_open →
swdotnet_tpl_drawing_diff → swdotnet_tpl_drawing_apply → swdotnet_tpl_drawing_save_as`
顺序调用。
