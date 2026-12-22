# AutoCAD COM 踩坑清单与 CADCtrl 的解法

来源：`D:\AI\MCP\AutoCAD` 项目实践记录、`CAD-MCP` 运行经验，以及本服务开发过程中的实测问题。每条给出症状、根因与代码位置。

## 1. 启动弹窗阻塞 COM

- 症状：`Dispatch` 后调用任意方法卡死或抛 `RPC_E_CALL_REJECTED`（-2147418111）；常见于缺失字体、图形修复、许可证、教育版提示。
- 根因：AutoCAD 主线程被模态对话框占据，COM 调用被拒绝。
- 解法：
  - 连接前先禁用对话框：冷启动脚本写入 `FILEDIA 0` / `CMDDIA 0`（`controller._cold_start`、`_init_environment`）
  - 后台 `PopupDismisser` 线程持续扫描标题含“警告/缺失/字体/SHX/许可/Recovery”等的窗口并点“确定”（`winutil.py`）
  - 白名单刻意排除“保存/Save”关键字，绝不代替用户保存
  - 调用级重试覆盖 `RPC_E_CALL_REJECTED`（`com_utils.call_with_retry`）

## 2. FILEDIA / CMDDIA 未关闭导致命令停在对话框

- 症状：`SendCommand` 后无输出、超时；打开/保存弹文件选择框。
- 解法：连接成功后立即执行 `FILEDIA 0 CMDDIA 0`；出图前再次设置（`plot_png`）。

## 3. 坐标参数 VARIANT 类型错误

- 症状：`AddLine` 报类型不匹配；传入 `(x,y,z)` tuple 无效。
- 根因：AutoCAD COM 要求 `VT_ARRAY | VT_R8` 的 SafeArray。
- 解法：统一 `_pt()` 生成 `VARIANT(VT_ARRAY|VT_R8, [x,y,z])`；读回坐标用 `pythoncom.unpack_variant` 兜底（`controller._unpack_point`）。

## 4. 文字样式必须走 `-STYLE` 命令行

- 症状：通过 `TextStyles.Add` 设置字体后中文/符号仍不对；`FontFile` 读回为空。
- 解法：`-STYLE 名称 字体 [大字体] 高度 1.0 0 N N N` 命令行创建，再读回校验并 API 兜底（`controller.create_text_style`）。

## 5. SHX 中文需要大字体

- 症状：中文变成 `?` 或方块。
- 根因：只设 `FontFile=gbenor.shx`，缺少 `BigFontFile=gbcbig.shx`。
- 解法：`create_text_style(name, font_file, big_font_file="gbcbig.shx")` 同时写入两个属性。

## 6. 特殊符号（GDT）用控制码

- 症状：⊥ ⌀ ± 等符号显示异常或丢失。
- 解法：SHX 文本用 `%%c`（直径）、`%%p`（±）、`%%d`（°）；GDT 符号字体用 `gdt.shx`。

## 7. 出图黑底/空白/裁剪

- 症状：`_PNGOUT` 输出黑底、空白，或按 1:1 贴边裁剪。
- 根因与解法：
  - 黑底：先 `-ZOOM E` 再出图（历史方案）
  - **`_PNGOUT` 在本机 AutoCAD 2021 会阻塞命令**：保存过一次图纸后再发 `_PNGOUT`，AutoCAD 主线程进入忙等，COM 全部拒绝。默认禁用（`cad.allow_pngout=false`）
  - 现方案：`Plot.PlotToFile(path, "PublishToWeb PNG.pc3")`，设置 `PlotType=1`（范围）、`CenterPlot=True`、`StandardScale=0`（适配纸张）
  - **首次 PlotToFile 会忽略 layout 设置**（按设备默认 1:1 出图）：每个文档先向临时文件预热一次，再正式出图（`controller.plot_png` 的 `_plot_warmed`）
  - 切换文档（新建/打开/激活/关闭）时重置预热标记

## 8. SaveAs 保存 DXF 静默失败

- 症状：`SaveAs` 不报错，但目标文件不存在或为空。
- 根因：格式参数用错（如把 DWG 码用于 DXF），或目标被其他文档占用。
- 解法：
  - 按扩展名映射格式码：DXF 2013 = 61，DWG 2018 = 64（`_DWG_FORMAT_CODES` / `_DXF_FORMAT_CODES`）
  - 依次尝试“新→旧”格式码，最后尝试省略格式码
  - 保存后校验：文件存在、`size > 100`、`mtime` 严格大于保存前（`controller.save_drawing`）
  - 保存前检查目标是否被其他打开文档占用（`_check_target_not_occupied`）

## 9. 不要与其他 CAD MCP 共用同一张图

- 症状：两个 MCP 交替操作后实体句柄失效、图面错乱。
- 根因：两边各自持有 COM 状态和撤销栈。
- 解法：同一时间只使用一个控制端；切换前关闭文档或重启 CAD。

## 10. 隐藏模式（Visible=False）下命令差异

- 症状：隐藏 CAD 时部分命令不执行。
- 解法：隐藏模式只用 `_` 前缀英文命令；复杂交互改用 COM 方法与 `PlotToFile`。

## 11. Ground Truth 获取

- PDF 文字层最稳（矢量、无抗锯齿），适合做 OCR/NLP 训练标注。
- 图形真值框直接 `GetBoundingBox`（`cad_get_entity_bbox`），返回 `[minX,minY,maxX,maxY]`，注意 DIMENSION 的 bbox 包含标注文字与箭头。
- 批量导出用 `cad_export_entities_json`，每个实体带 `bbox` 与按类型属性。

## 12. 连接旧进程 / 冷启动

- 症状：`DispatchEx` 连不上、连到残留进程、或阻塞。
- 解法：
  - 先 `GetActiveObject`，再 `Dispatch`，最后才冷启动 `acad.exe /s /nologo /pl /b <script.scr>`
  - 冷启动轮询 `GetActiveObject`，超时 `startup_wait_time + dismiss_timeout`
  - 只有显式配置 `kill_existing_on_start=true` 才强杀已有进程
  - `reset_connection()` 在死亡 HRESULT（-2147417848 / -2147023174）后自动清空连接

## 13. pywin32 动态 dispatch 的瞬时 AttributeError

- 症状：`obj.Open`、`obj.Close` 偶发 `AttributeError: 'Open' object has no attribute 'Close'`。
- 根因：动态 dispatch 缓存未就绪。
- 解法：`call_with_retry(..., retry_attr="Close"/"Open")` 识别 `.Close`/`attribute 'Close'` 并重试。

## 14. 撤销栈污染

- 症状：用户按一次 Ctrl+Z 只撤销了一步内部操作；或 `Regen` 进入撤销栈。
- 解法：每个工具调用用 `Mark/UndoMark`（`StartUndoMark`/`EndUndoMark`）包成独立组；不在绘图后自动 `Regen`（截图前才 `Regen`）。

## 15. 类型库（gencache）对象阻塞

- 症状：`gencache.EnsureDispatch` 得到的对象调用 `SendCommand` 阻塞。
- 解法：一律使用动态 dispatch；属性写入用 `setattr` 正常生效（已实测 layout 属性可写入）。不要混用类型库包装。

## 16. 截图黑屏 / 视口不对

- 解法：截图前 `Regen(1)`、恢复最小化窗口，`PrintWindow` + DPI 感知；失败回退 `ImageGrab`。截图只用于预览，训练数据优先 `PlotToFile`。

## 17. SaveAs 之后句柄与文档对象

- 现象：保存到新路径后，若再次 `Open` 同一文件需先关闭当前文档，否则会收到“文件被占用”。保存逻辑已提前用 `_check_target_not_occupied` 拦截并给出明确错误。

## 18. stdio 日志不能写 stdout

- 症状：MCP 客户端解析失败。
- 解法：所有日志走文件或 stderr；JSONL 只写文件；启动时检测 stdout 是否为管道，仅记录警告不中断。
