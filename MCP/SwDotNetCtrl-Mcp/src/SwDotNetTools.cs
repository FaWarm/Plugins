using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SwTplAddin;

namespace SwDotNetCtrlMcp
{
    /// <summary>
    /// MCP 工具实现层：复用 Add-in 的 .NET 直连服务，不经过 Python/HTTP。
    /// 所有 SolidWorks COM 调用仍固定在 SwComHost 的 STA 线程串行执行。
    /// </summary>
    public sealed class SwDotNetTools : IDisposable
    {
        private const string ServerName = "SwDotNetCtrl-Mcp";
        private const string ServerVersion = "1.0.0";

        private readonly TplDirectService _tpl;
        private readonly TplDirectConfig _config;
        private readonly string _workspaceRoot;
        private bool _disposed;

        public SwDotNetTools()
        {
            _tpl = new TplDirectService();
            _config = TplDirectConfig.Load();
            _workspaceRoot = Path.GetFullPath(Path.Combine(_config.LibraryRoot, "workspace"));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _tpl.Dispose();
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
                throw new InvalidOperationException("无法连接运行中的 SolidWorks，请先启动 SolidWorks：" + exc.Message);
            }
        }

        private static T RunSw<T>(Func<SwDirect, T> action)
        {
            return SwComHost.Instance.Run(delegate { return action(new SwDirect(ConnectSw())); });
        }

        private static void ActSw(Action<SwDirect> action)
        {
            SwComHost.Instance.Run(delegate { action(new SwDirect(ConnectSw())); return true; });
        }

        private static string DocType(int type)
        {
            if (type == 1) return "part";
            if (type == 2) return "assembly";
            if (type == 3) return "drawing";
            return "other";
        }

        // ---------- 参数辅助 ----------

        private static string ArgStr(Dictionary<string, object> args, string key)
        {
            object value;
            if (args != null && args.TryGetValue(key, out value) && value != null)
                return Convert.ToString(value, CultureInfo.InvariantCulture);
            return null;
        }

        private static string ArgStr(Dictionary<string, object> args, string key, string fallback)
        {
            string value = ArgStr(args, key);
            return string.IsNullOrEmpty(value) ? fallback : value;
        }

        private static string ArgRequiredStr(Dictionary<string, object> args, string key)
        {
            string value = ArgStr(args, key);
            if (string.IsNullOrEmpty(value))
                throw new TplUserException("缺少必填参数：" + key, "入参校验",
                    "请通过工具 schema 传入 " + key + " 后重试。");
            return value;
        }

        private static long ArgLong(Dictionary<string, object> args, string key)
        {
            string value = ArgRequiredStr(args, key);
            long result;
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
                throw new TplUserException("参数 " + key + " 必须是整数：" + value, "入参校验",
                    "请传入合法的整数后重试。");
            if (key == "session_id")
                TplGuard.SessionId(result);
            return result;
        }

        private static double ArgDouble(Dictionary<string, object> args, string key)
        {
            string value = ArgStr(args, key);
            if (string.IsNullOrEmpty(value) && key == "value")
                value = ArgStr(args, "value_mm");
            if (string.IsNullOrEmpty(value))
                throw new TplUserException("缺少必填参数：" + key, "入参校验",
                    "请通过工具 schema 传入 " + key + " 后重试。");
            double result;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
                throw new TplUserException("参数 " + key + " 必须是数字：" + value, "入参校验",
                    "请传入普通数字（不要使用 NaN/Infinity）后重试。");
            return TplGuard.Finite(result, key);
        }

        private static bool ArgBool(Dictionary<string, object> args, string key, bool fallback)
        {
            object value;
            if (args == null || !args.TryGetValue(key, out value) || value == null)
                return fallback;
            if (value is bool) return (bool)value;
            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1") return true;
            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) || text == "0") return false;
            return fallback;
        }

        private static List<object> ArgList(Dictionary<string, object> args, string key)
        {
            return DirectJson.AsList(DirectJson.Get(args, key));
        }

        private static List<string> ArgStrings(Dictionary<string, object> args, string key)
        {
            var list = DirectJson.Strings(DirectJson.Get(args, key));
            if (list.Count == 0)
                throw new ArgumentException("缺少必填参数：" + key);
            return list;
        }

        private static Dictionary<string, object> ArgDict(Dictionary<string, object> args, string key)
        {
            var value = DirectJson.AsDict(DirectJson.Get(args, key));
            if (value == null)
                throw new ArgumentException("缺少必填参数：" + key);
            return value;
        }

        private string RequireWorkspacePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("缺少必填参数：path");
            string full = Path.GetFullPath(path);
            string root = _workspaceRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? _workspaceRoot : _workspaceRoot + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("只允许操作 template_lib/workspace 下的副本：" + full);
            return full;
        }

        private string RequireWorkspaceActivePath()
        {
            var doc = DescribeDocument();
            string path = DirectJson.Str(doc, "path");
            if (string.IsNullOrEmpty(path))
                throw new InvalidOperationException("当前没有已保存的活动文档。");
            return RequireWorkspacePath(path);
        }

        // ---------- 系统 / 文档 ----------

        public Dictionary<string, object> ServerInfo()
        {
            string assemblyDir = Path.GetDirectoryName(typeof(SwDotNetTools).Assembly.Location);
            var processes = new List<string>();
            foreach (Process process in Process.GetProcessesByName("SLDWORKS"))
            {
                processes.Add(process.Id.ToString(CultureInfo.InvariantCulture));
                process.Dispose();
            }
            bool connected = false;
            string error = null;
            try { connected = DirectJson.Bool(Status(), "connected"); }
            catch (Exception exc) { error = exc.Message; }
            return DirectJson.Dict(
                "ok", true,
                "server", ServerName,
                "version", ServerVersion,
                "mode", "dotnet-direct",
                "assembly_dir", assemblyDir,
                "config", Path.Combine(assemblyDir, "direct.json"),
                "library_root", _config.LibraryRoot,
                "workspace_root", _workspaceRoot,
                "solidworks_processes", processes.ToArray(),
                "solidworks_connected", connected,
                "solidworks_error", error,
                "hint", "所有 SolidWorks 调用在专用 STA 线程串行执行；不需要 Python 网关或 Token。");
        }

        public Dictionary<string, object> Status()
        {
            try { return RunSw(delegate(SwDirect sw) { return sw.GetStatus(); }); }
            catch (Exception exc)
            {
                return DirectJson.Dict("ok", false, "connected", false, "error", exc.Message);
            }
        }

        public Dictionary<string, object> DescribeDocument()
        {
            return RunSw(delegate(SwDirect sw) { return sw.DescribeDocument(); });
        }

        public Dictionary<string, object> ListDocuments()
        {
            return SwComHost.Instance.Run(delegate
            {
                ISldWorks app = ConnectSw();
                IModelDoc2 active = app.ActiveDoc as IModelDoc2;
                string activeTitle = active == null ? null : active.GetTitle();
                var rows = new List<object>();
                foreach (object raw in DirectJson.ComArray(app.GetDocuments()))
                {
                    IModelDoc2 doc = raw as IModelDoc2;
                    if (doc == null) continue;
                    string title = doc.GetTitle();
                    rows.Add(DirectJson.Dict(
                        "title", title,
                        "path", doc.GetPathName(),
                        "type", DocType(doc.GetType()),
                        "modified", doc.GetSaveFlag(),
                        "active", string.Equals(title, activeTitle, StringComparison.OrdinalIgnoreCase)));
                }
                return DirectJson.Dict("ok", true, "count", rows.Count, "documents", rows.ToArray());
            });
        }

        public Dictionary<string, object> OpenDocument(Dictionary<string, object> args)
        {
            string path = RequireWorkspacePath(ArgRequiredStr(args, "path"));
            if (!File.Exists(path))
                throw new FileNotFoundException("文件不存在：" + path);
            return RunSw(delegate(SwDirect sw) { return sw.OpenDocument(path); });
        }

        public Dictionary<string, object> ActivateDocument(Dictionary<string, object> args)
        {
            string path = RequireWorkspacePath(ArgRequiredStr(args, "path"));
            ActSw(delegate(SwDirect sw) { sw.ActivateDocumentPath(path); });
            return DirectJson.Dict("ok", true, "path", path);
        }

        public Dictionary<string, object> SaveDocument(Dictionary<string, object> args)
        {
            string path = ArgStr(args, "path");
            if (string.IsNullOrEmpty(path))
                path = RequireWorkspaceActivePath();
            else
                path = RequireWorkspacePath(path);
            return RunSw(delegate(SwDirect sw) { return sw.SaveDocument(path); });
        }

        public Dictionary<string, object> CloseDocument(Dictionary<string, object> args)
        {
            string path = RequireWorkspacePath(ArgRequiredStr(args, "path"));
            bool force = ArgBool(args, "force", false);
            return RunSw(delegate(SwDirect sw) { return sw.CloseDocumentPath(path, force); });
        }

        public Dictionary<string, object> PartSnapshot(Dictionary<string, object> args)
        {
            string path = ArgStr(args, "path");
            if (string.IsNullOrEmpty(path))
                path = RequireWorkspaceActivePath();
            else
                path = RequireWorkspacePath(path);
            return RunSw(delegate(SwDirect sw) { return sw.PartSnapshotAt(path); });
        }

        public Dictionary<string, object> ListFeatures(Dictionary<string, object> args)
        {
            Dictionary<string, object> snapshot = PartSnapshot(args);
            object rows = DirectJson.Get(snapshot, "features");
            return DirectJson.Dict("ok", true, "count", DirectJson.AsList(rows).Count, "features", rows);
        }

        public Dictionary<string, object> ListDimensions(Dictionary<string, object> args)
        {
            Dictionary<string, object> snapshot = PartSnapshot(args);
            object rows = DirectJson.Get(snapshot, "dimensions");
            return DirectJson.Dict("ok", true, "count", DirectJson.AsList(rows).Count, "dimensions", rows);
        }

        public Dictionary<string, object> GetMassProperties()
        {
            return RunSw(delegate(SwDirect sw) { return sw.GetMassProperties(); });
        }

        public Dictionary<string, object> SetDimension(Dictionary<string, object> args)
        {
            RequireWorkspaceActivePath();
            string name = ArgRequiredStr(args, "name");
            double value = ArgDouble(args, "value");
            return RunSw(delegate(SwDirect sw) { return sw.SetDimension(name, value); });
        }

        public Dictionary<string, object> LocateDimension(Dictionary<string, object> args)
        {
            RequireWorkspaceActivePath();
            string name = ArgRequiredStr(args, "name");
            return RunSw(delegate(SwDirect sw) { return sw.LocateDimension(name); });
        }

        // ---------- 图纸低层操作 ----------

        public Dictionary<string, object> DrawingDeleteDimensions(Dictionary<string, object> args)
        {
            RequireWorkspaceActivePath();
            var dims = ArgList(args, "model_dims");
            if (dims.Count == 0)
                throw new ArgumentException("缺少必填参数：model_dims");
            return RunSw(delegate(SwDirect sw) { return sw.DrawingDeleteDimensions(dims); });
        }

        public Dictionary<string, object> MarkDimensionsForDrawing(Dictionary<string, object> args)
        {
            RequireWorkspaceActivePath();
            var names = ArgStrings(args, "names");
            bool mark = ArgBool(args, "mark", true);
            return RunSw(delegate(SwDirect sw) { return sw.MarkDimensionsForDrawing(names, mark); });
        }

        public Dictionary<string, object> RestoreDimensionMarks(Dictionary<string, object> args)
        {
            RequireWorkspaceActivePath();
            var changes = ArgList(args, "changes");
            if (changes.Count == 0)
                throw new ArgumentException("缺少必填参数：changes");
            return RunSw(delegate(SwDirect sw) { return sw.RestoreDimensionMarks(changes); });
        }

        public Dictionary<string, object> DrawingInsertModelDimensions()
        {
            RequireWorkspaceActivePath();
            return RunSw(delegate(SwDirect sw) { return sw.DrawingInsertModelDimensions(); });
        }

        public Dictionary<string, object> DrawingSetInfo(Dictionary<string, object> args)
        {
            RequireWorkspaceActivePath();
            var fields = ArgDict(args, "fields");
            return RunSw(delegate(SwDirect sw) { return sw.DrawingSetInfo(fields); });
        }

        public Dictionary<string, object> DrawingSaveAs(Dictionary<string, object> args)
        {
            string path = RequireWorkspacePath(ArgRequiredStr(args, "path"));
            return RunSw(delegate(SwDirect sw) { return sw.DrawingSaveAs(path); });
        }

        // ---------- 模板库服务（M2/M3） ----------

        public Dictionary<string, object> TplHealth()
        {
            return _tpl.Health();
        }

        public Dictionary<string, object> TplList(Dictionary<string, object> args)
        {
            return _tpl.ListTemplates(ArgStr(args, "status"));
        }

        public Dictionary<string, object> TplDetail(Dictionary<string, object> args)
        {
            return _tpl.TemplateDetail(ArgRequiredStr(args, "code"));
        }

        public Dictionary<string, object> TplSourceList(Dictionary<string, object> args)
        {
            return _tpl.ListSources();
        }

        public Dictionary<string, object> TplSourceAdd(Dictionary<string, object> args)
        {
            return _tpl.AddSource(ArgRequiredStr(args, "label"), ArgRequiredStr(args, "root_path"),
                ArgStr(args, "note"));
        }

        public Dictionary<string, object> TplSourceUpdate(Dictionary<string, object> args)
        {
            return _tpl.UpdateSource(ArgLong(args, "source_id"), ArgRequiredStr(args, "label"),
                ArgStr(args, "root_path"), ArgStr(args, "note"));
        }

        public Dictionary<string, object> TplSourceDelete(Dictionary<string, object> args)
        {
            return _tpl.DeleteSource(ArgLong(args, "source_id"));
        }

        public Dictionary<string, object> TplSourceSet(Dictionary<string, object> args)
        {
            return _tpl.SetTemplateSource(ArgRequiredStr(args, "code"), ArgLong(args, "source_id"));
        }

        public Dictionary<string, object> TplImage(Dictionary<string, object> args)
        {
            string url = ArgRequiredStr(args, "url");
            byte[] bytes = _tpl.Image(url);
            string ext = Path.GetExtension(url).ToLowerInvariant();
            string mime = "application/octet-stream";
            if (ext == ".png") mime = "image/png";
            else if (ext == ".jpg" || ext == ".jpeg") mime = "image/jpeg";
            else if (ext == ".gif") mime = "image/gif";
            else if (ext == ".bmp") mime = "image/bmp";
            return DirectJson.Dict("ok", true, "encoding", "base64", "mime", mime,
                "bytes", bytes.Length, "data", Convert.ToBase64String(bytes));
        }

        public Dictionary<string, object> TplLinkDimensions(Dictionary<string, object> args)
        {
            string code = ArgRequiredStr(args, "code");
            int keyCount = 3;
            string text = ArgStr(args, "key_count");
            if (!string.IsNullOrEmpty(text))
            {
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out keyCount) || keyCount < 0)
                    throw new ArgumentException("参数 key_count 必须是非负整数：" + text);
            }
            return _tpl.LinkTemplateParams(code, keyCount);
        }

        public Dictionary<string, object> TplCaptureThumbnail(Dictionary<string, object> args)
        {
            return _tpl.CaptureTemplateThumbnail(ArgRequiredStr(args, "code"));
        }

        public Dictionary<string, object> TplCaptureMissingThumbnails()
        {
            return _tpl.CaptureMissingThumbnails();
        }

        public Dictionary<string, object> TplOpen(Dictionary<string, object> args)
        {
            string code = ArgRequiredStr(args, "code");
            string user = ArgStr(args, "user", System.Environment.UserName);
            return _tpl.OpenTemplate(code, user);
        }

        public Dictionary<string, object> TplSession(Dictionary<string, object> args)
        {
            return _tpl.GetSession(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplSetParam(Dictionary<string, object> args)
        {
            long id = ArgLong(args, "session_id");
            string name = ArgRequiredStr(args, "name");
            double value = ArgDouble(args, "value");
            return _tpl.SetParam(id, name, value);
        }

        public Dictionary<string, object> TplLocate(Dictionary<string, object> args)
        {
            return _tpl.Locate(ArgLong(args, "session_id"), ArgRequiredStr(args, "name"));
        }

        public Dictionary<string, object> TplUndo(Dictionary<string, object> args)
        {
            return _tpl.Undo(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplSave(Dictionary<string, object> args)
        {
            return _tpl.Save(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplClose(Dictionary<string, object> args)
        {
            return _tpl.Close(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplDrawingOpen(Dictionary<string, object> args)
        {
            return _tpl.DrawingOpen(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplDrawingDiff(Dictionary<string, object> args)
        {
            return _tpl.DrawingDiff(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplDrawingStatus(Dictionary<string, object> args)
        {
            return _tpl.DrawingStatus(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplDrawingApply(Dictionary<string, object> args)
        {
            return _tpl.DrawingApply(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplDrawingSyncInfo(Dictionary<string, object> args)
        {
            return _tpl.DrawingSyncInfo(ArgLong(args, "session_id"));
        }

        public Dictionary<string, object> TplDrawingSaveAs(Dictionary<string, object> args)
        {
            long id = ArgLong(args, "session_id");
            string drawingNo = ArgRequiredStr(args, "drawing_no");
            string name = ArgStr(args, "name");
            return _tpl.DrawingSaveAs(id, drawingNo, name);
        }
    }
}
