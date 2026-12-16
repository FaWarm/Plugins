using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SwTplAddin;

namespace DirectSmoke
{
    /// <summary>
    /// 进程内直连链路实机验收：不经过 Python 网关，直接调用 TplDirectService。
    /// 默认跑 M2（打开副本/改参/定位/撤销/保存/关闭）+ M3（图纸打开/差异/应用/同步/图号另存）。
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string code = args.Length > 0 ? args[0] : "RP-11-18A(吸尘箱盖)";
            var watch = Stopwatch.StartNew();
            try { CloseStaleDirectSmokeDocuments(); }
            catch (Exception exc) { Console.WriteLine("cleanup skipped: " + exc.Message); }

            var service = new TplDirectService();
            try
            {
                var health = service.Health();
                Require(DirectJson.Bool(health, "ok"), "health.ok");
                Require(DirectJson.Str(health, "mode") == "direct", "health.mode=direct");
                Console.WriteLine("health: mode={0} templates={1} sw_connected={2}",
                    DirectJson.Str(health, "mode"),
                    DirectJson.Num(health, "templates"),
                    DirectJson.Bool(health, "sw_connected"));

                var listing = service.ListTemplates();
                Require(DirectJson.Num(listing, "count") >= 20, "list templates >= 20");
                Console.WriteLine("list: {0} templates", DirectJson.Num(listing, "count"));

                var detail = service.TemplateDetail(code);
                var paramRows = DirectJson.Rows(detail, "params");
                Require(paramRows.Count > 0, "template params");
                var thumb = service.Image(DirectJson.Str(detail, "thumb_url"));
                Require(thumb != null && thumb.Length > 0, "thumb bytes");

                var keyParam = paramRows.FirstOrDefault(p => DirectJson.Bool(p, "is_key")) ?? paramRows[0];
                string paramName = DirectJson.Str(keyParam, "name");
                object shotUrl = DirectJson.Get(keyParam, "shot_url");
                if (shotUrl != null)
                {
                    var shot = service.Image(Convert.ToString(shotUrl, CultureInfo.InvariantCulture));
                    Require(shot != null && shot.Length > 0, "shot bytes");
                }
                Console.WriteLine("detail: {0} params, key={1}, thumb={2} bytes",
                    paramRows.Count, paramName, thumb.Length);

                var opened = service.OpenTemplate(code, "direct-smoke");
                long sessionId = Convert.ToInt64(DirectJson.Num(opened, "session_id"), CultureInfo.InvariantCulture);
                string copyPath = DirectJson.Str(opened, "copy_path");
                Require(sessionId > 0, "open session_id");
                Require(File.Exists(copyPath), "part copy exists");
                Console.WriteLine("open: session={0} copy={1}", sessionId, Path.GetFileName(copyPath));

                var snapshot = SwComHost.Instance.Run(delegate
                {
                    var sw = (ISldWorks)Marshal.GetActiveObject("SldWorks.Application");
                    return new SwDirect(sw).PartSnapshotAt(copyPath);
                });
                var snapDims = DirectJson.AsList(DirectJson.Get(snapshot, "dimensions"));
                Console.WriteLine("snapshot dims: " + string.Join(" | ",
                    snapDims.Select(x => DirectJson.Str(DirectJson.AsDict(x), "name")).Take(12)));

                double before = DirectJson.Num(keyParam, "value");
                double after = before + 1.0;
                var changed = service.SetParam(sessionId, paramName, after);
                Require(DirectJson.Bool(changed, "ok"), "set param ok");

                var located = service.Locate(sessionId, paramName);
                Console.WriteLine("set/locate: {0} {1} -> {2}, located={3}",
                    paramName, before, after, DirectJson.Bool(located, "selected"));

                var undone = service.Undo(sessionId);
                Require(DirectJson.Bool(undone, "ok"), "undo ok");
                Console.WriteLine("undo: remaining={0}", DirectJson.Num(undone, "remaining"));

                var saved = service.Save(sessionId);
                Require(DirectJson.Bool(saved, "ok"), "save part ok");
                Console.WriteLine("save: sha={0}", DirectJson.Str(saved, "copy_sha256"));

                var drawing = service.DrawingOpen(sessionId);
                Require(DirectJson.Bool(drawing, "ok"), "drawing open ok");
                var brief = DirectJson.AsDict(DirectJson.Get(drawing, "drawing"));
                Console.WriteLine("drawing open: {0}, dimensions={1}",
                    Path.GetFileName(DirectJson.Str(brief, "path")),
                    DirectJson.Num(brief, "dimension_count"));

                var diffResult = service.DrawingDiff(sessionId);
                Require(DirectJson.Bool(diffResult, "ok"), "drawing diff ok");
                var diff = DirectJson.AsDict(DirectJson.Get(diffResult, "diff"));
                var planned = DirectJson.AsDict(DirectJson.Get(diff, "planned"));
                var insertNames = DirectJson.Strings(DirectJson.Get(planned, "insert"));
                Console.WriteLine("diff: insert={0} delete={1} sync_fields={2}",
                    insertNames.Count,
                    DirectJson.AsList(DirectJson.Get(planned, "delete")).Count,
                    DirectJson.AsDict(DirectJson.Get(planned, "sync_fields")).Count);
                Console.WriteLine("insert names: " + string.Join(" | ", insertNames.Take(12)));

                var applied = service.DrawingApply(sessionId);
                Require(DirectJson.Bool(applied, "ok"), "drawing apply ok");
                var actions = DirectJson.AsDict(DirectJson.Get(applied, "actions"));
                Console.WriteLine("apply: inserted={0} deleted={1} dropped={2}",
                    DirectJson.AsList(DirectJson.Get(actions, "inserted")).Count,
                    DirectJson.AsList(DirectJson.Get(actions, "deleted")).Count,
                    DirectJson.AsList(DirectJson.Get(actions, "insert_dropped")).Count);

                var sync = service.DrawingSyncInfo(sessionId);
                Require(DirectJson.Bool(sync, "ok"), "drawing sync info ok");
                Console.WriteLine("sync-info: applied={0}",
                    DirectJson.AsDict(DirectJson.Get(sync, "applied")).Count);

                string drawingNo = "SMOKE-" + Guid.NewGuid().ToString("N").Substring(0, 10).ToUpperInvariant();
                var savedAs = service.DrawingSaveAs(sessionId, drawingNo, null);
                Require(DirectJson.Bool(savedAs, "ok"), "drawing save-as ok");
                string savedPath = DirectJson.Str(savedAs, "path");
                Require(File.Exists(savedPath), "drawing saved path exists");
                Console.WriteLine("save-as: {0}", Path.GetFileName(savedPath));

                var closed = service.Close(sessionId);
                Require(DirectJson.Bool(closed, "ok"), "close session ok");
                Console.WriteLine("close: {0} documents", DirectJson.AsList(DirectJson.Get(closed, "closed")).Count);

                Console.WriteLine("PASS: direct M2+M3 chain in {0} ms", watch.ElapsedMilliseconds);
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine("FAIL: " + exc.Message);
                return 2;
            }
            finally
            {
                service.Dispose();
            }
        }

        private static void CloseStaleDirectSmokeDocuments()
        {
            int closed = SwComHost.Instance.Run(delegate
            {
                var sw = (ISldWorks)Marshal.GetActiveObject("SldWorks.Application");
                var direct = new SwDirect(sw);
                var paths = new List<string>();
                foreach (object raw in DirectJson.ComArray(sw.GetDocuments()))
                {
                    var doc = raw as IModelDoc2;
                    if (doc == null) continue;
                    string path = doc.GetPathName();
                    if (path.IndexOf("direct-smoke", StringComparison.OrdinalIgnoreCase) >= 0)
                        paths.Add(path);
                }
                foreach (string path in paths)
                {
                    Console.WriteLine("closing stale: " + path);
                    direct.CloseDocumentPath(path, true);
                }
                return paths.Count;
            });
            if (closed > 0)
                Console.WriteLine("cleanup: closed {0} stale direct-smoke document(s)", closed);
        }

        private static void Require(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("assert failed: " + label);
        }
    }
}
