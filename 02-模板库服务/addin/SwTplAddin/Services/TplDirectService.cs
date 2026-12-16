using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwTplAddin
{
    /// <summary>
    /// 插件进程内直连服务：SQLite 台账 + 进程内 SolidWorks 早绑定 COM。
    /// 返回结构与原 FastAPI 网关保持一致，TaskPane 不再需要 HTTP/Token/Python。
    /// </summary>
    public sealed class TplDirectService : IDisposable
    {
        private static readonly Regex DrawingNoBad = new Regex("[<>:\"/\\\\|?*\\x00-\\x1f]", RegexOptions.Compiled);
        private readonly TplDirectConfig _config;
        private readonly DirectDb _db;
        private readonly object _gate = new object();
        // SaveAs3 会把当前文档切换到另存路径。记录这些路径，关闭会话时一并关闭，
        // 否则交付副本会残留在 SolidWorks（留下 ~$ 锁文件，且下次打开同名模板会失败）。
        private readonly Dictionary<long, List<string>> _saveAsPaths = new Dictionary<long, List<string>>();
        private bool _disposed;

        public TplDirectService()
        {
            _config = TplDirectConfig.Load();
            _db = new DirectDb(_config.DbPath);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _db.Dispose();
        }

        // 阶段化日志：SolidWorks 进程崩溃时托管 catch 无法留下任何痕迹，
        // 独立文件日志是定位“崩在哪一步 COM 调用”的唯一可靠证据。
        private static readonly object _stageLogGate = new object();
        private static void LogStage(long sessionId, string stage)
        {
            try
            {
                string dir = Path.Combine(
                    System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                    "SwTplAddin", "logs");
                Directory.CreateDirectory(dir);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                    + " session=" + sessionId
                    + " pid=" + System.Diagnostics.Process.GetCurrentProcess().Id
                    + " stage=" + stage + System.Environment.NewLine;
                lock (_stageLogGate)
                    File.AppendAllText(Path.Combine(dir, "drawing_apply.log"), line, Encoding.UTF8);
            }
            catch (Exception) { }
        }

        // RPC_E_SERVERFAULT 等表示 SolidWorks COM 服务端已进入故障状态；
        // 此时继续调用其它 COM API 可能触发 native 访问违规（sldapiu.dll 崩溃）。
        private static bool IsComServerFault(Exception exc)
        {
            for (Exception cur = exc; cur != null; cur = cur.InnerException)
            {
                var com = cur as System.Runtime.InteropServices.COMException;
                if (com == null)
                    continue;
                int code = com.ErrorCode;
                if (code == unchecked((int)0x80010105) || // RPC_E_SERVERFAULT
                    code == unchecked((int)0x80010108) || // RPC_E_DISCONNECTED
                    code == unchecked((int)0x800706BE) || // RPC_S_CALL_FAILED
                    code == unchecked((int)0x80004003))   // E_POINTER
                    return true;
            }
            // 部分 SW API 只把 COM 错误写进消息文本（早绑定 interop 包装后丢失类型）。
            string text = exc.ToString();
            if (text.IndexOf("RPC_E_SERVERFAULT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("0x80010105", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("RPC_E_DISCONNECTED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("0x80010108", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return false;
        }

        private static ISldWorks ConnectSw()
        {
            if (SwTplConnect.Instance != null && SwTplConnect.Instance.SwApp != null)
                return SwTplConnect.Instance.SwApp;
            try
            {
                return (ISldWorks)Marshal.GetActiveObject("SldWorks.Application");
            }
            catch (Exception exc)
            {
                throw new InvalidOperationException(
                    "无法连接运行中的 SolidWorks，请先启动 SolidWorks：" + exc.Message);
            }
        }

        private static bool IsAddinProcess
        {
            get { return SwTplConnect.Instance != null && SwTplConnect.Instance.SwApp != null; }
        }

        // Add-in 运行在 SolidWorks 进程内：ISldWorks 接口属于主 UI 线程，
        // 必须就地调用。切到独立 STA 线程会让 OpenDoc6/SaveAs3 与主线程 UI 泵
        // 互相等待而死锁（表现为“正在打开零件…”永久停留）。
        // MCP 是独立进程，COM 由系统 marshal，仍走 SwComHost 的 STA 串行线程。
        private T RunSw<T>(Func<SwDirect, T> action)
        {
            if (IsAddinProcess)
                return action(new SwDirect(SwTplConnect.Instance.SwApp));
            return SwComHost.Instance.Run(delegate { return action(new SwDirect(ConnectSw())); });
        }

        private void ActSw(Action<SwDirect> action)
        {
            if (IsAddinProcess)
            {
                action(new SwDirect(SwTplConnect.Instance.SwApp));
                return;
            }
            SwComHost.Instance.Run(delegate { action(new SwDirect(ConnectSw())); return true; });
        }

        private Dictionary<string, object> TemplateRow(string code)
        {
            TplGuard.Code(code, "模板编码");
            return _db.One("SELECT * FROM template WHERE code = @p0", code);
        }

        // ------------------------------------------------------------ 模板源 --

        /// <summary>列出所有模板源地址，并带上各源下的模板数。</summary>
        public Dictionary<string, object> ListSources()
        {
            var rows = _db.Query(
                "SELECT s.id, s.code, s.label, s.root_path, s.note, " +
                "(SELECT COUNT(*) FROM template t WHERE t.source_id = s.id) AS templates " +
                "FROM template_source s ORDER BY s.code");
            var unassigned = Convert.ToInt64(_db.One(
                "SELECT COUNT(*) AS n FROM template WHERE source_id IS NULL")["n"]);
            return DirectJson.Dict("sources", rows.ToArray(), "count", rows.Count,
                "unassigned", unassigned);
        }

        /// <summary>新增一个模板源地址，code 自动唯一。</summary>
        public Dictionary<string, object> AddSource(string label, string rootPath, string note)
        {
            if (string.IsNullOrWhiteSpace(label))
                throw new TplUserException("源名称不能为空", "入参校验", "请填写源的显示名称。");
            if (string.IsNullOrWhiteSpace(rootPath))
                throw new TplUserException("源地址不能为空", "入参校验", "请选择或填写源目录绝对路径。");
            string root = Path.GetFullPath(System.Environment.ExpandEnvironmentVariables(rootPath.Trim()));
            if (!Directory.Exists(root))
                throw new TplUserException("源目录不存在：" + root, "入参校验",
                    "请确认路径正确且可访问；网络路径请先确保已连接。");
            string name = label.Trim();
            string code = "SRC-" + DateTime.Now.ToString("yyyyMMddHHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 4).ToUpperInvariant();
            long id = _db.Execute(
                "INSERT INTO template_source (code, label, root_path, note, created_at) " +
                "VALUES (@p0,@p1,@p2,@p3,@p4)", code, name, root,
                string.IsNullOrWhiteSpace(note) ? null : note.Trim(), DirectJson.Now());
            return DirectJson.Dict("ok", true, "id", id, "code", code, "label", name,
                "root_path", root);
        }

        /// <summary>修改模板源的名称/地址/备注。</summary>
        public Dictionary<string, object> UpdateSource(long sourceId, string label, string rootPath, string note)
        {
            var row = SourceRow(sourceId);
            if (string.IsNullOrWhiteSpace(label))
                throw new TplUserException("源名称不能为空", "入参校验", "请填写源的显示名称。");
            string root = string.IsNullOrWhiteSpace(rootPath)
                ? DirectJson.Str(row, "root_path")
                : Path.GetFullPath(System.Environment.ExpandEnvironmentVariables(rootPath.Trim()));
            _db.Execute("UPDATE template_source SET label=@p0, root_path=@p1, note=@p2 WHERE id=@p3",
                label.Trim(), root, string.IsNullOrWhiteSpace(note) ? null : note.Trim(), sourceId);
            return DirectJson.Dict("ok", true, "id", sourceId);
        }

        /// <summary>删除模板源；已有模板归属该源时拒绝删除，避免产生孤儿引用。</summary>
        public Dictionary<string, object> DeleteSource(long sourceId)
        {
            SourceRow(sourceId);
            long used = Convert.ToInt64(_db.One(
                "SELECT COUNT(*) AS n FROM template WHERE source_id = @p0", sourceId)["n"]);
            if (used > 0)
                throw new TplUserException("该源下仍有 " + used + " 个模板，不能删除", "入参校验",
                    "请先把这些模板切换到其它源，再删除本源。");
            _db.Execute("DELETE FROM template_source WHERE id = @p0", sourceId);
            return DirectJson.Dict("ok", true, "id", sourceId);
        }

        private Dictionary<string, object> SourceRow(long sourceId)
        {
            if (sourceId <= 0)
                throw new TplUserException("源编号无效", "入参校验", "请先选择一个模板源。");
            var row = _db.One("SELECT * FROM template_source WHERE id = @p0", sourceId);
            if (row == null)
                throw new TplUserException("模板源不存在", "入参校验", "请刷新源列表后重试。");
            return row;
        }

        /// <summary>把模板切换到指定源；sourceId&lt;=0 表示取消归属。</summary>
        public Dictionary<string, object> SetTemplateSource(string code, long sourceId)
        {
            var template = TemplateRow(code);
            if (template == null)
                throw new FileNotFoundException("未找到模板 " + code);
            if (sourceId > 0)
                SourceRow(sourceId);
            _db.Execute("UPDATE template SET source_id = @p0, updated_at = @p1 WHERE id = @p2",
                sourceId > 0 ? (object)sourceId : null, DirectJson.Now(), template["id"]);
            var source = sourceId > 0
                ? _db.One("SELECT label, root_path FROM template_source WHERE id=@p0", sourceId)
                : null;
            return DirectJson.Dict("ok", true, "code", code, "source_id", sourceId,
                "source_label", source == null ? null : DirectJson.Str(source, "label"),
                "source_root", source == null ? null : DirectJson.Str(source, "root_path"));
        }

        private Dictionary<string, object> SessionRow(long sessionId)
        {
            TplGuard.SessionId(sessionId);
            var row = _db.One("SELECT * FROM edit_session WHERE id = @p0", sessionId);
            if (row == null)
                throw new TplUserException("编辑会话 " + sessionId + " 不存在或已关闭",
                    "入参校验", TplGuard.SessionRemedy);
            return row;
        }

        /// <summary>允许存放模板文件的根目录：库根目录 + 所有已登记模板源根目录。</summary>
        private List<string> AllowedRoots()
        {
            char sep = Path.DirectorySeparatorChar;
            var roots = new List<string>();
            string lib = Path.GetFullPath(_config.LibraryRoot).TrimEnd(sep, Path.AltDirectorySeparatorChar) + sep;
            roots.Add(lib);
            foreach (var row in _db.Query("SELECT root_path FROM template_source"))
            {
                string rp = DirectJson.Str(row, "root_path");
                if (string.IsNullOrWhiteSpace(rp)) continue;
                try
                {
                    string prefix = Path.GetFullPath(rp).TrimEnd(sep, Path.AltDirectorySeparatorChar) + sep;
                    if (!roots.Exists(r => string.Equals(r, prefix, StringComparison.OrdinalIgnoreCase)))
                        roots.Add(prefix);
                }
                catch (Exception) { }
            }
            return roots;
        }

        private bool IsAllowedPath(string full)
        {
            foreach (string prefix in AllowedRoots())
                if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>
        /// 解析模板文件：相对路径按库根目录解析（兼容历史台账），绝对路径须落在
        /// 库根目录或某个模板源根目录内。新增模板会把副本复制到所选源目录下。
        /// </summary>
        private string LibraryFile(string relative)
        {
            if (string.IsNullOrEmpty(relative))
                throw new FileNotFoundException("该模板没有对应文件");
            string full = Path.IsPathRooted(relative)
                ? Path.GetFullPath(relative)
                : Path.GetFullPath(Path.Combine(_config.LibraryRoot, relative));
            if (!IsAllowedPath(full) || !File.Exists(full))
                throw new FileNotFoundException("文件不存在或不在模板库/模板源目录内：" + full);
            return full;
        }

        private void EnsureLibrarySha(Dictionary<string, object> row)
        {
            string path = LibraryFile(DirectJson.Str(row, "model_path"));
            string actual = DirectJson.Sha256(path);
            string expected = DirectJson.Str(row, "model_sha256");
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                throw new TplUserException("模板库文件 SHA256 与台账不一致；已拒绝打开",
                    "模板库校验", TplGuard.LibraryRemedy);
        }

        private void EnsureOpenActive(string path)
        {
            var info = RunSw(delegate(SwDirect sw) { return sw.DescribeDocument(); });
            if (SwDirect.SamePath(DirectJson.Str(info, "path"), path))
                return;
            try { ActSw(delegate(SwDirect sw) { sw.ActivateDocumentPath(path); }); }
            catch (Exception exc)
            {
                throw new InvalidOperationException("文档未打开或无法激活：" + exc.Message);
            }
        }

        private object BaselineProfile(Dictionary<string, object> templateRow)
        {
            string modelPath = DirectJson.Str(templateRow, "model_path");
            string profile = Path.Combine(_config.LibraryRoot,
                Path.GetDirectoryName(modelPath) ?? "", "profile.json");
            if (!File.Exists(profile))
                return null;
            return DirectJson.ParseAny(File.ReadAllText(profile, Encoding.UTF8));
        }

        public Dictionary<string, object> Health()
        {
            long count = Convert.ToInt64(_db.One("SELECT COUNT(*) AS n FROM template")["n"]);
            bool connected = false;
            try
            {
                connected = RunSw(delegate(SwDirect sw) { return DirectJson.Bool(sw.GetStatus(), "connected"); });
            }
            catch (Exception) { }
            return DirectJson.Dict("ok", true, "app", "tpl-direct", "mode", "direct",
                "templates", count, "sw_connected", connected, "library", _config.LibraryRoot);
        }

        public Dictionary<string, object> ListTemplates(string status = null)
        {
            string where = string.IsNullOrEmpty(status) ? "" : "WHERE t.status = @p0";
            object[] args = string.IsNullOrEmpty(status) ? new object[0] : new object[] { status };
            var rows = _db.Query(
                "SELECT t.id, t.code, t.name, t.param_level, t.status, t.summary, " +
                "t.drawing_path IS NOT NULL AS has_drawing, c.name AS category, " +
                "t.source_path, t.source_id, s.label AS source_label, s.root_path AS source_root, " +
                "(SELECT COUNT(*) FROM template_param p WHERE p.template_id = t.id) AS params, " +
                "(SELECT COUNT(*) FROM param_shot s JOIN template_param p ON s.param_id = p.id " +
                " WHERE p.template_id = t.id) AS shots " +
                "FROM template t LEFT JOIN category c ON c.id = t.category_id " +
                "LEFT JOIN template_source s ON s.id = t.source_id " + where +
                " ORDER BY t.code", args);
            foreach (var row in rows)
                row["thumb_url"] = "/api/templates/" + Uri.EscapeDataString(DirectJson.Str(row, "code")) + "/thumb";
            return DirectJson.Dict("templates", rows.ToArray(), "count", rows.Count);
        }

        public Dictionary<string, object> TemplateDetail(string code)
        {
            var row = TemplateRow(code);
            if (row == null)
                throw new FileNotFoundException("未找到模板 " + code);
            var paramRows = _db.Query(
                "SELECT p.*, s.id AS shot_id, s.caption FROM template_param p " +
                "LEFT JOIN param_shot s ON s.param_id = p.id " +
                "WHERE p.template_id = @p0 ORDER BY p.is_key DESC, p.display_order", row["id"]);
            var features = _db.Query(
                "SELECT order_idx, feature_type, feature_name, error_state FROM template_feature " +
                "WHERE template_id = @p0 ORDER BY order_idx", row["id"]);
            var items = new List<Dictionary<string, object>>();
            foreach (var param in paramRows)
            {
                var item = new Dictionary<string, object>(param);
                object value = DirectJson.ParseAny(DirectJson.Str(param, "value_json"));
                item["value"] = DirectJson.Get(value, "value") ?? DirectJson.Get(value, "expression");
                object shotId = DirectJson.Get(param, "shot_id");
                item["shot_url"] = shotId == null || shotId == DBNull.Value
                    ? null : "/api/shots/" + Convert.ToString(shotId);
                items.Add(item);
            }
            object sourceId = DirectJson.Get(row, "source_id");
            Dictionary<string, object> source = sourceId == null || sourceId == DBNull.Value
                ? null
                : _db.One("SELECT id, label, root_path, note FROM template_source WHERE id = @p0", sourceId);
            return DirectJson.Dict("template", row, "source", source,
                "thumb_url", "/api/templates/" + Uri.EscapeDataString(code) + "/thumb",
                "params", items.ToArray(), "features", features.ToArray());
        }

        /// <summary>
        /// 校验并关联模板尺寸：打开库内零件副本，提取可驱动尺寸，重建 template_param，
        /// 并把模板 param_level 提升为 full。尺寸按“草图尺寸优先取前 N 个”的规则标记关键参数。
        /// 无 SolidWorks 或打不开零件时抛出明确异常，由调用方降级处理。
        /// </summary>
        public Dictionary<string, object> LinkTemplateParams(string code, int keyCount = 3)
        {
            var row = TemplateRow(code);
            if (row == null)
                throw new FileNotFoundException("未找到模板 " + code);
            string modelRel = DirectJson.Str(row, "model_path");
            string full = LibraryFile(modelRel);

            var snapshot = RunSw(delegate(SwDirect sw) { return sw.PartLinkSnapshot(full); });
            var dims = DirectJson.AsList(DirectJson.Get(snapshot, "dimensions"));
            long id = Convert.ToInt64(row["id"]);
            string level = "basic";

            if (dims.Count > 0)
            {
                // 先清理旧的尺寸关联（连同截图），再按当前模型重建，保证幂等。
                _db.Execute("DELETE FROM param_shot WHERE param_id IN " +
                    "(SELECT id FROM template_param WHERE template_id=@p0 AND source='dimension')", id);
                _db.Execute("DELETE FROM template_param WHERE template_id=@p0 AND source='dimension'", id);

                int sketchKeys = 0;
                int order = 0;
                foreach (object raw in dims)
                {
                    var dim = raw as Dictionary<string, object>;
                    if (dim == null)
                        continue;
                    string name = DirectJson.Str(dim, "name");
                    if (string.IsNullOrEmpty(name))
                        continue;
                    bool driving = DirectJson.Bool(dim, "driving");
                    bool locatable = DirectJson.Bool(dim, "locatable");
                    bool isSketch = !string.IsNullOrEmpty(DirectJson.Str(dim, "sketch"));
                    bool isKey = isSketch && driving && locatable && sketchKeys < keyCount;
                    if (isKey)
                        sketchKeys++;

                    string binding = DirectJson.Stringify(DirectJson.Dict(
                        "feature", DirectJson.Str(dim, "feature"),
                        "sketch", DirectJson.Str(dim, "sketch"),
                        "feature_type", DirectJson.Str(dim, "feature_type"),
                        "driven", !driving,
                        "in_equation", DirectJson.Bool(dim, "in_equation")));
                    string value = DirectJson.Stringify(DirectJson.Dict(
                        "value", DirectJson.Num(dim, "value"),
                        "unit", DirectJson.Str(dim, "unit") ?? "mm"));
                    _db.Execute(
                        "INSERT INTO template_param (template_id,name,source,binding_json,value_json," +
                        "unit,group_name,display_name,is_key,editable,display_order) " +
                        "VALUES (@p0,@p1,'dimension',@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)",
                        id, name, binding, value, DirectJson.Str(dim, "unit") ?? "mm",
                        isKey ? "关键参数" : "其他", name, isKey ? 1 : 0,
                        driving && locatable ? 1 : 0, order++);
                }
                level = "full";
                _db.Execute("UPDATE template SET param_level=@p0, updated_at=@p1 WHERE id=@p2",
                    level, DirectJson.Now(), id);
            }

            // 关联尺寸成功后顺带补齐零件缩略图；缩略图失败不影响参数关联结果。
            string thumbnailState = "skipped";
            try
            {
                var thumb = CaptureTemplateThumbnail(code);
                thumbnailState = string.Format(CultureInfo.InvariantCulture, "{0} {1}x{2}",
                    DirectJson.Str(thumb, "source"), DirectJson.Get(thumb, "width"),
                    DirectJson.Get(thumb, "height"));
            }
            catch (Exception exc)
            {
                thumbnailState = "失败：" + exc.Message;
            }

            return DirectJson.Dict("ok", true, "code", code,
                "dimensions", dims.Count, "param_level", level,
                "key_params", keyCount > 0 ? Math.Min(keyCount, CountSketchDriving(dims)) : 0,
                "thumbnail", thumbnailState);
        }

        /// <summary>把库根下的相对路径解析为绝对路径，并阻止越界写入。</summary>
        private string LibraryTarget(string relative)
        {
            if (string.IsNullOrEmpty(relative))
                throw new ArgumentException("缩略图相对路径不能为空");
            string root = Path.GetFullPath(_config.LibraryRoot);
            string full = Path.GetFullPath(Path.Combine(root, relative));
            string prefix = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? root : root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("缩略图路径超出模板库：" + full);
            return full;
        }

        /// <summary>
        /// 从 SolidWorks 读取零件预览视图并写入模板缩略图（PNG），同步更新台账。
        /// 已有 thumbnail_path 时原地覆盖，保证主页面 _thumb 立即刷新。
        /// </summary>
        public Dictionary<string, object> CaptureTemplateThumbnail(string code)
        {
            var row = TemplateRow(code);
            if (row == null)
                throw new FileNotFoundException("未找到模板 " + code);
            string modelFull = LibraryFile(DirectJson.Str(row, "model_path"));
            string existing = DirectJson.Str(row, "thumbnail_path");
            string relative = string.IsNullOrEmpty(existing)
                ? Path.Combine("parts", code, "thumb.png").Replace('\\', '/')
                : existing;
            string thumbFull = LibraryTarget(relative);

            Dictionary<string, object> result = RunSw(delegate(SwDirect sw)
            {
                return sw.CaptureThumbnail(modelFull, thumbFull);
            });
            _db.Execute("UPDATE template SET thumbnail_path=@p0, updated_at=@p1 WHERE id=@p2",
                relative, DirectJson.Now(), row["id"]);
            return DirectJson.Dict("ok", true, "code", code,
                "thumbnail_path", relative,
                "source", DirectJson.Str(result, "source"),
                "width", DirectJson.Get(result, "width"),
                "height", DirectJson.Get(result, "height"),
                "bytes", DirectJson.Get(result, "bytes"));
        }

        /// <summary>批量补全所有缺少缩略图的模板（供管理弹窗一次性修复）。</summary>
        public Dictionary<string, object> CaptureMissingThumbnails()
        {
            var rows = _db.Query("SELECT code, thumbnail_path FROM template ORDER BY code");
            var done = new List<object>();
            var failed = new List<object>();
            foreach (var row in rows)
            {
                string code = DirectJson.Str(row, "code");
                string existing = DirectJson.Str(row, "thumbnail_path");
                if (!string.IsNullOrEmpty(existing))
                {
                    try
                    {
                        if (File.Exists(LibraryTarget(existing)))
                            continue;
                    }
                    catch (Exception) { }
                }
                try { done.Add(CaptureTemplateThumbnail(code)); }
                catch (Exception exc)
                {
                    failed.Add(DirectJson.Dict("code", code, "error", exc.Message));
                }
            }
            return DirectJson.Dict("ok", true, "generated", done.Count,
                "failed", failed.Count, "done", done.ToArray(), "errors", failed.ToArray());
        }

        private static int CountSketchDriving(List<object> dims)
        {
            int n = 0;
            foreach (object raw in dims)
            {
                var dim = raw as Dictionary<string, object>;
                if (dim != null && !string.IsNullOrEmpty(DirectJson.Str(dim, "sketch")) &&
                    DirectJson.Bool(dim, "driving") && DirectJson.Bool(dim, "locatable"))
                    n++;
            }
            return n;
        }

        public byte[] Image(string url)
        {
            string path = (url ?? "").Split('?')[0];
            if (path.StartsWith("/api/shots/", StringComparison.OrdinalIgnoreCase))
            {
                string id = Uri.UnescapeDataString(path.Substring("/api/shots/".Length));
                var row = _db.One("SELECT image_path FROM param_shot WHERE id = @p0", id);
                if (row == null)
                    throw new FileNotFoundException("截图不存在");
                return File.ReadAllBytes(LibraryFile(DirectJson.Str(row, "image_path")));
            }
            const string prefix = "/api/templates/";
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && path.EndsWith("/thumb", StringComparison.OrdinalIgnoreCase))
            {
                string code = Uri.UnescapeDataString(path.Substring(prefix.Length,
                    path.Length - prefix.Length - "/thumb".Length));
                var row = TemplateRow(code);
                if (row == null)
                    throw new FileNotFoundException("未找到模板 " + code);
                return File.ReadAllBytes(LibraryFile(DirectJson.Str(row, "thumbnail_path")));
            }
            throw new FileNotFoundException("未知图片地址：" + url);
        }

        public Dictionary<string, object> OpenTemplate(string code, string user)
        {
            lock (_gate)
            {
                var row = TemplateRow(code);
                if (row == null)
                    throw new FileNotFoundException("未找到模板 " + code);
                EnsureLibrarySha(row);
                string safeUser = DirectJson.SafeUser(user);
                string dest = Path.Combine(_config.LibraryRoot, "workspace", safeUser,
                    Path.GetFileName(Path.GetDirectoryName(DirectJson.Str(row, "model_path"))) + "-" + DirectJson.Stamp());
                Dictionary<string, object> opened;
                try
                {
                    opened = RunSw(delegate(SwDirect sw)
                    {
                        return sw.OpenPartCopy(LibraryFile(DirectJson.Str(row, "model_path")), dest);
                    });
                }
                catch (Exception exc)
                {
                    throw new InvalidOperationException("打开副本失败：" + exc.Message);
                }
                long sessionId = _db.Execute(
                    "INSERT INTO edit_session(template_id, copy_path, user, started_at, changes_json, saved) " +
                    "VALUES (@p0,@p1,@p2,@p3,@p4,0)",
                    row["id"], DirectJson.Str(opened, "copy"), safeUser, DirectJson.Now(), "[]");
                return DirectJson.Dict("ok", true, "session_id", sessionId,
                    "copy_path", DirectJson.Str(opened, "copy"),
                    "source_sha256", DirectJson.Str(opened, "source_sha256"),
                    "bytes", DirectJson.Get(opened, "bytes"),
                    "has_drawing", DirectJson.Get(row, "drawing_path") != null,
                    "document", DirectJson.Get(opened, "document"));
            }
        }

        private static List<object> Changes(Dictionary<string, object> row)
        {
            return DirectJson.AsList(DirectJson.ParseAny(DirectJson.Str(row, "changes_json")));
        }

        public Dictionary<string, object> GetSession(long sessionId)
        {
            var row = SessionRow(sessionId);
            var payload = new Dictionary<string, object>(row);
            payload["changes"] = Changes(row).ToArray();
            payload["drawing_sync"] = DirectJson.ParseAny(DirectJson.Str(row, "drawing_sync_json"));
            var template = _db.One("SELECT code, name FROM template WHERE id = @p0", row["template_id"]);
            payload["code"] = template == null ? null : DirectJson.Get(template, "code");
            payload["name"] = template == null ? null : DirectJson.Get(template, "name");
            return payload;
        }

        public Dictionary<string, object> SetParam(long sessionId, string name, double value)
        {
            TplGuard.SessionId(sessionId);
            TplGuard.Name(name, "尺寸名称");
            TplGuard.Finite(value, "尺寸值");
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                EnsureOpenActive(TplGuard.FileExists(DirectJson.Str(row, "copy_path"),
                    TplGuard.SessionRemedy));
                Dictionary<string, object> result;
                try
                {
                    result = RunSw(delegate(SwDirect sw)
                    {
                        sw.ExitSketch();
                        return sw.SetDimension(name, value);
                    });
                }
                catch (Exception exc)
                {
                    throw new TplUserException("修改失败：" + exc.Message, "改参",
                        TplGuard.RemedyFor(exc), exc);
                }
                TplGuard.Output(result, "改参", "dimension", "rebuild_ok");
                string unit = "mm";
                foreach (string key in result.Keys)
                    if (key.StartsWith("old_value_", StringComparison.Ordinal))
                        unit = key.Substring("old_value_".Length);
                var change = DirectJson.Dict("param", name,
                    "before", DirectJson.Get(result, "old_value_" + unit),
                    "after", DirectJson.Get(result, "new_value_" + unit),
                    "unit", unit, "at", DirectJson.Now());
                var changes = Changes(row);
                changes.Add(change);
                _db.Execute("UPDATE edit_session SET changes_json = @p0 WHERE id = @p1",
                    DirectJson.Stringify(changes.ToArray()), sessionId);
                return DirectJson.Dict("ok", true, "session_id", sessionId, "change", change,
                    "rebuild_ok", DirectJson.Get(result, "rebuild_ok"),
                    "mass_properties", DirectJson.Get(result, "mass_properties"));
            }
        }

        public Dictionary<string, object> Undo(long sessionId)
        {
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                var changes = Changes(row);
                if (changes.Count == 0)
                    throw new InvalidOperationException("该会话没有可撤销的修改");
                var last = DirectJson.AsDict(changes[changes.Count - 1]);
                if (last == null)
                    throw new InvalidOperationException("撤销记录损坏");
                EnsureOpenActive(DirectJson.Str(row, "copy_path"));
                Dictionary<string, object> result;
                try
                {
                    double before = DirectJson.Num(last, "before");
                    result = RunSw(delegate(SwDirect sw)
                    {
                        sw.ExitSketch();
                        return sw.SetDimension(DirectJson.Str(last, "param"), before);
                    });
                }
                catch (Exception exc)
                {
                    throw new InvalidOperationException("撤销失败：" + exc.Message);
                }
                changes.RemoveAt(changes.Count - 1);
                _db.Execute("UPDATE edit_session SET changes_json = @p0 WHERE id = @p1",
                    DirectJson.Stringify(changes.ToArray()), sessionId);
                return DirectJson.Dict("ok", true, "session_id", sessionId, "undone", last,
                    "remaining", changes.Count, "rebuild_ok", DirectJson.Get(result, "rebuild_ok"));
            }
        }

        public Dictionary<string, object> Locate(long sessionId, string name)
        {
            TplGuard.SessionId(sessionId);
            TplGuard.Name(name, "尺寸名称");
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                EnsureOpenActive(TplGuard.FileExists(DirectJson.Str(row, "copy_path"),
                    TplGuard.SessionRemedy));
                try
                {
                    return TplGuard.Output(
                        RunSw(delegate(SwDirect sw) { return sw.LocateDimension(name); }),
                        "定位尺寸", "ok");
                }
                catch (Exception exc)
                {
                    throw new TplUserException("定位失败：" + exc.Message, "定位尺寸",
                        TplGuard.RemedyFor(exc), exc);
                }
            }
        }

        public Dictionary<string, object> Save(long sessionId)
        {
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                string copyPath = DirectJson.Str(row, "copy_path");
                string drawingPath = DirectJson.Str(row, "drawing_path");
                object drawingResult = null;
                EnsureOpenActive(copyPath);
                try
                {
                    ActSw(delegate(SwDirect sw) { sw.ExitSketch(); });
                    RunSw(delegate(SwDirect sw) { return sw.SaveDocument(copyPath); });
                    if (!string.IsNullOrEmpty(drawingPath) && File.Exists(drawingPath))
                    {
                        EnsureOpenActive(drawingPath);
                        drawingResult = RunSw(delegate(SwDirect sw) { return sw.SaveDocument(drawingPath); });
                    }
                }
                catch (Exception exc)
                {
                    throw new InvalidOperationException("保存失败：" + exc.Message);
                }
                _db.Execute("UPDATE edit_session SET saved = 1 WHERE id = @p0", sessionId);
                return DirectJson.Dict("ok", true, "session_id", sessionId,
                    "copy_sha256", DirectJson.Sha256(copyPath), "drawing", drawingResult);
            }
        }

        /// <summary>把当前会话的零件副本（以及已打开的图纸）另存到指定文件夹。
        /// 用于把改参结果交付到桌面测试目录，不改动模板库主库。
        /// 传入图号时，零件与图纸统一以图号命名；图号留空则沿用副本原文件名。</summary>
        public Dictionary<string, object> SaveAsToFolder(long sessionId, string folder, string drawingNo)
        {
            lock (_gate)
            {
                if (string.IsNullOrWhiteSpace(folder))
                    throw new TplUserException("另存目录不能为空", "入参校验",
                        "请填写或选择另存目标文件夹。");
                // 图号可留空：留空沿用原文件名；填写后零件与图纸均按图号命名并做文件名合法性校验。
                string no = string.IsNullOrWhiteSpace(drawingNo)
                    ? null
                    : DirectDrawingSync.SafeDrawingNo(drawingNo);
                string targetDir = Path.GetFullPath(System.Environment.ExpandEnvironmentVariables(folder.Trim()));
                Directory.CreateDirectory(targetDir);
                var row = SessionRow(sessionId);
                string copyPath = DirectJson.Str(row, "copy_path");
                string drawingPath = DirectJson.Str(row, "drawing_path");
                var saved = new List<object>();

                string partName = no == null ? Path.GetFileName(copyPath) : no + ".sldprt";
                string partTarget = Path.Combine(targetDir, partName);
                RequireFreeTarget(partTarget, copyPath, "零件");

                EnsureOpenActive(copyPath);
                ActSw(delegate(SwDirect sw) { sw.ExitSketch(); });
                saved.Add(RunSw(delegate(SwDirect sw) { return sw.SaveDocument(partTarget); }));

                string drawTarget = null;
                if (!string.IsNullOrEmpty(drawingPath) && File.Exists(drawingPath))
                {
                    string drawName = no == null ? Path.GetFileName(drawingPath) : no + ".slddrw";
                    drawTarget = Path.Combine(targetDir, drawName);
                    RequireFreeTarget(drawTarget, drawingPath, "图纸");
                    EnsureOpenActive(drawingPath);
                    if (no != null)
                    {
                        // 新图号同时写入图纸标题栏图号，再与零件一起按新图号另存。
                        var fields = new Dictionary<string, object>();
                        fields["图号"] = no;
                        RunSw(delegate(SwDirect sw) { return sw.DrawingSetInfo(fields); });
                    }
                    saved.Add(RunSw(delegate(SwDirect sw) { return sw.SaveDocument(drawTarget); }));
                }
                // 记住另存后的真实路径，供关闭会话时清理 SolidWorks 中切换过去的文档。
                List<string> delivered;
                if (!_saveAsPaths.TryGetValue(sessionId, out delivered))
                {
                    delivered = new List<string>();
                    _saveAsPaths[sessionId] = delivered;
                }
                if (!delivered.Contains(partTarget)) delivered.Add(partTarget);
                if (drawTarget != null && !delivered.Contains(drawTarget)) delivered.Add(drawTarget);
                return DirectJson.Dict("ok", true, "folder", targetDir, "drawing_no", no, "files", saved);
            }
        }

        private static void RequireFreeTarget(string target, string sourcePath, string label)
        {
            if (SwDirect.SamePath(target, sourcePath))
                return;
            if (File.Exists(target))
                throw new TplUserException(label + "文件已存在：" + Path.GetFileName(target), "入参校验",
                    "请换一个图号，或先移走同名文件后重试。");
        }

        public Dictionary<string, object> Close(long sessionId)
        {
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                string drawingPath = DirectJson.Str(row, "drawing_path");
                var closed = new List<object>();
                try
                {
                    if (!string.IsNullOrEmpty(drawingPath))
                        closed.Add(RunSw(delegate(SwDirect sw) { return sw.CloseDocumentPath(drawingPath, true); }));
                    closed.Add(RunSw(delegate(SwDirect sw) { return sw.CloseDocumentPath(DirectJson.Str(row, "copy_path"), true); }));
                    // SaveAs3 已把文档切到另存路径，原路径关闭不到它；按记录补关，避免副本残留。
                    List<string> delivered;
                    if (_saveAsPaths.TryGetValue(sessionId, out delivered))
                    {
                        foreach (string path in delivered)
                        {
                            try
                            {
                                closed.Add(RunSw(delegate(SwDirect sw)
                                { return sw.CloseDocumentPath(path, true); }));
                            }
                            catch (Exception) { } // 用户可能已手动关闭该文档
                        }
                        _saveAsPaths.Remove(sessionId);
                    }
                }
                catch (Exception exc)
                {
                    throw new InvalidOperationException("关闭失败：" + exc.Message);
                }
                _db.Execute("UPDATE edit_session SET ended_at = @p0 WHERE id = @p1", DirectJson.Now(), sessionId);
                return DirectJson.Dict("ok", true, "session_id", sessionId, "closed", closed.ToArray());
            }
        }

        private static Dictionary<string, object> DrawingBrief(Dictionary<string, object> status)
        {
            var props = new Dictionary<string, object>();
            foreach (object raw in DirectJson.AsList(DirectJson.Get(status, "custom_properties")))
            {
                var item = DirectJson.AsDict(raw);
                if (item == null) continue;
                string name = DirectJson.Str(item, "name");
                if (name == "图号" || name == "名称" || name == "重量" || name == "材料" || name == "比例")
                    props[name] = DirectJson.Get(item, "value");
            }
            var views = new List<string>();
            foreach (object raw in DirectJson.AsList(DirectJson.Get(status, "views")))
                views.Add(DirectJson.Str(DirectJson.AsDict(raw), "name"));
            return DirectJson.Dict("title", DirectJson.Get(status, "title"),
                "path", DirectJson.Get(status, "path"), "views", views.ToArray(),
                "dimension_count", DirectJson.AsList(DirectJson.Get(status, "dimensions")).Count,
                "custom_properties", props);
        }

        private Dictionary<string, object> CollectDiff(Dictionary<string, object> row,
                                                        Dictionary<string, object> template)
        {
            string drawingPath = DirectJson.Str(row, "drawing_path");
            string copyPath = DirectJson.Str(row, "copy_path");
            EnsureOpenActive(drawingPath);
            // 图纸刚打开时，零件侧惰性枚举的首个快照可能混入图纸视图尺寸名；
            // 先预热一次并切回图纸，保证后续差异计算拿到纯零件尺寸。
            RunSw(delegate(SwDirect sw) { return sw.PartSnapshotAt(copyPath); });
            EnsureOpenActive(drawingPath);
            var pair = RunSw(delegate(SwDirect sw)
            {
                var drawingState = sw.DrawingStatus();
                var snapshot = sw.PartSnapshotAt(copyPath);
                return DirectJson.Dict("drawing", drawingState, "current", snapshot);
            });
            var drawingStatus = DirectJson.AsDict(pair["drawing"]);
            var currentPart = DirectJson.AsDict(pair["current"]);
            object baseline = BaselineProfile(template);
            var diff = DirectDrawingSync.ComputeDiff(baseline, currentPart, drawingStatus,
                DirectJson.Str(template, "code"), DirectJson.Str(template, "name"),
                DirectJson.Str(row, "drawing_no"));
            return DirectJson.Dict("drawing", drawingStatus, "current", currentPart, "diff", diff);
        }

        public Dictionary<string, object> DrawingOpen(long sessionId)
        {
            TplGuard.SessionId(sessionId);
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                TplGuard.FileExists(DirectJson.Str(row, "copy_path"), TplGuard.SessionRemedy);
                var template = _db.One("SELECT * FROM template WHERE id = @p0", row["template_id"]);
                if (template == null || DirectJson.Get(template, "drawing_path") == null)
                    throw new TplUserException("该模板没有配对图纸，无法打开 2D", "入参校验",
                        "请在模板管理中为模板关联 .slddrw 图纸后重试。");
                EnsureLibrarySha(template);
                string drawingPath = DirectJson.Str(row, "drawing_path");
                if (!string.IsNullOrEmpty(drawingPath) && File.Exists(drawingPath))
                {
                    EnsureOpenActive(drawingPath);
                    return DirectJson.Dict("ok", true, "session_id", sessionId,
                        "drawing_copy", drawingPath, "already_open", true,
                        "drawing", DrawingBrief(RunSw(delegate(SwDirect sw) { return sw.DrawingStatus(); })));
                }
                string dest = Path.GetDirectoryName(DirectJson.Str(row, "copy_path"));
                Dictionary<string, object> opened;
                try
                {
                    opened = RunSw(delegate(SwDirect sw)
                    {
                        return sw.OpenDrawingCopy(
                            LibraryFile(DirectJson.Str(template, "model_path")),
                            LibraryFile(DirectJson.Str(template, "drawing_path")), dest);
                    });
                }
                catch (Exception exc)
                {
                    throw new TplUserException("打开图纸副本失败：" + exc.Message, "打开图纸",
                        TplGuard.RemedyFor(exc), exc);
                }
                TplGuard.Output(opened, "打开图纸", "drawing_copy", "part_copy");
                string openedPath = DirectJson.Str(opened, "drawing_copy");
                _db.Execute("UPDATE edit_session SET drawing_path = @p0 WHERE id = @p1", openedPath, sessionId);
                return DirectJson.Dict("ok", true, "session_id", sessionId, "opened", opened,
                    "drawing", DrawingBrief(RunSw(delegate(SwDirect sw) { return sw.DrawingStatus(); })));
            }
        }

        public Dictionary<string, object> DrawingDiff(long sessionId)
        {
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                if (DirectJson.Get(row, "drawing_path") == null)
                    throw new InvalidOperationException("尚未打开该会话的图纸副本");
                var template = _db.One("SELECT * FROM template WHERE id = @p0", row["template_id"]);
                var collected = CollectDiff(row, template);
                return DirectJson.Dict("ok", true, "session_id", sessionId,
                    "diff", collected["diff"], "drawing", DrawingBrief(DirectJson.AsDict(collected["drawing"])));
            }
        }

        public Dictionary<string, object> DrawingStatus(long sessionId)
        {
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                string drawingPath = DirectJson.Str(row, "drawing_path");
                if (string.IsNullOrEmpty(drawingPath))
                    throw new InvalidOperationException("尚未打开该会话的图纸副本");
                EnsureOpenActive(drawingPath);
                return DirectJson.Dict("ok", true, "session_id", sessionId,
                    "drawing", RunSw(delegate(SwDirect sw) { return sw.DrawingStatus(); }));
            }
        }

        private static Dictionary<string, object> LinkedNoteTexts(object notes)
        {
            var result = new Dictionary<string, object>();
            var dict = DirectJson.AsDict(notes);
            if (dict != null)
            {
                foreach (KeyValuePair<string, object> pair in dict)
                {
                    var item = DirectJson.AsDict(pair.Value);
                    if (item == null)
                        continue;
                    string linked = DirectJson.Str(item, "linked") ?? DirectJson.Str(item, "linked_text");
                    if ((linked ?? "").StartsWith("$PRP", StringComparison.Ordinal))
                        result[pair.Key] = DirectJson.Dict("linked", linked,
                            "text", DirectJson.Get(item, "text"));
                }
                return result;
            }
            foreach (object raw in DirectJson.AsList(notes))
            {
                var item = DirectJson.AsDict(raw);
                if (item == null) continue;
                string key = DirectJson.Str(item, "name");
                string linked = DirectJson.Str(item, "linked_text") ?? DirectJson.Str(item, "linked");
                if ((linked ?? "").StartsWith("$PRP", StringComparison.Ordinal))
                    result[key] = DirectJson.Dict("linked", linked, "text", DirectJson.Get(item, "text"));
            }
            return result;
        }

        public Dictionary<string, object> DrawingApply(long sessionId)
        {
            TplGuard.SessionId(sessionId);
            LogStage(sessionId, "apply-enter");
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                var template = _db.One("SELECT * FROM template WHERE id = @p0", row["template_id"]);
                if (template == null)
                    throw new TplUserException("会话对应的模板记录不存在", "入参校验",
                        TplGuard.LibraryRemedy);
                // 点击“图纸同步”时若尚未打开关联图纸，直接自动打开；
                // 模板根本没有关联 .slddrw 时明确报错并给出处理方案，不静默失败。
                bool autoOpened = false;
                if (string.IsNullOrEmpty(DirectJson.Str(row, "drawing_path")))
                {
                    LogStage(sessionId, "auto-open-drawing");
                    if (DirectJson.Get(template, "drawing_path") == null)
                        throw new TplUserException("该模板没有关联图纸，无法执行图纸同步", "入参校验",
                            "请先在“模板管理”中为该模板关联 .slddrw 图纸，再执行同步。");
                    DrawingOpen(sessionId);
                    row = SessionRow(sessionId);
                    autoOpened = true;
                    LogStage(sessionId, "auto-open-drawing-done");
                }
                TplGuard.FileExists(DirectJson.Str(row, "drawing_path"),
                    "图纸副本文件丢失；请关闭会话后重新打开模板副本，或重新关联图纸。");
                string copyPath = DirectJson.Str(row, "copy_path");
                // 改参后零件若未落盘，内存模型与图纸引用的磁盘版本不一致；
                // DrawingSetInfo/SaveDocument 期间的 ForceRebuild3 会触发 SW 内部重载，
                // 是 sldapiu.dll native 访问违规的高危诱因。同步前先保存零件副本。
                try
                {
                    LogStage(sessionId, "ensure-part-saved-start");
                    EnsureOpenActive(copyPath);
                    var partInfo = RunSw(delegate(SwDirect sw) { return sw.DescribeDocument(); });
                    if (DirectJson.Bool(partInfo, "modified"))
                    {
                        RunSw(delegate(SwDirect sw) { return sw.SaveDocument(copyPath); });
                        LogStage(sessionId, "ensure-part-saved-flushed");
                    }
                }
                catch (Exception exc)
                {
                    LogStage(sessionId, "ensure-part-saved-failed msg=" + exc.Message);
                }
                LogStage(sessionId, "collect-diff-start");
                var collected = CollectDiff(row, template);
                LogStage(sessionId, "collect-diff-done");
                TplGuard.Output(collected, "收集差异", "diff", "drawing", "current");
                var diff = DirectJson.AsDict(collected["diff"]);
                if (diff == null)
                    throw new TplUserException("差异计算没有返回有效数据", "收集差异",
                        "请确认模板已关联尺寸基线（profile.json），必要时重新导入模板。");
                var planned = DirectJson.AsDict(DirectJson.Get(diff, "planned"));
                string drawingPath = DirectJson.Str(row, "drawing_path");
                var actions = DirectJson.Dict("deleted", new object[0], "inserted", new object[0],
                    "insert_dropped", new object[0], "fields", new Dictionary<string, object>());

                string stage = "collect";
                bool comFault = false;
                try
                {
                    stage = "delete-orphans";
                    var delete = DirectJson.AsList(DirectJson.Get(planned, "delete"));
                    LogStage(sessionId, "delete-orphans-start count=" + delete.Count);
                    if (delete.Count > 0)
                    {
                        var removed = RunSw(delegate(SwDirect sw) { return sw.DrawingDeleteDimensions(delete); });
                        actions["deleted"] = DirectJson.Get(removed, "deleted");
                    }
                    LogStage(sessionId, "delete-orphans-done");
                    var insert = DirectJson.Strings(DirectJson.Get(planned, "insert"));
                    LogStage(sessionId, "insert-start count=" + insert.Count);
                    if (insert.Count > 0)
                    {
                        // 个别模板的“待补插”名称来自图纸视图标注（含 @工程图视图N 后缀），
                        // 在零件里找不到对应 display dimension，标记时会触发 RPC_E_SERVERFAULT。
                        // 这类补插失败不应中断整个同步：记录警告后跳过，继续删孤儿/标题栏/保存。
                        bool insertOk = true;
                        try
                        {
                            stage = "mark-dims/activate-part";
                            LogStage(sessionId, "mark-activate-part");
                            EnsureOpenActive(copyPath);
                            stage = "mark-dims/set-flags";
                            LogStage(sessionId, "mark-set-flags count=" + insert.Count);
                            var marks = RunSw(delegate(SwDirect sw) { return sw.MarkDimensionsForDrawing(insert, true); });
                            LogStage(sessionId, "mark-done changed=" +
                                DirectJson.AsList(DirectJson.Get(marks, "changed")).Count);
                            stage = "insert-dims";
                            LogStage(sessionId, "insert-activate-drawing");
                            EnsureOpenActive(drawingPath);
                            Dictionary<string, object> added;
                            LogStage(sessionId, "insert-call-InsertModelAnnotations3");
                            try
                            {
                                added = RunSw(delegate(SwDirect sw) { return sw.DrawingInsertModelDimensions(); });
                                LogStage(sessionId, "insert-call-done added=" +
                                    DirectJson.AsList(DirectJson.Get(added, "added")).Count);
                            }
                            finally
                            {
                                stage = "restore-marks";
                                LogStage(sessionId, "restore-marks-start");
                                var changed = DirectJson.AsList(DirectJson.Get(marks, "changed"));
                                if (changed.Count > 0)
                                {
                                    EnsureOpenActive(copyPath);
                                    RunSw(delegate(SwDirect sw) { return sw.RestoreDimensionMarks(changed); });
                                    EnsureOpenActive(drawingPath);
                                }
                                LogStage(sessionId, "restore-marks-done");
                            }
                            stage = "delete-dropped";
                            LogStage(sessionId, "delete-dropped-start");
                            var plannedSet = new HashSet<string>(insert, StringComparer.Ordinal);
                            var keepDrop = DirectDrawingSync.KeepInserted(
                                DirectJson.AsList(DirectJson.Get(added, "added")), plannedSet);
                            actions["inserted"] = DirectJson.Get(keepDrop, "keep");
                            actions["insert_dropped"] = DirectJson.Get(keepDrop, "drop");
                            var drop = DirectJson.AsList(DirectJson.Get(keepDrop, "drop"));
                            if (drop.Count > 0)
                                RunSw(delegate(SwDirect sw) { return sw.DrawingDeleteDimensions(drop); });
                            LogStage(sessionId, "delete-dropped-done");
                        }
                        catch (Exception insertExc)
                        {
                            insertOk = false;
                            comFault = IsComServerFault(insertExc);
                            actions["insert_warning"] = "补插 " + insert.Count +
                                " 个尺寸时跳过：" + insertExc.Message;
                            LogStage(sessionId, "insert-failed comFault=" + comFault +
                                " msg=" + insertExc.Message);
                            try { EnsureOpenActive(drawingPath); }
                            catch (Exception) { }
                        }
                        actions["insert_ok"] = insertOk;
                    }
                    LogStage(sessionId, "insert-phase-end comFault=" + comFault);
                    if (comFault)
                    {
                        // 服务端 COM 已故障：继续 ForceRebuild3/SaveDocument 会触发
                        // sldapiu.dll  native 访问违规，直接终止 SolidWorks 进程。
                        actions["sync_aborted"] = "SolidWorks COM 服务故障，已停止后续写操作";
                        LogStage(sessionId, "abort-before-sync-fields");
                    }
                    else
                    {
                    stage = "sync-fields";
                    LogStage(sessionId, "sync-fields-start");
                    var fields = new Dictionary<string, object>();
                    foreach (KeyValuePair<string, object> pair in
                        DirectJson.AsDict(DirectJson.Get(planned, "sync_fields")))
                    {
                        var field = DirectJson.AsDict(pair.Value);
                        if (field != null && DirectJson.Get(field, "after") != null)
                            fields[pair.Key] = DirectJson.Get(field, "after");
                    }
                    if (fields.Count > 0)
                    {
                        var info = RunSw(delegate(SwDirect sw) { return sw.DrawingSetInfo(fields); });
                        actions["fields"] = DirectJson.Get(info, "applied");
                        actions["notes"] = LinkedNoteTexts(DirectJson.AsList(DirectJson.Get(info, "notes")));
                    }
                    LogStage(sessionId, "sync-fields-done");
                    stage = "save-drawing";
                    LogStage(sessionId, "save-drawing-start");
                    RunSw(delegate(SwDirect sw) { return sw.SaveDocument(drawingPath); });
                    LogStage(sessionId, "save-drawing-done");
                    }
                }
                catch (Exception exc)
                {
                    LogStage(sessionId, "failed stage=" + stage + " msg=" + exc.Message);
                    string advice = TplGuard.IsComServerFault(exc)
                        ? TplGuard.SwRestartRemedy
                        : "请检查零件/图纸副本是否可正常打开；修正后重新执行差异检查与同步。";
                    throw new TplUserException("图纸同步失败（" + stage + "）：" + exc.Message,
                        "图纸同步/" + stage, advice, exc);
                }

                Dictionary<string, object> after = null;
                try { after = RunSw(delegate(SwDirect sw) { return sw.DrawingStatus(); }); }
                catch (Exception) { LogStage(sessionId, "after-status-unavailable"); }
                _db.Execute("UPDATE edit_session SET drawing_sync_json = @p0 WHERE id = @p1",
                    DirectJson.Stringify(DirectDrawingSync.SyncSummary(diff,
                        DirectJson.AsDict(actions))), sessionId);
                LogStage(sessionId, "apply-done");
                return DirectJson.Dict("ok", true, "session_id", sessionId, "diff", diff,
                    "actions", actions, "drawing", DrawingBrief(after),
                    "drawing_auto_opened", autoOpened,
                    "drawing_copy", DirectJson.Str(row, "drawing_path"));
            }
        }

        public Dictionary<string, object> DrawingSyncInfo(long sessionId)
        {
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                if (DirectJson.Get(row, "drawing_path") == null)
                    throw new InvalidOperationException("尚未打开该会话的图纸副本");
                var template = _db.One("SELECT * FROM template WHERE id = @p0", row["template_id"]);
                EnsureOpenActive(DirectJson.Str(row, "drawing_path"));
                var current = RunSw(delegate(SwDirect sw)
                {
                    return sw.PartSnapshotAt(DirectJson.Str(row, "copy_path"));
                });
                var fields = new Dictionary<string, object>();
                string name = DirectDrawingSync.DisplayName(DirectJson.Str(template, "code"),
                                                              DirectJson.Str(template, "name"));
                if (!string.IsNullOrEmpty(name))
                    fields["名称"] = name;
                object massKg = DirectJson.Get(
                    DirectJson.AsDict(DirectJson.Get(current, "mass_properties")), "mass_kg");
                string weight = DirectDrawingSync.WeightText(massKg);
                if (!string.IsNullOrEmpty(weight))
                    fields["重量"] = weight;
                var info = RunSw(delegate(SwDirect sw) { return sw.DrawingSetInfo(fields); });
                RunSw(delegate(SwDirect sw) { return sw.SaveDocument(DirectJson.Str(row, "drawing_path")); });
                return DirectJson.Dict("ok", true, "session_id", sessionId,
                    "applied", DirectJson.Get(info, "applied"),
                    "notes", LinkedNoteTexts(DirectJson.AsList(DirectJson.Get(info, "notes"))));
            }
        }

        public Dictionary<string, object> DrawingSaveAs(long sessionId, string drawingNo, string name)
        {
            TplGuard.SessionId(sessionId);
            lock (_gate)
            {
                var row = SessionRow(sessionId);
                if (DirectJson.Get(row, "drawing_path") == null)
                    throw new TplUserException("尚未打开该会话的图纸副本", "入参校验",
                        "请先点击“打开图纸”，再执行改图号另存。");
                string no = DirectDrawingSync.SafeDrawingNo(drawingNo);
                var fields = new Dictionary<string, object>();
                fields["图号"] = no;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(name.Trim()))
                    fields["名称"] = name.Trim();
                EnsureOpenActive(DirectJson.Str(row, "drawing_path"));
                string currentPath = DirectJson.Str(row, "drawing_path");
                string target = Path.Combine(Path.GetDirectoryName(currentPath) ?? "", no + ".SLDDRW");
                bool same = SwDirect.SamePath(target, currentPath);
                if (!same && File.Exists(target))
                    throw new TplUserException("图号文件名已存在：" + Path.GetFileName(target),
                        "入参校验", "请换一个图号，或先移走同名文件后重试。");
                Dictionary<string, object> info;
                Dictionary<string, object> saved;
                try
                {
                    info = RunSw(delegate(SwDirect sw) { return sw.DrawingSetInfo(fields); });
                    saved = same
                        ? RunSw(delegate(SwDirect sw) { return sw.SaveDocument(target); })
                        : RunSw(delegate(SwDirect sw) { return sw.DrawingSaveAs(target); });
                }
                catch (Exception exc)
                {
                    throw new TplUserException("另存图纸失败：" + exc.Message, "另存图纸",
                        TplGuard.RemedyFor(exc), exc);
                }
                string savedPath = DirectJson.Str(saved, "path");
                _db.Execute("UPDATE edit_session SET drawing_path = @p0, drawing_no = @p1 WHERE id = @p2",
                            savedPath, no, sessionId);
                return DirectJson.Dict("ok", true, "session_id", sessionId, "drawing_no", no,
                    "path", savedPath, "title", DirectJson.Get(saved, "title"),
                    "applied", DirectJson.Get(info, "applied"),
                    "notes", LinkedNoteTexts(DirectJson.AsList(DirectJson.Get(info, "notes"))));
            }
        }
    }
}
