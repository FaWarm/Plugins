using System;
using System.Collections.Generic;
using SwTplAddin;

namespace SwDotNetCtrlMcp
{
    internal delegate object ToolHandler(Dictionary<string, object> args);

    internal sealed class ToolSpec
    {
        public string Name;
        public string Description;
        public string InputSchema;
        public ToolHandler Handler;
    }

    /// <summary>MCP 工具清单。schema 用 Dictionary 拼装，避免手写 JSON 转义出错。</summary>
    internal sealed class ToolRegistry
    {
        private readonly List<ToolSpec> _tools = new List<ToolSpec>();

        public IList<ToolSpec> All { get { return _tools; } }

        public ToolRegistry(SwDotNetTools impl)
        {
            Add("swdotnet_server_info", "服务器/配置/SolidWorks 进程自检，返回模板库根目录与 workspace 边界。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.ServerInfo(); });

            Add("swdotnet_status", "SolidWorks 连接状态：版本、活动文档、活动文档类型。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.Status(); });

            Add("swdotnet_describe_document", "当前活动文档标题、路径、类型、保存状态和配置名。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.DescribeDocument(); });

            Add("swdotnet_list_documents", "列出 SolidWorks 中已打开的文档，标记活动文档。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.ListDocuments(); });

            Add("swdotnet_open_document", "打开 template_lib/workspace 下的 SolidWorks 文档（.sldprt/.sldasm/.slddrw）。",
                Schema(new[] { "path" }, "path", Prop("string", "workspace 下的绝对路径或相对库根路径")),
                delegate(Dictionary<string, object> a) { return impl.OpenDocument(a); });

            Add("swdotnet_activate_document", "按路径激活已打开的 workspace 文档。",
                Schema(new[] { "path" }, "path", Prop("string", "workspace 下的文档路径")),
                delegate(Dictionary<string, object> a) { return impl.ActivateDocument(a); });

            Add("swdotnet_save_document", "保存活动文档；path 省略时保存到活动文档当前路径，路径必须在 workspace 下。",
                Schema(null, "path", Prop("string", "可选，workspace 下的目标路径")),
                delegate(Dictionary<string, object> a) { return impl.SaveDocument(a); });

            Add("swdotnet_close_document", "按路径关闭 workspace 文档；force=true 丢弃未保存修改。",
                Schema(new[] { "path" }, "path", Prop("string", "workspace 下的文档路径"),
                    "force", Prop("boolean", "默认 false")),
                delegate(Dictionary<string, object> a) { return impl.CloseDocument(a); });

            Add("swdotnet_part_snapshot", "读取零件尺寸、特征、质量属性与材料；path 省略时读活动文档。",
                Schema(null, "path", Prop("string", "可选，workspace 下的零件路径")),
                delegate(Dictionary<string, object> a) { return impl.PartSnapshot(a); });

            Add("swdotnet_list_features", "列出当前零件（或指定零件副本）的特征名、类型与压缩状态。",
                Schema(null, "path", Prop("string", "可选，workspace 下的零件路径")),
                delegate(Dictionary<string, object> a) { return impl.ListFeatures(a); });

            Add("swdotnet_list_dimensions", "列出当前零件（或指定零件副本）的可设置尺寸。",
                Schema(null, "path", Prop("string", "可选，workspace 下的零件路径")),
                delegate(Dictionary<string, object> a) { return impl.ListDimensions(a); });

            Add("swdotnet_get_mass_properties", "读取活动零件/装配体的质量属性（mm³、kg、m²）。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.GetMassProperties(); });

            Add("swdotnet_set_dimension", "设置活动 workspace 零件的尺寸，写后读回校验。",
                Schema(new[] { "name", "value" }, "name", Prop("string", "尺寸名，如 D1@草图1"),
                    "value", Prop("number", "数值；也接受 value_mm"),
                    "value_mm", Prop("number", "兼容别名")),
                delegate(Dictionary<string, object> a) { return impl.SetDimension(a); });

            Add("swdotnet_locate_dimension", "进入尺寸所属草图、选中并缩放到该尺寸，供人工核对。",
                Schema(new[] { "name" }, "name", Prop("string", "尺寸名")),
                delegate(Dictionary<string, object> a) { return impl.LocateDimension(a); });

            // 图纸低层操作
            Add("swdotnet_drawing_delete_dimensions", "按模型尺寸名删除当前图纸上的孤儿标注。",
                Schema(new[] { "model_dims" }, "model_dims", ArrayProp("string", "模型尺寸名数组")),
                delegate(Dictionary<string, object> a) { return impl.DrawingDeleteDimensions(a); });

            Add("swdotnet_mark_dimensions_for_drawing", "临时标记/取消模型尺寸的“出图”标记，供图纸补插使用。",
                Schema(new[] { "names" }, "names", ArrayProp("string", "模型尺寸名数组"),
                    "mark", Prop("boolean", "默认 true")),
                delegate(Dictionary<string, object> a) { return impl.MarkDimensionsForDrawing(a); });

            Add("swdotnet_restore_dimension_marks", "恢复 mark_dimensions_for_drawing 修改过的出图标记。",
                Schema(new[] { "changes" }, "changes", AnyArray("mark_dimensions_for_drawing 返回的 changed 数组")),
                delegate(Dictionary<string, object> a) { return impl.RestoreDimensionMarks(a); });

            Add("swdotnet_drawing_insert_model_dimensions", "把当前零件中标记为出图且图纸尚未标注的尺寸补插到图纸。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.DrawingInsertModelDimensions(); });

            Add("swdotnet_drawing_set_info", "写图纸自定义属性并重建，刷新标题栏 $PRP 链接。",
                Schema(new[] { "fields" }, "fields", ObjectProp("字段名到文本值的对象，如 图号/名称/重量")),
                delegate(Dictionary<string, object> a) { return impl.DrawingSetInfo(a); });

            Add("swdotnet_drawing_save_as", "图纸另存为 workspace 下的新文件。",
                Schema(new[] { "path" }, "path", Prop("string", "workspace 下的 .slddrw 目标路径")),
                delegate(Dictionary<string, object> a) { return impl.DrawingSaveAs(a); });

            // 模板库服务
            Add("swdotnet_tpl_health", "模板库直连健康检查：模板数、SolidWorks 是否可达、运行模式。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.TplHealth(); });

            Add("swdotnet_tpl_list", "列出模板库中的零件模板，可按 status 过滤。",
                Schema(null, "status", Prop("string", "可选状态过滤")),
                delegate(Dictionary<string, object> a) { return impl.TplList(a); });

            Add("swdotnet_tpl_detail", "按模板编码读取详情：参数、缩略图/截图路径、模型与图纸路径、模板源。",
                Schema(new[] { "code" }, "code", Prop("string", "模板编码")),
                delegate(Dictionary<string, object> a) { return impl.TplDetail(a); });

            Add("swdotnet_tpl_source_list", "列出所有模板源地址及各源下模板数，含未归属模板数。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.TplSourceList(a); });

            Add("swdotnet_tpl_source_add", "新增一个模板源地址（可添加多个）。",
                Schema(new[] { "label", "root_path" },
                    "label", Prop("string", "源显示名称"),
                    "root_path", Prop("string", "源目录绝对路径"),
                    "note", Prop("string", "可选备注")),
                delegate(Dictionary<string, object> a) { return impl.TplSourceAdd(a); });

            Add("swdotnet_tpl_source_update", "修改模板源的名称、地址或备注。",
                Schema(new[] { "source_id", "label" },
                    "source_id", Prop("integer", "源编号"),
                    "label", Prop("string", "源显示名称"),
                    "root_path", Prop("string", "可选，源目录绝对路径"),
                    "note", Prop("string", "可选备注")),
                delegate(Dictionary<string, object> a) { return impl.TplSourceUpdate(a); });

            Add("swdotnet_tpl_source_delete", "删除模板源；该源下仍有模板时会拒绝删除。",
                Schema(new[] { "source_id" }, "source_id", Prop("integer", "源编号")),
                delegate(Dictionary<string, object> a) { return impl.TplSourceDelete(a); });

            Add("swdotnet_tpl_source_set", "把模板切换/归属到指定模板源；source_id=0 表示取消归属。",
                Schema(new[] { "code", "source_id" },
                    "code", Prop("string", "模板编码"),
                    "source_id", Prop("integer", "源编号，0 表示取消归属")),
                delegate(Dictionary<string, object> a) { return impl.TplSourceSet(a); });

            Add("swdotnet_tpl_image", "读取模板缩略图或参数截图，返回 base64 数据与 mime。",
                Schema(new[] { "url" }, "url", Prop("string", "模板详情返回的图片相对 URL")),
                delegate(Dictionary<string, object> a) { return impl.TplImage(a); });

            Add("swdotnet_tpl_link_dimensions", "校验模板零件的可驱动尺寸，重建 template_param 并提升为 full；同时自动获取零件缩略图。",
                Schema(new[] { "code" }, "code", Prop("string", "模板编码"),
                    "key_count", Prop("integer", "可选，关键参数数量，默认 3")),
                delegate(Dictionary<string, object> a) { return impl.TplLinkDimensions(a); });

            Add("swdotnet_tpl_capture_thumbnail", "从 SolidWorks 读取零件预览视图，生成/覆盖模板缩略图 PNG 并更新台账。",
                Schema(new[] { "code" }, "code", Prop("string", "模板编码")),
                delegate(Dictionary<string, object> a) { return impl.TplCaptureThumbnail(a); });

            Add("swdotnet_tpl_capture_missing_thumbnails", "批量为所有没有缩略图的模板从 SolidWorks 获取视图图片。",
                Schema(null),
                delegate(Dictionary<string, object> a) { return impl.TplCaptureMissingThumbnails(); });

            Add("swdotnet_tpl_open", "校验 SHA256 后打开模板副本，返回 session_id、copy_path 与参数概览。",
                Schema(new[] { "code" }, "code", Prop("string", "模板编码"),
                    "user", Prop("string", "可选，写入台账的用户名，默认当前 Windows 用户")),
                delegate(Dictionary<string, object> a) { return impl.TplOpen(a); });

            Add("swdotnet_tpl_session", "读取编辑会话台账与副本路径。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplSession(a); });

            Add("swdotnet_tpl_set_param", "修改会话副本上的尺寸；before/after 写入 changes_json。",
                Schema(new[] { "session_id", "name", "value" },
                    "session_id", Prop("integer", "编辑会话 ID"),
                    "name", Prop("string", "尺寸名"),
                    "value", Prop("number", "目标值")),
                delegate(Dictionary<string, object> a) { return impl.TplSetParam(a); });

            Add("swdotnet_tpl_locate", "定位会话副本上的参数尺寸。",
                Schema(new[] { "session_id", "name" },
                    "session_id", Prop("integer", "编辑会话 ID"),
                    "name", Prop("string", "尺寸名")),
                delegate(Dictionary<string, object> a) { return impl.TplLocate(a); });

            Add("swdotnet_tpl_undo", "撤销会话副本上一次改参（回写 changes_json）。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplUndo(a); });

            Add("swdotnet_tpl_save", "保存会话零件副本并更新台账。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplSave(a); });

            Add("swdotnet_tpl_close", "关闭会话副本；未保存时按台账标记返回提示。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplClose(a); });

            Add("swdotnet_tpl_drawing_open", "打开会话的 2D 图纸副本并把参考重定向到零件副本。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplDrawingOpen(a); });

            Add("swdotnet_tpl_drawing_diff", "计算图纸差异计划：待删除孤儿标注、待补插尺寸、标题栏字段。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplDrawingDiff(a); });

            Add("swdotnet_tpl_drawing_status", "读取图纸副本概览：参考零件、视图、尺寸、图框注释、自定义属性。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplDrawingStatus(a); });

            Add("swdotnet_tpl_drawing_apply", "应用差异计划：删孤儿、补插新增尺寸、同步标题栏并保存图纸。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplDrawingApply(a); });

            Add("swdotnet_tpl_drawing_sync_info", "读取最近一次图纸同步的台账摘要与标题栏字段。",
                Schema(new[] { "session_id" }, "session_id", Prop("integer", "编辑会话 ID")),
                delegate(Dictionary<string, object> a) { return impl.TplDrawingSyncInfo(a); });

            Add("swdotnet_tpl_drawing_save_as", "按图号把同步后的图纸另存到 workspace。",
                Schema(new[] { "session_id", "drawing_no" },
                    "session_id", Prop("integer", "编辑会话 ID"),
                    "drawing_no", Prop("string", "目标图号"),
                    "name", Prop("string", "可选文件名前缀")),
                delegate(Dictionary<string, object> a) { return impl.TplDrawingSaveAs(a); });
        }

        public ToolSpec Find(string name)
        {
            foreach (ToolSpec tool in _tools)
                if (string.Equals(tool.Name, name, StringComparison.Ordinal))
                    return tool;
            return null;
        }

        private void Add(string name, string description, string schema, ToolHandler handler)
        {
            _tools.Add(new ToolSpec
            {
                Name = name,
                Description = description,
                InputSchema = schema,
                Handler = handler
            });
        }

        private static object Prop(string type, string description)
        {
            var prop = DirectJson.Dict("type", type);
            if (!string.IsNullOrEmpty(description)) prop["description"] = description;
            return prop;
        }

        private static object ArrayProp(string itemType, string description)
        {
            var prop = DirectJson.Dict("type", "array",
                "items", DirectJson.Dict("type", itemType));
            if (!string.IsNullOrEmpty(description)) prop["description"] = description;
            return prop;
        }

        private static object AnyArray(string description)
        {
            var prop = DirectJson.Dict("type", "array", "items", new Dictionary<string, object>());
            if (!string.IsNullOrEmpty(description)) prop["description"] = description;
            return prop;
        }

        private static object ObjectProp(string description)
        {
            var prop = DirectJson.Dict("type", "object");
            if (!string.IsNullOrEmpty(description)) prop["description"] = description;
            return prop;
        }

        private static string Schema(string[] required, params object[] properties)
        {
            var props = new Dictionary<string, object>();
            for (int i = 0; i + 1 < properties.Length; i += 2)
                props[Convert.ToString(properties[i])] = properties[i + 1];
            var schema = DirectJson.Dict("type", "object", "properties", props);
            if (required != null && required.Length > 0) schema["required"] = required;
            return DirectJson.Stringify(schema);
        }
    }
}
