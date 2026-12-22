using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
namespace SwDrawingToolsAddin
{
    internal static class DwgPostProcessor
    {
        /// <summary>
        /// SW 的映射文件不支持图层线宽/TrueType 文字样式/国标标注样式。导出完成后用
        /// Python + ezdxf + LibreDWG 跑 tools/polish_dwg.py，一次往返完成：
        /// 几何归层、SHX→TrueType 字体、图层线宽、实体 BYLAYER、标注小数位/消零/颜色。
        /// 缺少外部依赖时只提示并跳过，不影响 DWG 主导出。
        /// </summary>
        internal static void Run(string targetPath, string specJson, ExportResult result,
            IList<DrawingLayerService.NotePosition> notePositions)
        {
            string script = Path.Combine(ToolConfig.InstallDir, "tools", "polish_dwg.py");
            object settings = ToolsJson.ParseAny(specJson);
            if (string.Equals(ToolsJson.Str(settings, "enabled", "true"), "false", StringComparison.OrdinalIgnoreCase))
            {
                result.PolishComplete = true;
                result.Messages.Add("已按配置关闭样式后处理。");
                return;
            }
            if (AcadSharpEnabled())
            {
                var sharp = AcadSharpDwgProcessor.Process(targetPath, specJson);
                if (sharp.Ok)
                {
                    result.PolishComplete = true;
                    result.Messages.Add("样式后处理（ACadSharp 进程内）：" + sharp.Message);
                    result.Messages.Add("统计：" + sharp.Stats);
                    return;
                }
                result.Messages.Add("ACadSharp 后处理失败，回退 Python：" + sharp.Message);
            }
            if (!File.Exists(script))
            {
                result.Messages.Add("缺少样式脚本：" + script);
                return;
            }

            string outDir = Path.Combine(ToolConfig.WorkspaceDir, "export");
            Directory.CreateDirectory(outDir);
            string stamp = Guid.NewGuid().ToString("N");
            string spec = Path.Combine(outDir, "spec-" + stamp + ".json");
            string tempOut = Path.Combine(outDir, "polish-" + stamp + ".dwg");
            string notePath = null;
            if (notePositions != null && notePositions.Count > 0)
            {
                try
                {
                    var arr = new List<Dictionary<string, object>>();
                    foreach (DrawingLayerService.NotePosition n in notePositions)
                    {
                        var item = new Dictionary<string, object>();
                        item["text"] = n.Text ?? "";
                        item["x"] = n.X;
                        item["y"] = n.Y;
                        item["type"] = n.Type;
                        if (n.HasHeight)
                            item["height"] = n.Height;
                        if (!string.IsNullOrEmpty(n.Font))
                            item["font"] = n.Font;
                        if (n.Parts != null && n.Parts.Count > 0)
                        {
                            var pieces = new List<Dictionary<string, object>>();
                            foreach (DrawingLayerService.TextPiece piece in n.Parts)
                            {
                                var p = new Dictionary<string, object>();
                                p["text"] = piece.Text ?? "";
                                p["height"] = piece.Height;
                                pieces.Add(p);
                            }
                            item["parts"] = pieces;
                        }
                        arr.Add(item);
                    }
                    var payload = new Dictionary<string, object>();
                    payload["note_positions_m"] = arr;
                    notePath = Path.Combine(outDir, "notes-" + stamp + ".json");
                    File.WriteAllText(notePath, ToolsJson.Stringify(payload), new UTF8Encoding(false));
                }
                catch (Exception) { notePath = null; }
            }
            string args = "\"" + script + "\" \"" + targetPath + "\" \"" + spec + "\" \"" + tempOut + "\"" +
                (string.IsNullOrEmpty(notePath) ? "" : " \"" + notePath + "\"");
            string message = "";
            try
            {
                ToolConfig.WriteTextUtf8(spec, specJson);
                bool started = false;
                string[] commands = PythonCommands();
                foreach (string command in commands)
                {
                    string file, prefix;
                    SplitPythonCommand(command, out file, out prefix);
                    var psi = CreatePythonProcess(file, prefix + args);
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
                        if (!process.WaitForExit(180000))
                        {
                            try { process.Kill(); }
                            catch (Exception) { }
                            message = "样式后处理超时。";
                            break;
                        }
                        if (!System.Threading.Tasks.Task.WaitAll(new System.Threading.Tasks.Task[] { output, errorOutput }, 5000))
                        {
                            message = "样式后处理输出读取超时。";
                            break;
                        }
                        string stdout = output.Result;
                        string stderr = errorOutput.Result;
                        if (process.ExitCode == 0 && File.Exists(tempOut) && new FileInfo(tempOut).Length > 0)
                        {
                            // Stage on the destination volume so an interrupted copy cannot truncate the raw DWG.
                            string staged = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                            try
                            {
                                File.Copy(tempOut, staged);
                                Publish(staged, targetPath, result);
                            }
                            finally
                            {
                                if (File.Exists(staged)) File.Delete(staged);
                            }
                            result.PolishComplete = true;
                            message = "DWG 样式后处理完成：" + stdout.Trim();
                            started = true;
                            break;
                        }
                        message = "样式后处理失败：" +
                            (string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim();
                    }
                }
                if (!started && string.IsNullOrEmpty(message))
                    message = "样式后处理跳过：未找到 Python 解释器。";
            }
            catch (Exception exc)
            {
                message = "样式后处理失败：" + targetPath + " " + exc.ToString();
            }
            finally
            {
                try { File.Delete(spec); }
                catch (Exception ex) { result.Messages.Add("临时配置清理失败：" + ex.Message); }
                try { if (File.Exists(tempOut)) File.Delete(tempOut); }
                catch (Exception) { }
                try { if (!string.IsNullOrEmpty(notePath) && File.Exists(notePath)) File.Delete(notePath); }
                catch (Exception) { }
            }
            result.Messages.Add(message);
        }

        internal static void Publish(string staged, string target, ExportResult result)
        {
            for (int i = 0; ; i++)
            {
                try { File.Replace(staged, target, null); return; }
                catch (IOException ex)
                {
                    int code = ex.HResult & 65535;
                    if (code != 32 && code != 33) throw;
                    if (i < 5) { System.Threading.Thread.Sleep(200 * (i+1)); continue; }
                    string alternate = Path.Combine(Path.GetDirectoryName(target),
                        Path.GetFileNameWithoutExtension(target) + "_已处理_" + Guid.NewGuid().ToString("N").Substring(0,8) + ".dwg");
                    File.Move(staged, alternate);
                    result.OutputPath = alternate;
                    result.Messages.Add("原始文件被占用：" + target + "，请使用另存的成品：" + alternate);
                    return;
                }
            }
        }

        /// <summary>
        /// 优先用安装包自带的精简 Python（InstallDir\python\python.exe），缺失时回退系统 python/py -3。
        /// 这样普通电脑无需预装 Python/ezdxf/pywin32/LibreDWG 即可完整导出 DWG。
        /// 路径含空格/中文时整段加引号；调用方按下标拆分命令与前缀。
        /// </summary>
        public static string[] PythonCommands()
        {
            var list = new List<string>();
            string bundled = Path.Combine(ToolConfig.InstallDir, "python", "python.exe");
            if (File.Exists(bundled))
                list.Add("\"" + bundled + "\"");
            list.Add("python");
            list.Add("py -3");
            return list.ToArray();
        }

        /// <summary>
        /// 拆分 PythonCommands 中的条目为可执行文件与参数前缀，兼容带引号的含空格路径。
        /// </summary>
        public static void SplitPythonCommand(string command, out string file, out string prefix)
        {
            if (!string.IsNullOrEmpty(command) && command[0] == '"')
            {
                int end = command.IndexOf('"', 1);
                if (end > 1)
                {
                    file = command.Substring(1, end - 1);
                    prefix = (end + 1 < command.Length ? command.Substring(end + 1).Trim() : "") + " ";
                    return;
                }
            }
            int split = command.IndexOf(' ');
            file = split < 0 ? command : command.Substring(0, split);
            prefix = split < 0 ? "" : command.Substring(split + 1) + " ";
        }

        /// <summary>
        /// 启动 Python 子进程时固定 UTF-8 编码契约。Windows 下 Python 默认按活动代码页
        /// （中文系统为 GBK/CP936）写 stdout，而 ReadToEnd 按 UTF-8 解码时中文会变成
        /// “鏍峰紡…”乱码；这里两端都强制 UTF-8。
        /// </summary>
        public static ProcessStartInfo CreatePythonProcess(string file, string arguments)
        {
            var psi = new ProcessStartInfo(file, arguments);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";
            return psi;
        }

        /// <summary>
        /// 去 Python 化开关：默认启用 ACadSharp 进程内后处理；
        /// config/depythonize.json 中 {"acadsharp": false} 可临时回退 Python。
        /// </summary>
        internal static bool AcadSharpEnabled()
        {
            try
            {
                string path = Path.Combine(ToolConfig.ConfigDir, "depythonize.json");
                if (!File.Exists(path)) return true;
                object cfg = ToolsJson.ParseAny(ToolConfig.ReadText(path));
                return ToolsJson.Str(cfg, "acadsharp", "true") != "false";
            }
            catch (Exception) { return true; }
        }
    }
}
