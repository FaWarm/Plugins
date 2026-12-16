using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SwTplAddin;

namespace DeliverTest
{
    /// <summary>
    /// 交付演示：打开一个模板副本 → 修改一个关键尺寸 → 定位 → 图纸差异/同步 →
    /// 把零件和图纸另存到桌面测试文件夹。每一步输出 STEP 行，便于逐步截图。
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string code = args.Length > 0 ? args[0] : "RP-11-17(尼龙刷)";
            string folder = args.Length > 1 ? args[1] : Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory), "SW-Tpl-Test");
            double delta = args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 2.0;
            // 第 4 个可选参数：另存图号；留空则零件与图纸沿用原文件名。
            string drawingNo = args.Length > 3 && !string.IsNullOrWhiteSpace(args[3]) ? args[3] : null;

            Directory.CreateDirectory(folder);
            var watch = Stopwatch.StartNew();
            CloseStaleWorkspaceDocuments();
            var service = new TplDirectService();
            try
            {
                Step("0", "health", () =>
                {
                    var h = service.Health();
                    Require(DirectJson.Bool(h, "ok"), "health");
                    return "templates=" + DirectJson.Num(h, "templates") +
                           " sw=" + DirectJson.Bool(h, "sw_connected");
                });

                Dictionary<string, object> detail = null;
                List<Dictionary<string, object>> paramRows = null;
                Step("1", "detail:" + code, () =>
                {
                    detail = service.TemplateDetail(code);
                    paramRows = DirectJson.Rows(detail, "params");
                    Require(paramRows.Count > 0, "params");
                    string description = string.Join(", ", paramRows.Take(4).Select(p =>
                        DirectJson.Str(p, "name") + "=" + DirectJson.Str(p, "value") + DirectJson.Str(p, "unit")));
                    return paramRows.Count + " params: " + description;
                });

                var key = paramRows.FirstOrDefault(p => DirectJson.Bool(p, "is_key")) ?? paramRows[0];
                string paramName = DirectJson.Str(key, "name");
                double before = DirectJson.Num(key, "value");
                double after = before + delta;
                long sessionId = 0;
                string copyPath = "";
                Step("2", "open-part-copy", () =>
                {
                    var opened = service.OpenTemplate(code, "deliver-test");
                    sessionId = Convert.ToInt64(DirectJson.Num(opened, "session_id"), CultureInfo.InvariantCulture);
                    copyPath = DirectJson.Str(opened, "copy_path");
                    Require(sessionId > 0 && File.Exists(copyPath), "open");
                    return "session=" + sessionId + " file=" + Path.GetFileName(copyPath);
                });

                Step("3", "set-dimension:" + paramName, () =>
                {
                    var changed = service.SetParam(sessionId, paramName, after);
                    Require(DirectJson.Bool(changed, "ok"), "setparam");
                    return paramName + ": " + before.ToString("0.###", CultureInfo.InvariantCulture) +
                           " -> " + after.ToString("0.###", CultureInfo.InvariantCulture) +
                           " rebuild=" + DirectJson.Bool(changed, "rebuild_ok");
                });

                Step("4", "locate-dimension", () =>
                {
                    var located = service.Locate(sessionId, paramName);
                    return "selected=" + DirectJson.Bool(located, "selected") +
                           " zoomed=" + DirectJson.Bool(located, "zoomed");
                });

                Step("5", "open-drawing", () =>
                {
                    var drawing = service.DrawingOpen(sessionId);
                    Require(DirectJson.Bool(drawing, "ok"), "drawing open");
                    var brief = DirectJson.AsDict(DirectJson.Get(drawing, "drawing"));
                    return "dims=" + DirectJson.Num(brief, "dimension_count");
                });

                Step("6", "diff-drawing", () =>
                {
                    var diffResult = service.DrawingDiff(sessionId);
                    Require(DirectJson.Bool(diffResult, "ok"), "diff");
                    var diff = DirectJson.AsDict(DirectJson.Get(diffResult, "diff"));
                    var planned = DirectJson.AsDict(DirectJson.Get(diff, "planned"));
                    return "insert=" + DirectJson.Strings(DirectJson.Get(planned, "insert")).Count +
                           " delete=" + DirectJson.AsList(DirectJson.Get(planned, "delete")).Count;
                });

                Step("7", "apply-2d-sync", () =>
                {
                    var applied = service.DrawingApply(sessionId);
                    Require(DirectJson.Bool(applied, "ok"), "apply");
                    var actions = DirectJson.AsDict(DirectJson.Get(applied, "actions"));
                    return "inserted=" + DirectJson.AsList(DirectJson.Get(actions, "inserted")).Count +
                           " deleted=" + DirectJson.AsList(DirectJson.Get(actions, "deleted")).Count;
                });

                Step("8", "save-as-to-desktop-folder", () =>
                {
                    var saved = service.SaveAsToFolder(sessionId, folder, drawingNo);
                    Require(DirectJson.Bool(saved, "ok"), "saveas folder");
                    var files = DirectJson.AsList(DirectJson.Get(saved, "files"));
                    var names = files.Select(f => Path.GetFileName(DirectJson.Str(DirectJson.AsDict(f), "path")));
                    return "folder=" + DirectJson.Str(saved, "folder") + " files=" + string.Join(", ", names);
                });

                Step("9", "close-session", () =>
                {
                    var closed = service.Close(sessionId);
                    return "closed=" + DirectJson.AsList(DirectJson.Get(closed, "closed")).Count;
                });

                Console.WriteLine("PASS deliver in " + watch.ElapsedMilliseconds + " ms; folder=" + folder);
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine("FAIL: " + exc.Message + "\n" + exc.StackTrace);
                return 2;
            }
            finally
            {
                service.Dispose();
            }
        }

        private static void CloseStaleWorkspaceDocuments()
        {
            SwComHost.Instance.Run(delegate
            {
                var sw = (ISldWorks)Marshal.GetActiveObject("SldWorks.Application");
                var direct = new SwDirect(sw);
                var paths = new List<string>();
                foreach (object raw in DirectJson.ComArray(sw.GetDocuments()))
                {
                    var doc = raw as IModelDoc2;
                    if (doc == null) continue;
                    string path = doc.GetPathName();
                    if (!string.IsNullOrEmpty(path) &&
                        path.IndexOf("workspace", StringComparison.OrdinalIgnoreCase) >= 0)
                        paths.Add(path);
                }
                foreach (string path in paths)
                    direct.CloseDocumentPath(path, true);
                if (paths.Count > 0)
                    Console.WriteLine("cleanup: closed " + paths.Count + " stale workspace document(s)");
                return true;
            });
        }

        private static void Step(string number, string label, Func<string> action)
        {
            Console.WriteLine("STEP " + number + " BEGIN " + label);
            var result = action();
            Console.WriteLine("STEP " + number + " END   " + result);
        }

        private static void Require(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("assert failed: " + label);
        }
    }
}
