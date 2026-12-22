using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>
    /// P2 实图探针：复制同一图纸两次模拟同名输入，验证逐张报告、失败隔离与协作式取消。
    /// </summary>
    internal static class BatchProbe
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length < 4)
            {
                Console.Error.WriteLine("Usage: BatchProbe.exe <src.SLDDRW> <profile.json> <outDir> <report.txt>");
                return 2;
            }
            string source = Path.GetFullPath(args[0]);
            string profile = Path.GetFullPath(args[1]);
            string outDir = Path.GetFullPath(args[2]);
            string reportPath = Path.GetFullPath(args[3]);
            var lines = new List<string>();
            ISldWorks sw = null;
            BatchReport report = null;
            try
            {
                sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
                string root = Path.GetDirectoryName(reportPath);
                // 探针自清理：上一轮遗留的测试文档必须关闭，否则同名文件在 SW 中仍被占用。
                object openDocs = sw.GetDocuments();
                System.Collections.IEnumerable openList = openDocs as System.Collections.IEnumerable;
                if (openList != null)
                    foreach (object entry in openList)
                    {
                        ModelDoc2 open = entry as ModelDoc2;
                        if (open == null) continue;
                        string openPath = open.GetPathName();
                        if (!string.IsNullOrEmpty(openPath) &&
                            openPath.IndexOf(root, StringComparison.OrdinalIgnoreCase) >= 0)
                            sw.CloseDoc(openPath);
                    }
                string inA = Path.Combine(root, "batch-input-a");
                string inB = Path.Combine(root, "batch-input-b");
                Directory.CreateDirectory(inA);
                Directory.CreateDirectory(inB);
                Directory.CreateDirectory(outDir);
                string a = Path.Combine(inA, "BatchSame.SLDDRW");
                string b = Path.Combine(inB, "BatchSame.slddrw");
                File.Copy(source, a, true);
                File.Copy(source, b, true);
                string missing = Path.Combine(root, "missing.SLDDRW");
                if (File.Exists(missing)) File.Delete(missing);

                ModelDoc2 active = sw.ActiveDoc as ModelDoc2;
                string originalActive = active == null ? "" : active.GetPathName();
                lines.Add("ORIGINAL_ACTIVE " + originalActive);
                if (active != null) lines.Add("ORIGINAL_DIRTY " + active.GetSaveFlag());

                var sources = BatchRules.Normalize(new string[] { a, b, missing }, outDir);
                var items = new List<BatchItemResult>();
                foreach (BatchSource item in sources) items.Add(BatchRules.Pending(item));
                lines.Add("PLANNED " + sources[0].OutputName + " / " + sources[1].OutputName);

                var service = new BatchExportService(sw);
                report = service.Run(items, profile, outDir, new BatchOptions { MaxRetries = 0, SaveDirty = false },
                    new BatchCancel(), item =>
                    {
                        Console.WriteLine("PROGRESS " + Path.GetFileName(item.SourcePath) + " " + item.Status +
                            " attempt=" + item.Attempts + " " + item.TotalMs + "ms");
                        object docsNow = sw.GetDocuments();
                        System.Collections.IEnumerable listNow = docsNow as System.Collections.IEnumerable;
                        if (listNow != null)
                            foreach (object entry in listNow)
                            {
                                ModelDoc2 open = entry as ModelDoc2;
                                if (open != null) lines.Add("OPEN_DOC " + item.Status + " " + open.GetPathName());
                            }
                    });
                lines.Add(report.Summary());
                foreach (BatchItemResult item in report.Items)
                {
                    lines.Add("ITEM " + Path.GetFileName(item.SourcePath) + " " + item.Status +
                        " attempts=" + item.Attempts + " output=" + item.OutputPath +
                        " verify=" + item.VerificationStatus + " " + item.TimingText);
                    if (!string.IsNullOrEmpty(item.Error)) lines.Add("  ERROR " + item.Error);
                }
                bool distinctNames = sources[0].OutputName != sources[1].OutputName;
                bool outputsExist = File.Exists(report.Items[0].OutputPath) && File.Exists(report.Items[1].OutputPath);
                bool missingIsolated = report.Items[2].Status == "失败";
                lines.Add("CHECK " + (distinctNames && outputsExist && missingIsolated ? "PASS" : "FAIL"));

                // 协作式取消：第一张完成后置位，第二张应标记取消且不生成输出。
                var cancel = new BatchCancel();
                string c = Path.Combine(inA, "BatchCancel.SLDDRW");
                string d = Path.Combine(inB, "BatchCancel.SLDDRW");
                File.Copy(source, c, true);
                File.Copy(source, d, true);
                var cancelSources = BatchRules.Normalize(new string[] { c, d }, outDir);
                var cancelItems = new List<BatchItemResult>();
                foreach (BatchSource item in cancelSources) cancelItems.Add(BatchRules.Pending(item));
                BatchReport cancelReport = service.Run(cancelItems, profile, outDir,
                    new BatchOptions { MaxRetries = 0, SaveDirty = false }, cancel, item =>
                    {
                        if (item.Status == "成功" || item.Status == "验证失败" || item.Status == "部分成功" ||
                            item.Status == "失败") cancel.Cancel();
                    });
                lines.Add("CANCEL " + cancelReportSummary(cancelReport));
                bool cancelWorked = cancelReport.Items[0].Status != "取消" &&
                    cancelReport.Items[1].Status == "取消" &&
                    string.IsNullOrEmpty(cancelReport.Items[1].OutputPath);
                lines.Add("CANCEL_CHECK " + (cancelWorked ? "PASS" : "FAIL"));

                active = sw.ActiveDoc as ModelDoc2;
                string finalActive = active == null ? "" : active.GetPathName();
                lines.Add("FINAL_ACTIVE " + finalActive);
                lines.Add("RESTORE_CHECK " + (string.Equals(originalActive, finalActive, StringComparison.OrdinalIgnoreCase) ? "PASS" : "FAIL"));
            }
            catch (Exception exc)
            {
                lines.Add("EXCEPTION " + exc);
            }
            finally
            {
                string dir = Path.GetDirectoryName(reportPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllLines(reportPath, lines.ToArray(), new System.Text.UTF8Encoding(false));
                Console.WriteLine("REPORT " + reportPath);
            }
            string text = File.ReadAllText(reportPath);
            return text.Contains("CHECK PASS") && text.Contains("CANCEL_CHECK PASS") &&
                   text.Contains("RESTORE_CHECK PASS") ? 0 : 1;
        }

        private static string cancelReportSummary(BatchReport report)
        {
            return report == null ? "null" : report.Summary();
        }
    }
}
