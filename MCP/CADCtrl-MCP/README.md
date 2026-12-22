# CADCtrl MCP

Windows 上通过 COM 控制 AutoCAD 的 MCP 服务器。整合了 `D:\AI\MCP\AutoCAD` 的踩坑经验与 `D:\AI\MCP\CAD-MCP` 的工程结构，提供 51 个工具、结构化输出、全链路日志（含分工具 JSONL 审计），并针对中文版 AutoCAD / SHX 字体 / 布局差异做了专门加固。

## 特性

- **稳定优先**
  - 所有 COM 调用串行化到单一 STA 线程（`cadctrl/com_executor.py`），避免 pywin32 跨线程崩溃
  - 调用级重试：`RPC_E_CALL_REJECTED`、SaveAs 瞬时错误、pywin32 动态 dispatch 的 `Open.Close`/`AttributeError`
  - 死连接自动复位；撤销标记按工具调用分组（一次工具调用 = 一个 UNDO 组）
  - 冷启动脚本禁用 FILEDIA/CMDDIA，并带后台弹窗清理线程（缺失字体、许可、恢复提示等）
- **功能全面**：绘图 / 标注 / 编辑 / 阵列 / 查询 / 图层 / 文字样式 / 图块 / 多文档 / 保存校验 / PNG 出图 / 截图 / 实体 JSON 导出 / 命令直通 / LISP
- **结构化输出**：所有工具返回 Pydantic 模型，MCP 客户端可直接拿到 structuredContent
- **日志齐全**：轮转文本日志 + 每工具一行 JSONL + faulthandler 原生崩溃记录 + 协议层请求日志

## 环境要求

- Windows 10/11
- Python ≥ 3.10（本机验证：3.15.2）
- AutoCAD 2004+（COM ProgID 自动探测；兼容浩辰/中望，需改 `cad.type`）
- 依赖：`mcp>=2.3,<3`、`pywin32`、`pydantic>=2`、`Pillow`

```bash
pip install -r requirements.txt
```

## 运行

```bash
# stdio（MCP 客户端拉起）
python run_server.py

# Streamable HTTP 调试
python run_server.py --transport streamable-http --port 8730
```

MCP 客户端配置（路径按本机实际情况替换，必须用绝对路径）：

```json
{
  "mcpServers": {
    "cadctrl": {
      "command": "C:\\Users\\<you>\\AppData\\Local\\Programs\\Python\\Python315\\python.exe",
      "args": ["D:\\AI\\MCP\\CADCtrl-MCP\\run_server.py"],
      "env": { "PYTHONIOENCODING": "utf-8" }
    }
  }
}
```

或者安装后使用入口脚本：

```bash
pip install -e .
cadctrl-mcp
```

> 首次工具调用会自动连接或冷启动 CAD，冷启动约 20~40 秒。`cad.visible=false` 时以隐藏方式启动；隐藏模式下命令行交互有差异，优先用 `_` 前缀英文命令。

## 自检与冒烟测试

```bash
# 离线自检：工具注册、协议链路、JSONL 审计日志（不需要 AutoCAD）
python tools/selfcheck.py

# 真实冒烟：冷启动 → 绘图 → 真值框 → PNG → 保存 → JSON → 截图 → 清理
python tools/smoke_test.py
```

`smoke_test.py` 的安全策略：若 CAD 已在运行且打开了用户图纸，直接跳过不修改；仅冷启动自己创建的实例时，测试后关闭文档并退出 CAD。

## 工具清单（51 个）

| 类别 | 工具 | 说明 |
|---|---|---|
| 绘图 | `cad_draw_line` | 直线 |
| | `cad_draw_polyline` | 多段线（可闭合） |
| | `cad_draw_circle` / `cad_draw_arc` / `cad_draw_ellipse` | 圆 / 圆弧 / 椭圆 |
| | `cad_draw_rectangle` / `cad_draw_point` | 矩形 / 点 |
| | `cad_draw_text` / `cad_draw_mtext` | 单行 / 多行文字（支持文字样式） |
| | `cad_draw_hatch` | 填充（ANSI31/SOLID 等） |
| 标注 | `cad_add_dimension` | 对齐/线性/直径/半径/角度 |
| 编辑 | `cad_move_entity` / `cad_copy_entity` / `cad_rotate_entity` / `cad_scale_entity` | 移动/复制/旋转/缩放 |
| | `cad_mirror_entity` / `cad_offset_entity` | 镜像 / 偏移 |
| | `cad_array_linear_entity` / `cad_array_polar_entity` | 线性 / 环形阵列 |
| | `cad_erase_entity` / `cad_explode_entity` | 删除 / 分解 |
| | `cad_undo` / `cad_redo` | 撤销 / 重做 |
| 查询 | `cad_list_entities` | 实时列实体（可按类型过滤、含可选 bbox） |
| | `cad_get_entity_properties` | 实体详细属性（含 GetBoundingBox） |
| | `cad_get_entity_bbox` | 仅取真值框 |
| | `cad_list_layers` / `cad_list_blocks` | 图层 / 图块 |
| | `cad_get_drawing_info` | 图纸概况（类型统计、范围、已打开文档） |
| | `cad_get_system_variable` | 读系统变量 |
| 图层 | `cad_create_layer` / `cad_set_current_layer` / `cad_set_layer_properties` | 建层/切层/改属性 |
| 文字样式 | `cad_create_text_style` | SHX 字体 + 大字体（gbcbig.shx） |
| 图块 | `cad_create_block` / `cad_insert_block` | 图块定义 / 插入 |
| 文档 | `cad_new_drawing` / `cad_open_drawing` / `cad_activate_drawing` / `cad_list_open_drawings` | 新建/打开/切换/列表 |
| | `cad_save_drawing` / `cad_close_drawing` | 保存（校验落盘）/ 关闭 |
| | `cad_zoom_extents` / `cad_plot_png` / `cad_screenshot` | 缩放全图 / PNG 出图 / 窗口截图 |
| | `cad_export_entities_json` | 实体 + 真值框导出 JSON |
| 命令直通 | `cad_send_command` / `cad_evaluate_lisp` / `cad_run_script` | 命令行 / LISP / .scr |
| 系统 | `cad_set_system_variable` | 写系统变量 |
| 自检 | `cad_server_info` | 版本、依赖、配置、日志、ProgID、连接状态 |

MCP 资源：`drawing://current`（当前文档实时统计）；提示词：`cad-assistant`。

## 日志与排障

日志默认在项目 `logs/`（可用环境变量 `CADCTRL_LOG_DIR` 覆盖）：

| 文件 | 内容 |
|---|---|
| `logs/cadctrl.log` | 主日志（轮转 10MB×5）：连接、ProgID、每个工具耗时与结果摘要 |
| `logs/tool_calls.jsonl` | 每工具一行 JSON：`ts/tool/duration_ms/ok/args/result/error` |
| `logs/fatal.log` | faulthandler 原生崩溃栈（COM/驱动崩溃时使用） |

排障顺序：

1. 调用 `cad_server_info`：确认 pywin32、日志路径、acad.exe、候选 ProgID、是否已连接
2. 看主日志最后的 ERROR 与连接失败明细（每个 ProgID 的失败原因）
3. 需要定位单个调用：`grep cad_draw_line logs/tool_calls.jsonl` 或
   `jq 'select(.ok==false)' logs/tool_calls.jsonl`
4. 原生崩溃查 `logs/fatal.log`

常见问题：

| 现象 | 处理 |
|---|---|
| 工具报“CAD 未运行且自动启动失败” | 检查 `cad.acad_exe` 路径；查看日志中 ProgID 尝试记录 |
| `RPC_E_CALL_REJECTED` 持续出现 | CAD 有未处理的模态窗口，插件后台的弹窗清理线程会处理；必要时手动点掉 |
| 连接到了错误/旧实例 | 设 `cad.kill_existing_on_start=true`（会强杀 acad.exe，谨慎）或手动关闭旧进程 |
| 中文显示为问号 | 文字样式需同时设置 `big_font_file=gbcbig.shx` |
| PNG 空白/过小 | 确认 `cad.plot_device` 的 PC3 存在；首次绘图会自动预热 |
| 保存 DXF 无报错但无文件 | 已按格式码保存并校验文件尺寸/时间，详见 PITFALLS |

## 配置（config.json）

| 键 | 默认 | 说明 |
|---|---|---|
| `server.transport` | `stdio` | `stdio` 或 `streamable-http` |
| `server.host/port` | `127.0.0.1:8730` | HTTP 模式监听地址 |
| `cad.type` | `AUTOCAD` | `AUTOCAD` / `GCAD` / `ZWCAD` |
| `cad.progid` | 空 | 手动指定 ProgID，优先级最高 |
| `cad.visible` | `true` | CAD 窗口可见 |
| `cad.startup_wait_time` | `20` | 冷启动等待秒数 |
| `cad.command_delay` | `0.5` | 命令间隔秒数 |
| `cad.kill_existing_on_start` | `false` | 启动前强杀已有 CAD（危险，默认关） |
| `cad.cold_start` | `true` | 允许脚本冷启动（`acad.exe /s /b`） |
| `cad.dismiss_popups` | `true` | 后台清理缺失字体/许可等弹窗（不会点“保存”） |
| `cad.plot_device` | `PublishToWeb PNG.pc3` | PNG 绘图仪 |
| `cad.allow_pngout` | `false` | 允许回退 `_PNGOUT`（部分环境会阻塞） |
| `logging.*` | 见文件 | 日志级别、目录、轮转大小 |
| `output.directory` | `./output` | 默认输出目录（相对项目根） |

## 已知限制

- 不支持同时用本服务与别的 CAD MCP 操作同一张图（COM 状态会互相干扰）
- PDF 导出未封装：不同版本的打印机与语言差异大，建议用 `cad_send_command` 执行 `EXPORTPDF` 或走 `DWG To PDF.pc3`
- `PlotToFile` 每个文档的首次调用会忽略 layout 设置，代码已内置一次预热绘制（约 +3 秒）
- `_PNGOUT` 在本机 AutoCAD 2021 上出现过命令阻塞，默认禁用
- 仅支持模型空间（Model）操作；图纸空间视口操作未封装

## 目录结构

```
CADCtrl-MCP/
├── cadctrl/
│   ├── server.py        # MCPServer、51 个工具、资源、提示词、协议日志
│   ├── controller.py    # COM 控制器（绘图/编辑/查询/保存/出图）
│   ├── com_executor.py  # STA 单线程执行器
│   ├── com_utils.py     # 重试与错误分类
│   ├── winutil.py       # 进程/窗口/弹窗/截图
│   ├── logging_setup.py # 日志、JSONL 审计、faulthandler
│   ├── config.py        # 配置加载（环境变量 → 项目 → 包内）
│   ├── models.py        # 结构化输出模型
│   └── colors.py        # 颜色名 → ACI
├── tools/
│   ├── selfcheck.py     # 离线自检
│   └── smoke_test.py    # 真实 CAD 冒烟
├── docs/PITFALLS.md     # 踩坑与解法
├── logs/                # 运行日志（自动创建）
└── run_server.py        # MCP 客户端入口
```
