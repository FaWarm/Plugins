using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SwDrawingToolsAddin
{
    public class BatchOptions
    {
        public int MaxRetries { get; set; }
        public bool SaveDirty { get; set; }
        public bool StopOnError { get; set; }

        public BatchOptions()
        {
            MaxRetries = 1;
            SaveDirty = false;
            StopOnError = false;
        }

        public BatchOptions Clamped()
        {
            return new BatchOptions {
                MaxRetries = Math.Max(0, Math.Min(5, MaxRetries)),
                SaveDirty = SaveDirty,
                StopOnError = StopOnError
            };
        }
    }

    public class BatchSource
    {
        public string Path { get; set; }
        public string OutputName { get; set; }
        public string Name { get { return Path == null ? "" : System.IO.Path.GetFileName(Path); } }
    }

    public class BatchItemResult
    {
        public string SourcePath { get; set; }
        public string OutputName { get; set; }
        public string Status { get; set; }
        public string Summary { get; set; }
        public string Error { get; set; }
        public string VerificationStatus { get; set; }
        public string VerificationEvidence { get; set; }
        public string OutputPath { get; set; }
        public int Attempts { get; set; }
        public bool Retryable { get; set; }
        public long PreflightMs { get; set; }
        public long OpenMs { get; set; }
        public long ExportMs { get; set; }
        public long CloseMs { get; set; }
        public long TotalMs { get; set; }
        public long WorkingStartBytes { get; set; }
        public long WorkingEndBytes { get; set; }
        public long PeakWorkingBytes { get; set; }
        public List<string> Messages { get; set; }

        public BatchItemResult()
        {
            Status = "待处理";
            Summary = "";
            Error = "";
            VerificationStatus = "NotRun";
            VerificationEvidence = "";
            OutputPath = "";
            Messages = new List<string>();
        }

        public double MemoryDeltaMb
        {
            get { return (WorkingEndBytes - WorkingStartBytes) / 1048576.0; }
        }

        public double PeakWorkingMb
        {
            get { return PeakWorkingBytes / 1048576.0; }
        }

        public string TimingText
        {
            get
            {
                return "准备 " + PreflightMs + " / 打开 " + OpenMs + " / 导出 " + ExportMs +
                       " / 关闭 " + CloseMs + " / 合计 " + TotalMs + " ms";
            }
        }
    }

    public class BatchReport
    {
        public string StartedAt { get; set; }
        public string FinishedAt { get; set; }
        public string ProfilePath { get; set; }
        public string OutputFolder { get; set; }
        public int SuccessCount { get; set; }
        public int FailedCount { get; set; }
        public int SkippedCount { get; set; }
        public int CancelledCount { get; set; }
        public int PartialCount { get; set; }
        public long TotalMs { get; set; }
        public long PeakWorkingBytes { get; set; }
        public string MessagesForRestore { get; set; }
        public IList<BatchItemResult> Items { get; set; }

        public int TotalCount { get { return Items == null ? 0 : Items.Count; } }

        public double PeakWorkingMb { get { return PeakWorkingBytes / 1048576.0; } }

        public BatchReport()
        {
            Items = new List<BatchItemResult>();
        }

        public void Recompute()
        {
            SuccessCount = 0;
            FailedCount = 0;
            SkippedCount = 0;
            CancelledCount = 0;
            PartialCount = 0;
            foreach (BatchItemResult item in Items)
            {
                if (item.Status == "成功") SuccessCount++;
                else if (item.Status == "失败" || item.Status == "验证失败") FailedCount++;
                else if (item.Status == "跳过") SkippedCount++;
                else if (item.Status == "取消") CancelledCount++;
                else if (item.Status == "部分成功") PartialCount++;
            }
        }

        public string Summary()
        {
            Recompute();
            return "批量 " + TotalCount + "：成功 " + SuccessCount + "，失败 " + FailedCount +
                   "，验证失败 " + CountVerificationFailed() + "，部分成功 " + PartialCount +
                   "，跳过 " + SkippedCount + "，取消 " + CancelledCount +
                   "，耗时 " + TotalMs + " ms，峰值 " + PeakWorkingMb.ToString("0", CultureInfo.InvariantCulture) + " MB";
        }

        public int CountVerificationFailed()
        {
            int n = 0;
            foreach (BatchItemResult item in Items)
                if (item.VerificationStatus == "Failed") n++;
            return n;
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("DWG 批量导出报告（P2）");
            sb.AppendLine("开始：" + StartedAt + "  结束：" + FinishedAt);
            sb.AppendLine("样式配置：" + ProfilePath);
            sb.AppendLine("输出目录：" + OutputFolder);
            sb.AppendLine(Summary());
            if (!string.IsNullOrEmpty(MessagesForRestore)) sb.AppendLine("活动文档恢复：" + MessagesForRestore);
            int index = 0;
            foreach (BatchItemResult item in Items)
            {
                index++;
                sb.AppendLine();
                sb.AppendLine("---- " + index + ". " +
                    (string.IsNullOrEmpty(item.SourcePath) ? "" : Path.GetFileName(item.SourcePath)) + " ----");
                sb.AppendLine("状态：" + item.Status + "  尝试：" + item.Attempts +
                              "  核验：" + item.VerificationStatus + "  可重试：" + item.Retryable);
                sb.AppendLine("输出：" + (string.IsNullOrEmpty(item.OutputPath) ? "无" : item.OutputPath));
                sb.AppendLine("摘要：" + item.Summary);
                if (!string.IsNullOrEmpty(item.Error)) sb.AppendLine("错误：" + item.Error);
                if (!string.IsNullOrEmpty(item.VerificationEvidence))
                    sb.AppendLine("证据：" + item.VerificationEvidence);
                sb.AppendLine("计时：" + item.TimingText);
                sb.AppendLine("内存：起始 " + (item.WorkingStartBytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) +
                              " MB，结束 " + (item.WorkingEndBytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) +
                              " MB，增量 " + item.MemoryDeltaMb.ToString("0.0", CultureInfo.InvariantCulture) + " MB");
                foreach (string message in item.Messages) sb.AppendLine("  " + message);
            }
            return sb.ToString();
        }
    }

    public sealed class BatchCancel
    {
        private volatile bool _requested;

        public bool IsRequested { get { return _requested; } }

        public void Cancel() { _requested = true; }

        public void Reset() { _requested = false; }
    }

    public static class BatchRules
    {
        public static List<BatchSource> Normalize(IEnumerable<string> paths)
        {
            return Normalize(paths, "");
        }

        public static List<BatchSource> Normalize(IEnumerable<string> paths, string outputFolder)
        {
            var result = new List<BatchSource>();
            if (paths == null) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string folder = string.IsNullOrEmpty(outputFolder) ? "" : Path.GetFullPath(outputFolder);
            foreach (string raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string path;
                try { path = Path.GetFullPath(raw.Trim()); }
                catch (Exception) { continue; }
                if (!seen.Add(path)) continue;
                string name = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrEmpty(name)) name = "drawing";
                string baseName = name;
                for (int i = 2; !names.Add(baseName) || File.Exists(Path.Combine(folder, baseName + ".dwg")); i++)
                    baseName = name + "_" + i.ToString(CultureInfo.InvariantCulture);
                result.Add(new BatchSource { Path = path, OutputName = baseName });
            }
            return result;
        }

        public static bool IsValidSource(BatchSource source)
        {
            if (source == null || string.IsNullOrEmpty(source.Path) || !File.Exists(source.Path))
                return false;
            string ext = Path.GetExtension(source.Path);
            return string.Equals(ext, ".slddrw", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRetryable(BatchItemResult item)
        {
            if (item == null || item.Status != "失败" || !item.Retryable) return false;
            string error = item.Error == null ? "" : item.Error;
            foreach (string marker in new string[] { "不存在", "只读", "不是工程图", "未保存", "配置", "无效" })
                if (error.IndexOf(marker, StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        public static BatchItemResult Pending(BatchSource source)
        {
            return new BatchItemResult {
                SourcePath = source == null ? "" : source.Path,
                OutputName = source == null ? "" : source.OutputName
            };
        }

        public static string WriteReport(BatchReport report, string workspaceDir)
        {
            if (report == null) throw new ArgumentNullException("report");
            string dir = Path.Combine(workspaceDir == null ? "" : workspaceDir, "batch");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "batch-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            int n = 2;
            while (File.Exists(path))
                path = Path.Combine(dir, "batch-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                    n++.ToString(CultureInfo.InvariantCulture) + ".txt");
            File.WriteAllText(path, report.ToText(), new UTF8Encoding(false));
            return path;
        }
    }
}
