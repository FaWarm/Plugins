using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// P0-B：导出后外部核验。脚本缺失、超时、非零退出或未输出 VERIFY_OK 一律标记 Failed，
    /// 不静默通过；DWG 原件与证据文件均保留，供人工复核。
    /// </summary>
    public sealed class DwgVerificationService
    {
        private readonly string _script;
        private readonly int _timeoutMs;

        public DwgVerificationService() : this(DefaultScript(), 180000) { }

        public DwgVerificationService(string script, int timeoutMs)
        {
            _script = script;
            _timeoutMs = timeoutMs > 0 ? timeoutMs : 180000;
        }

        internal static string DefaultScript()
        {
            return Path.Combine(ToolConfig.InstallDir, "tools", "verify_exported_dwg.py");
        }

        /// <summary>纯逻辑判定，供离线测试覆盖 PASS/FAIL/脚本缺失/超时/颜色异常分支。</summary>
        public static string ParseOutcome(int exitCode, string stdout, string stderr, bool timedOut)
        {
            if (timedOut || exitCode != 0) return "Failed";
            string text = (stdout ?? "") + "\n" + (stderr ?? "");
            return text.IndexOf("VERIFY_OK", StringComparison.Ordinal) >= 0 ? "Passed" : "Failed";
        }

        private static void Fail(ExportResult result, string detail)
        {
            result.VerificationStatus = "Failed";
            result.VerificationDetail = detail;
            result.Messages.Add("导出核验失败：" + detail);
        }

        public void Run(string dwgPath, ExportResult result, string specJson = null)
        {
            if (DwgPostProcessor.AcadSharpEnabled() &&
                string.Equals(_script, DefaultScript(), StringComparison.OrdinalIgnoreCase))
            {
                var sharp = AcadSharpDwgVerifier.Verify(dwgPath, specJson);
                result.VerificationStatus = sharp.Ok ? "Passed" : "Failed";
                result.VerificationDetail = sharp.Detail;
                result.VerificationEvidence = sharp.EvidencePath;
                result.Messages.Add("导出核验（ACadSharp）：" + result.VerificationStatus +
                    "；证据：" + sharp.EvidencePath + "；" + sharp.Detail);
                return;
            }
            if (!File.Exists(_script))
            {
                Fail(result, "缺少核验脚本：" + _script);
                return;
            }
            if (string.IsNullOrEmpty(dwgPath) || !File.Exists(dwgPath))
            {
                Fail(result, "核验目标 DWG 不存在：" + dwgPath);
                return;
            }

            string outDir = Path.Combine(ToolConfig.WorkspaceDir, "export");
            Directory.CreateDirectory(outDir);
            string stamp = Guid.NewGuid().ToString("N");
            string evidence = Path.Combine(outDir, "verify-" + stamp + ".log");
            string args = "\"" + _script + "\" \"" + dwgPath + "\" \"" + evidence + "\"";

            try
            {
                if (specJson != null)
                {
                    File.WriteAllText(evidence + ".json", specJson, new UTF8Encoding(false));
                    args += " \"" + evidence + ".json\"";
                }
                bool started = false;
                string[] commands = DwgPostProcessor.PythonCommands();
                foreach (string command in commands)
                {
                    string file, prefix;
                    DwgPostProcessor.SplitPythonCommand(command, out file, out prefix);
                    var psi = DwgPostProcessor.CreatePythonProcess(file, prefix + args);
                    Process child;
                    try { child = Process.Start(psi); }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        if (ex.NativeErrorCode == 2) continue;
                        throw;
                    }
                    using (Process process = child)
                    {
                        if (process == null) continue;
                        var output = process.StandardOutput.ReadToEndAsync();
                        var errorOutput = process.StandardError.ReadToEndAsync();
                        bool timedOut = !process.WaitForExit(_timeoutMs);
                        if (timedOut)
                        {
                            try { process.Kill(); }
                            catch (Exception) { }
                        }
                        if (!System.Threading.Tasks.Task.WaitAll(
                                new System.Threading.Tasks.Task[] { output, errorOutput }, 5000))
                        {
                            timedOut = true;
                        }
                        string stdout = output.IsCompleted ? output.Result : "";
                        string stderr = errorOutput.IsCompleted ? errorOutput.Result : "";
                        string detail = "退出码 " + process.ExitCode.ToString(CultureInfo.InvariantCulture) +
                            (timedOut ? "（超时）" : "") +
                            (string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim();
                        result.VerificationEvidence = evidence;
                        result.VerificationDetail = detail;
                        result.VerificationStatus = ParseOutcome(process.ExitCode, stdout, stderr, timedOut);
                        try
                        {
                            var sb = new StringBuilder();
                            sb.AppendLine("script: " + _script);
                            sb.AppendLine("dwg: " + dwgPath);
                            sb.AppendLine("status: " + result.VerificationStatus);
                            sb.AppendLine("detail: " + detail);
                            sb.AppendLine("--- stdout ---");
                            sb.AppendLine(stdout);
                            sb.AppendLine("--- stderr ---");
                            sb.AppendLine(stderr);
                            File.WriteAllText(evidence, sb.ToString(), new UTF8Encoding(false));
                        }
                        catch (Exception ex)
                        {
                            result.Messages.Add("核验证据写入失败：" + ex.Message);
                        }
                        result.Messages.Add("导出核验：" + result.VerificationStatus +
                            "；证据：" + evidence + "；" + detail);
                        started = true;
                        break;
                    }
                }
                if (!started)
                    Fail(result, "未找到 Python 解释器，核验无法执行。");
            }
            catch (Exception exc)
            {
                Fail(result, exc.Message);
            }
        }
    }
}
