using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// P2：顺序批量导出。每张图独立计时、独立失败隔离、可重试、可取消。
    /// 单张图仍走 DwgExportService 的完整保存确认/核验链路；批处理不绕过任何安全门。
    /// 取消为协作式：只会在当前图纸导出结束后生效，避免中途破坏 SolidWorks 文档状态。
    /// </summary>
    public sealed class BatchExportService
    {
        private readonly ISldWorks _sw;
        private readonly DwgExportService _exporter;

        public BatchExportService(ISldWorks sw)
        {
            if (sw == null) throw new ArgumentNullException("sw");
            _sw = sw;
            _exporter = new DwgExportService(sw);
        }

        public BatchReport Run(IList<BatchItemResult> items, string profilePath, string outputFolder,
            BatchOptions options, BatchCancel cancel, Action<BatchItemResult> progress)
        {
            if (items == null) throw new ArgumentNullException("items");
            options = (options ?? new BatchOptions()).Clamped();
            var report = new BatchReport {
                StartedAt = DateTime.Now.ToString("s"),
                ProfilePath = profilePath,
                OutputFolder = outputFolder,
                Items = items
            };
            var watch = Stopwatch.StartNew();
            HashSet<string> initiallyOpen;
            bool canTrackOpenDocuments = TrySnapshotOpenPaths(out initiallyOpen);
            string originalActive = ActivePath();

            Directory.CreateDirectory(string.IsNullOrEmpty(outputFolder) ? "." : outputFolder);
            bool profileOk = !string.IsNullOrEmpty(profilePath) && File.Exists(profilePath);

            for (int index = 0; index < items.Count; index++)
            {
                BatchItemResult item = items[index];
                if (cancel != null && cancel.IsRequested)
                {
                    item.Status = "取消";
                    item.Error = "用户取消；尚未处理此图纸。";
                    if (progress != null) progress(item);
                    continue;
                }
                item.Attempts = 0;
                item.Error = "";
                item.Retryable = false;
                item.WorkingStartBytes = GC.GetTotalMemory(false);
                var itemWatch = Stopwatch.StartNew();

                bool permanentlyInvalid = false;
                string issue = Preflight(item, profileOk);
                if (issue != null)
                {
                    item.Status = "失败";
                    item.Error = issue;
                    item.Retryable = false;
                    permanentlyInvalid = true;
                    if (progress != null) progress(item);
                }

                while (!permanentlyInvalid && item.Attempts < options.MaxRetries + 1)
                {
                    if (cancel != null && cancel.IsRequested) break;
                    item.Attempts++;
                    item.Status = "处理中";
                    item.Error = "";
                    if (progress != null) progress(item);

                    var openWatch = Stopwatch.StartNew();
                    ModelDoc2 doc = null;
                    string workPath = "";
                    try
                    {
                        EnsureSourceSaved(item, options.SaveDirty);
                        // P2 同名保护：始终在同目录建立唯一名工作副本，避免 SW 拒绝打开同名图纸，
                        // 也避免批处理改动用户当前打开的原始文档。
                        workPath = MakeWorkCopy(item.SourcePath);
                        int errors = 0, warnings = 0;
                        doc = _sw.OpenDoc6(workPath, (int)swDocumentTypes_e.swDocDRAWING,
                            (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings) as ModelDoc2;
                        if (doc == null)
                            throw new InvalidOperationException("打开批次工作副本失败（errors=" + errors +
                                ", warnings=" + warnings + "）。");
                        if (doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                            throw new InvalidOperationException("源文件不是工程图，无法导出。");
                        if (doc.IsOpenedReadOnly())
                            throw new InvalidOperationException("图纸只读，已停止；未改动任何文件。");
                        if (doc.GetSaveFlag())
                            throw new InvalidOperationException("工作副本存在未保存改动，已跳过；原图未改动。");
                    }
                    catch (Exception ex)
                    {
                        item.OpenMs = openWatch.ElapsedMilliseconds;
                        item.Status = "失败";
                        item.Error = ex.Message;
                        item.Retryable = true;
                        if (progress != null) progress(item);
                        CloseWork(doc, workPath, item);
                        break;
                    }
                    item.OpenMs = openWatch.ElapsedMilliseconds;

                    var exportWatch = Stopwatch.StartNew();
                    try
                    {
                        // 工作副本来自已保存的原图或用户确认保存后的原图，不需要再次落盘。
                        ExportResult result = _exporter.Export(profilePath, outputFolder, false,
                            item.OutputName);
                        item.Messages.Clear();
                        item.Messages.AddRange(result.Messages);
                        item.OutputPath = result.OutputPath;
                        item.VerificationStatus = result.VerificationStatus;
                        item.VerificationEvidence = result.VerificationEvidence;
                        item.Summary = result.Summary;
                        item.Error = result.RecoveryFailed ? "环境恢复异常，请检查证据。" : "";
                        if (string.IsNullOrEmpty(item.OutputPath))
                        {
                            item.Status = "失败";
                            item.Error = "导出未生成输出文件。";
                            item.Retryable = true;
                        }
                        else if (result.VerificationStatus == "Failed")
                        {
                            item.Status = "验证失败";
                            item.Error = "核验失败，DWG 已保留供人工复核。";
                            item.Retryable = false;
                        }
                        else if (result.RecoveryFailed || !result.PolishComplete)
                            item.Status = "部分成功";
                        else
                            item.Status = "成功";
                    }
                    catch (Exception ex)
                    {
                        item.Status = "失败";
                        item.Error = ex.Message;
                        item.Summary = "失败：" + ex.Message;
                        item.Retryable = true;
                    }
                    item.ExportMs = exportWatch.ElapsedMilliseconds;

                    var closeWatch = Stopwatch.StartNew();
                    CloseWork(doc, workPath, item);
                    item.CloseMs = closeWatch.ElapsedMilliseconds;

                    if (progress != null) progress(item);
                    if (BatchRules.IsRetryable(item)) continue;
                    break;
                }

                if (cancel != null && cancel.IsRequested && item.Status != "成功" &&
                    item.Status != "验证失败" && item.Status != "部分成功")
                {
                    item.Status = "取消";
                    item.Error = "用户取消；后续步骤未执行。";
                }
                if (item.Status == "处理中")
                {
                    item.Status = "取消";
                    item.Error = "用户取消，未生成结果。";
                }

                item.TotalMs = itemWatch.ElapsedMilliseconds;
                item.WorkingEndBytes = GC.GetTotalMemory(false);
                if (progress != null) progress(item);
                if (options.StopOnError &&
                    (item.Status == "失败" || item.Status == "验证失败" || item.Status == "部分成功"))
                {
                    for (int rest = index + 1; rest < items.Count; rest++)
                    {
                        items[rest].Status = "取消";
                        items[rest].Error = "前序图纸失败，已按设置停止批量。";
                        if (progress != null) progress(items[rest]);
                    }
                    break;
                }
            }

            try
            {
                if (!string.IsNullOrEmpty(originalActive) && File.Exists(originalActive))
                {
                    int errors = 0;
                    _sw.ActivateDoc3(originalActive, false,
                        (int)swOpenDocOptions_e.swOpenDocOptions_Silent, ref errors);
                }
            }
            catch (Exception ex)
            {
                report.MessagesForRestore = ex.Message;
            }

            watch.Stop();
            report.TotalMs = watch.ElapsedMilliseconds;
            report.FinishedAt = DateTime.Now.ToString("s");
            report.PeakWorkingBytes = GetPeakWorking();
            foreach (BatchItemResult item in report.Items)
                if (item.PeakWorkingBytes == 0) item.PeakWorkingBytes = report.PeakWorkingBytes;
            report.Recompute();
            return report;
        }

        private string Preflight(BatchItemResult item, bool profileOk)
        {
            if (!BatchRules.IsValidSource(new BatchSource { Path = item.SourcePath }))
                return "源文件不存在或不是 .slddrw：" + item.SourcePath;
            if (!profileOk)
                return "样式配置不存在：" + item.SourcePath;
            if (!string.IsNullOrEmpty(item.OutputName) &&
                item.OutputName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return "输出基名包含非法字符：" + item.OutputName;
            return null;
        }

        private void EnsureSourceSaved(BatchItemResult item, bool saveDirty)
        {
            ModelDoc2 original = FindOpenDocument(item.SourcePath);
            if (original == null) return;
            if (!original.GetSaveFlag()) return;
            if (!saveDirty)
                throw new InvalidOperationException("原图有未保存改动；未启用批量保存，已跳过且原图未改动。");
            DimLayoutService.SaveChecked(original);
            item.Messages.Add("已按批量选项保存原图的未提交改动：" + item.SourcePath);
        }

        private ModelDoc2 FindOpenDocument(string path)
        {
            MethodInfo method = FindMethod(_sw, "GetOpenDocumentByName", 1);
            if (method == null) return null;
            try { return method.Invoke(_sw, new object[] { path }) as ModelDoc2; }
            catch (Exception) { return null; }
        }

        private static string MakeWorkCopy(string sourcePath)
        {
            string dir = Path.GetDirectoryName(sourcePath);
            string name = Path.GetFileNameWithoutExtension(sourcePath);
            string ext = Path.GetExtension(sourcePath);
            string path = Path.Combine(dir, name + "-p2batch-" + Guid.NewGuid().ToString("N") + ext);
            File.Copy(sourcePath, path, false);
            File.SetAttributes(path, FileAttributes.Normal);
            return path;
        }

        private void CloseWork(ModelDoc2 doc, string workPath, BatchItemResult item)
        {
            string docPath = "";
            if (doc != null)
                try { docPath = doc.GetPathName(); } catch (Exception) { }
            try
            {
                if (!string.IsNullOrEmpty(docPath) && !string.Equals(docPath, item.SourcePath, StringComparison.OrdinalIgnoreCase))
                    _sw.CloseDoc(docPath);
                if (!string.IsNullOrEmpty(workPath)) _sw.CloseDoc(workPath);
            }
            catch (Exception ex) { item.Messages.Add("工作副本关闭失败：" + ex.Message); }
            try
            {
                if (!string.IsNullOrEmpty(workPath) && File.Exists(workPath)) File.Delete(workPath);
            }
            catch (Exception ex) { item.Messages.Add("工作副本删除失败：" + ex.Message); }
        }

        private string ActivePath()
        {
            try
            {
                ModelDoc2 doc = _sw.ActiveDoc as ModelDoc2;
                return doc == null ? "" : doc.GetPathName();
            }
            catch (Exception) { return ""; }
        }

        private bool TrySnapshotOpenPaths(out HashSet<string> result)
        {
            result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            MethodInfo method = FindMethod(_sw, "GetDocuments", 0);
            if (method == null) return false;
            object value = null;
            try { value = method.Invoke(_sw, new object[0]); }
            catch (Exception) { return false; }
            IEnumerable docs = value as IEnumerable;
            if (docs == null) return false;
            foreach (object entry in docs)
            {
                ModelDoc2 doc = entry as ModelDoc2;
                if (doc == null) continue;
                try
                {
                    string path = doc.GetPathName();
                    if (!string.IsNullOrEmpty(path)) result.Add(Path.GetFullPath(path));
                }
                catch (Exception) { }
            }
            return true;
        }

        private static MethodInfo FindMethod(object target, string name, int parameterCount)
        {
            if (target == null) return null;
            var types = new List<Type> { target.GetType() };
            types.AddRange(target.GetType().GetInterfaces());
            foreach (Type type in types)
                foreach (MethodInfo method in type.GetMethods())
                    if (method.Name == name && method.GetParameters().Length == parameterCount)
                        return method;
            return null;
        }

        private static long GetPeakWorking()
        {
            try { return Process.GetCurrentProcess().PeakWorkingSet64; }
            catch (Exception) { return 0; }
        }
    }
}
