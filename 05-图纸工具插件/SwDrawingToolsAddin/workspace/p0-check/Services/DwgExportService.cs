using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 按 GB/T 14665-2012 样式配置生成映射文件并一键导出 DWG。
    /// 关键约束：导出前保存源图纸；仅在临时副本上执行 SaveAs4。
    /// </summary>
    public sealed class DwgExportService
    {
        private readonly ISldWorks _sw;

        public DwgExportService(ISldWorks sw)
        {
            if (sw == null)
                throw new ArgumentNullException("sw");
            _sw = sw;
        }

        private ModelDoc2 RequireDrawing(out string error)
        {
            error = "";
            ModelDoc2 doc = _sw.ActiveDoc as ModelDoc2;
            if (doc == null)
            {
                error = "没有活动的 SolidWorks 文档。";
                return null;
            }
            if (doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
            {
                error = "当前文档不是工程图，无法导出 DWG。";
                return null;
            }
            if (string.IsNullOrEmpty(doc.GetPathName()))
            {
                error = "工程图尚未保存，请先保存为 SLDDRW。";
                return null;
            }
            return doc;
        }

        private static string UniquePath(string folder, string baseName)
        {
            string path = Path.Combine(folder, baseName + ".dwg");
            if (!File.Exists(path))
                return path;
            return Path.Combine(folder, baseName + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dwg");
        }

        /// <summary>
        /// SolidWorks 在导出 DWG 时会回写它使用的映射文件；若偏好里残留的是 JSON 样式配置路径，
        /// 会把 dwg-style-profile.json 覆盖成 SW990001 文本，导致下次导出解析 JSON 失败。
        /// 恢复偏好时把任何 .json 映射路径改指向工作区生成的安全映射文件。
        /// </summary>
        private static string SafeMapFilesPreference(string mapFiles)
        {
            if (!string.IsNullOrEmpty(mapFiles) &&
                mapFiles.IndexOf(".json", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return Path.Combine(ToolConfig.WorkspaceDir, "maps", "active-map.txt");
            }
            return mapFiles;
        }

        /// <summary>
        /// Build the mapping text handed to SolidWorks. SW rewrites [Entities] into a single
        /// geometry entry using the last layer in the section, so the runtime copy carries only
        /// the canonical geometry -> 01粗实线层 rule; annotation layers are assigned through
        /// IAnnotation.Layer instead.
        /// </summary>
        private static string BuildRuntimeMap(string fullMap)
        {
            var sb = new StringBuilder();
            bool inEntities = false;
            bool written = false;
            foreach (string line in fullMap.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string trimmed = line.Trim();
                if (string.Equals(trimmed, "[Entities]", StringComparison.OrdinalIgnoreCase))
                {
                    inEntities = true;
                    if (!written)
                    {
                        sb.AppendLine("[Entities]");
                        // SW keeps the LAST entity rule when it rewrites the section; put the
                        // geometry rule last so projected geometry lands on 01粗实线层.
                        sb.AppendLine("尺寸 = BYLAYER, BYLAYER, 08标注层");
                        sb.AppendLine("几何体 [0] = BYLAYER, BYLAYER, 01粗实线层");
                        written = true;
                    }
                    continue;
                }
                if (inEntities && string.Equals(trimmed, "[Colors]", StringComparison.OrdinalIgnoreCase))
                    inEntities = false;
                if (!inEntities)
                    sb.AppendLine(line);
            }
            return sb.ToString();
        }

        private sealed class PrefSnapshot
        {
            public bool Mapping;
            public bool DontShowMap;
            public bool UseSwLayers;
            public int Version;
            public int Fonts;
            public int LineStyles;
            public int NoScale;
            public int MapIndex;
            public string MapFiles;
            // P1-2：只还原实际改过的偏好，避免 9 次无效 COM 往返。
            public readonly HashSet<string> Changed = new HashSet<string>(StringComparer.Ordinal);
        }

        private PrefSnapshot SavePrefs()
        {
            var p = new PrefSnapshot();
            p.Mapping = _sw.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDxfMapping);
            p.DontShowMap = _sw.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDXFDontShowMap);
            p.UseSwLayers = _sw.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDxfUseSolidworksLayers);
            p.Version = _sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfVersion);
            p.Fonts = _sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputFonts);
            p.LineStyles = _sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputLineStyles);
            p.NoScale = _sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputNoScale);
            p.MapIndex = _sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfMappingFileIndex);
            p.MapFiles = _sw.GetUserPreferenceStringListValue((int)swUserPreferenceStringListValue_e.swDxfMappingFiles);
            return p;
        }

        private static object GetValue(object value, string key)
        {
            var dict = value as System.Collections.Generic.Dictionary<string, object>;
            object found;
            return dict != null && dict.TryGetValue(key, out found) ? found : null;
        }

        private void ApplyMapPrefs(PrefSnapshot p, string mapPath, bool keepSwLayers,
            int fonts, int lineStyles, int version, bool useMapping, bool noScale)
        {
            SetToggle(p, "Mapping", swUserPreferenceToggle_e.swDxfMapping, useMapping);
            SetToggle(p, "DontShowMap", swUserPreferenceToggle_e.swDXFDontShowMap, true);
            // When annotations are pre-assigned to reference layers, keep SolidWorks layers so
            // those assignments survive export. Otherwise mapping file rewrites them to layer 0.
            SetToggle(p, "UseSwLayers", swUserPreferenceToggle_e.swDxfUseSolidworksLayers, keepSwLayers);
            SetInt(p, "Version", swUserPreferenceIntegerValue_e.swDxfVersion, version);
            SetInt(p, "Fonts", swUserPreferenceIntegerValue_e.swDxfOutputFonts, fonts);
            SetInt(p, "LineStyles", swUserPreferenceIntegerValue_e.swDxfOutputLineStyles, lineStyles);
            // swDxfOutputNoScale=136：1=按图纸比例导出，0=1:1 输出。
            SetInt(p, "NoScale", swUserPreferenceIntegerValue_e.swDxfOutputNoScale, noScale ? 0 : 1);
            SetInt(p, "MapIndex", swUserPreferenceIntegerValue_e.swDxfMappingFileIndex, 0);
            if (!string.Equals(p.MapFiles, mapPath, StringComparison.Ordinal))
            {
                p.Changed.Add("MapFiles");
                _sw.SetUserPreferenceStringListValue(
                    (int)swUserPreferenceStringListValue_e.swDxfMappingFiles, mapPath);
            }
        }

        private void SetToggle(PrefSnapshot p, string key, swUserPreferenceToggle_e id, bool value)
        {
            bool current = _sw.GetUserPreferenceToggle((int)id);
            if (current == value) return;
            p.Changed.Add(key);
            _sw.SetUserPreferenceToggle((int)id, value);
        }

        private void SetInt(PrefSnapshot p, string key, swUserPreferenceIntegerValue_e id, int value)
        {
            int current = _sw.GetUserPreferenceIntegerValue((int)id);
            if (current == value) return;
            p.Changed.Add(key);
            _sw.SetUserPreferenceIntegerValue((int)id, value);
        }

        /// <summary>把配置中的版本字符串（如 swDxfFormat_R2010）解析为枚举整数；无法解析时回退 R2010。</summary>
        private static int ResolveVersion(object exportNode)
        {
            string name = ToolsJson.Str(exportNode, "dwg_version", "");
            swDxfFormat_e parsed;
            if (!string.IsNullOrEmpty(name) && Enum.TryParse(name, true, out parsed))
                return (int)parsed;
            return (int)swDxfFormat_e.swDxfFormat_R2010;
        }

        private void RestorePrefs(PrefSnapshot p, ExportResult result)
        {
            if (p == null)
                return;
            Action<string, Action> restore = (name, action) =>
            {
                if (!p.Changed.Contains(name)) return;
                try { action(); }
                catch (Exception ex)
                {
                    result.RecoveryFailed = true;
                    result.Messages.Add("恢复设置失败 " + name + "：" + ex.Message);
                }
            };
            restore("Mapping", () => _sw.SetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDxfMapping, p.Mapping));
            restore("DontShowMap", () => _sw.SetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDXFDontShowMap, p.DontShowMap));
            restore("UseSwLayers", () => _sw.SetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDxfUseSolidworksLayers, p.UseSwLayers));
            restore("Version", () => _sw.SetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfVersion, p.Version));
            restore("Fonts", () => _sw.SetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputFonts, p.Fonts));
            restore("LineStyles", () => _sw.SetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputLineStyles, p.LineStyles));
            restore("NoScale", () => _sw.SetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputNoScale, p.NoScale));
            restore("MapFiles", () => _sw.SetUserPreferenceStringListValue((int)swUserPreferenceStringListValue_e.swDxfMappingFiles,
                        SafeMapFilesPreference(p.MapFiles)));
            restore("MapIndex", () => _sw.SetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfMappingFileIndex, p.MapIndex));
        }

        /// <summary>
        /// SW 的映射文件不支持图层线宽/TrueType 文字样式/国标标注样式。导出完成后用
        /// Python + ezdxf + LibreDWG 跑 tools/polish_dwg.py，一次往返完成：
        /// 几何归层、SHX→TrueType 字体、图层线宽、实体 BYLAYER、标注小数位/消零/颜色。
        /// 缺少外部依赖时只提示并跳过，不影响 DWG 主导出。
        /// </summary>
        private static void ApplyPolish(string targetPath, string profilePath, ExportResult result,
            IList<DrawingLayerService.NotePosition> notePositions)
        {
            string spec = "";
            if (!string.IsNullOrEmpty(profilePath))
                spec = Path.Combine(Path.GetDirectoryName(profilePath), "active-polish.json");
            if (string.IsNullOrEmpty(spec) || !File.Exists(spec))
                spec = DwgProfileService.ActivePolishPath;
            string script = Path.Combine(ToolConfig.InstallDir, "tools", "polish_dwg.py");
            if (!File.Exists(spec))
            {
                result.Messages.Add("缺少样式配置：" + spec);
                return;
            }
            object settings = ToolsJson.ParseAny(File.ReadAllText(spec));
            if (string.Equals(ToolsJson.Str(settings, "enabled", "true"), "false", StringComparison.OrdinalIgnoreCase))
            {
                result.PolishComplete = true;
                result.Messages.Add("已按配置关闭样式后处理。");
                return;
            }
            if (!File.Exists(script))
            {
                result.Messages.Add("缺少样式脚本：" + script);
                return;
            }

            string outDir = Path.Combine(ToolConfig.WorkspaceDir, "export");
            Directory.CreateDirectory(outDir);
            string stamp = ToolConfig.Timestamp();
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
                bool started = false;
                string[] commands = new string[] { "python", "py -3" };
                foreach (string command in commands)
                {
                    int split = command.IndexOf(' ');
                    string file = split < 0 ? command : command.Substring(0, split);
                    string prefix = split < 0 ? "" : command.Substring(split + 1) + " ";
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
                                File.Replace(staged, targetPath, null);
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
                message = "样式后处理跳过：" + exc.Message;
            }
            finally
            {
                try { if (File.Exists(tempOut)) File.Delete(tempOut); }
                catch (Exception) { }
                try { if (!string.IsNullOrEmpty(notePath) && File.Exists(notePath)) File.Delete(notePath); }
                catch (Exception) { }
            }
            result.Messages.Add(message);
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

        public ExportResult Export(string profilePath, string outputFolder)
        {
            ToolConfig.EnsureDirectories();
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null)
                throw new InvalidOperationException(error);

            if (string.IsNullOrEmpty(outputFolder))
                outputFolder = Path.GetDirectoryName(doc.GetPathName());
            Directory.CreateDirectory(outputFolder);

            object profile = DwgMappingBuilder.LoadProfile(profilePath);
            double scaleNumerator = 0;
            double scaleDenominator = 0;
            bool hasSheetScale = ReadSheetScale(doc, out scaleNumerator, out scaleDenominator);
            DwgProfileService.EnsurePolishSpec(profile, profilePath, scaleNumerator, scaleDenominator);
            object exportNode = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "export")));
            int fontMode = ToolsJson.Int(exportNode, "fonts", 0);
            int lineStyleMode = ToolsJson.Int(exportNode, "line_styles", 0);
            int version = ResolveVersion(exportNode);
            bool useMapping = string.Equals(ToolsJson.Str(exportNode, "use_mapping", "true"),
                "true", StringComparison.OrdinalIgnoreCase);
            string outputFont = ToolsJson.Str(exportNode, "output_font", "");
            IDictionary<string, string> entityLayers = DwgProfileService.EntityLayers(profile);
            string stamp = ToolConfig.Timestamp();
            string mapPath = Path.Combine(ToolConfig.WorkspaceDir, "maps", "map-" + stamp + ".txt");
            // SolidWorks rewrites the [Entities] section of the mapping file it consumes.
            // Keep the complete generated map for traceability and hand SW a runtime copy.
            string runtimeMapPath = Path.Combine(ToolConfig.WorkspaceDir, "maps", "map-" + stamp + "-sw.txt");
            string fontPath = Path.Combine(ToolConfig.WorkspaceDir, "fonts", "drawfontmap.fragment-" + stamp + ".txt");
            DwgMappingBuilder.GenerateMapFile(profile, mapPath);
            File.WriteAllText(runtimeMapPath,
                BuildRuntimeMap(File.ReadAllText(mapPath, Encoding.Default)), Encoding.Default);
            DwgMappingBuilder.GenerateFontFragment(profile, fontPath);

            var result = new ExportResult();
            result.MapPath = mapPath;
            result.FontFragmentPath = fontPath;
            // drawfontmap is only used by AutoCAD Standard font mode (0). In TrueType mode (1)
            // no Program Files write is needed, so keep the export free of permission warnings.
            result.FontMapMessage = fontMode == 0
                ? FontMapInstaller.Apply(fontPath, FontMapInstaller.DefaultFontMapPath)
                : "TrueType 模式跳过 drawfontmap 合并（片段已生成：" + fontPath + "）";
            result.Messages.Add("映射文件：" + mapPath);
            result.Messages.Add("SolidWorks 运行时映射副本：" + runtimeMapPath);
            result.Messages.Add("字体映射：" + result.FontMapMessage);
            if (hasSheetScale)
            {
                double factor = scaleDenominator / scaleNumerator;
                result.Messages.Add("SW 图纸比例：" +
                    scaleNumerator.ToString("0.######", CultureInfo.InvariantCulture) + ":" +
                    scaleDenominator.ToString("0.######", CultureInfo.InvariantCulture) +
                    "（模型空间放大系数 " + factor.ToString("0.######", CultureInfo.InvariantCulture) + "）");
            }
            else
            {
                result.Messages.Add("SW 图纸比例：未读取到，后处理按图框尺寸识别");
            }

            string sourcePath = doc.GetPathName();
            string sourceDir = Path.GetDirectoryName(sourcePath);
            string baseName = Path.GetFileNameWithoutExtension(sourcePath);
            string targetPath = UniquePath(outputFolder, baseName);

            // P1-1：只保留导出前这一次保存；副本方案已消除原先导出后的第二次 Save()。
            DimLayoutService.SaveChecked(doc);
            result.SavedBeforeExport = true;

            // P0-2：在源目录建立临时副本再导出。SaveAs4 只切换副本，用户当前 SLDDRW 始终不动，
            // 因此不再需要 CloseDoc(DWG) + OpenDoc6(原图) 这两个最慢的 COM 往返。
            // 副本与源同目录，图纸引用的零件相对路径保持不变。
            string tempDocPath = Path.Combine(sourceDir,
                baseName + "-dwgtmp-" + Guid.NewGuid().ToString("N") + ".slddrw");

            PrefSnapshot prefs = null;
            DrawingLayerService layerService = null;
            DrawingFontService fontService = null;
            IList<DrawingLayerService.NotePosition> notePositions = null;
            try
            {
                File.Copy(sourcePath, tempDocPath, false);
                int openErrors = 0;
                int openWarnings = 0;
                ModelDoc2 exportDoc = _sw.OpenDoc6(tempDocPath,
                    (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    "", ref openErrors, ref openWarnings);
                if (exportDoc == null)
                    throw new InvalidOperationException("无法打开导出副本（errors=" +
                        openErrors.ToString(CultureInfo.InvariantCulture) + "）。");

                // Assign annotations to GB/T 14665-2012 layers first; keep SW layers on export so the
                // assignments are honored. Mapping file still contributes the reference layer table.
                layerService = new DrawingLayerService(_sw);
                int assigned = layerService.Apply(exportDoc, entityLayers);
                notePositions = layerService.NotePositions;
                result.Messages.Add("标注分层：" + assigned + " 个标注已分配到配置图层");

                if (string.IsNullOrEmpty(outputFont))
                {
                    result.Messages.Add("输出字体：沿用图纸原有字体（未设置替换字体）");
                }
                else
                {
                    fontService = new DrawingFontService();
                    int fontChanged = fontService.Apply(exportDoc, outputFont);
                    result.Messages.Add("输出字体：已临时替换 " + fontChanged + " 处文字格式为 " + outputFont);
                }

                prefs = SavePrefs();
                // 固定按 SW 图纸比例导出：swDxfOutputNoScale=1 -> 模型空间保持 1:1 真实尺寸，
                // 图框/文字/符号按图纸比例放大（1:5 图纸图框放大 5 倍），这样 AutoCAD 中测量值
                // 与 SW 标注一致，DIMSCALE/LTSCALE 同步为图纸放大系数。旧 no_scale 配置不再允许
                // 切换到纸面缩放模式，避免 DWG 比例与 SW 不一致。
                ApplyMapPrefs(prefs, runtimeMapPath, true, fontMode, lineStyleMode, version, useMapping, false);

                int errors = 0;
                int warnings = 0;
                bool ok = exportDoc.SaveAs4(targetPath,
                    (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                    ref errors, ref warnings);
                if (!ok || errors != 0 || !File.Exists(targetPath) || new FileInfo(targetPath).Length == 0)
                    throw new InvalidOperationException("DWG 导出失败（errors=" +
                        errors.ToString(CultureInfo.InvariantCulture) + ", warnings=" +
                        warnings.ToString(CultureInfo.InvariantCulture) + "）。");

                result.OutputPath = targetPath;
                result.Messages.Add("DWG 已生成：" + targetPath);
            }
            finally
            {
                // 副本上的标注改动随副本一起销毁，无需逐项还原（省去一轮 COM）。
                RestorePrefs(prefs, result);
                // SaveAs4 后副本文档路径已变成 DWG；两个路径都尝试关闭以覆盖失败分支。
                try { if (File.Exists(targetPath)) _sw.CloseDoc(targetPath); }
                catch (Exception ex) { result.RecoveryFailed = true; result.Messages.Add("导出清理或恢复失败：" + ex.Message); }
                try { if (File.Exists(tempDocPath)) _sw.CloseDoc(tempDocPath); }
                catch (Exception ex) { result.RecoveryFailed = true; result.Messages.Add("导出清理或恢复失败：" + ex.Message); }
                try { File.Delete(tempDocPath); }
                catch (Exception ex) { result.RecoveryFailed = true; result.Messages.Add("导出清理或恢复失败：" + ex.Message); }
                try
                {
                    int errors = 0;
                    if (_sw.ActivateDoc3(sourcePath, false,
                        (int)swOpenDocOptions_e.swOpenDocOptions_Silent, ref errors) == null || errors != 0)
                        throw new InvalidOperationException("无法重新激活原图，错误码 " + errors);
                }
                catch (Exception ex) { result.RecoveryFailed = true; result.Messages.Add("导出清理或恢复失败：" + ex.Message); }
            }
            try { ApplyPolish(targetPath, profilePath, result, notePositions); }
            catch (Exception ex) { result.Messages.Add("样式处理失败：" + ex.Message); }
            return result;
        }

        /// <summary>
        /// 读取当前 SolidWorks 工程图的图纸比例（图纸属性 → 比例，如 1:5 返回 numerator=1, denominator=5）。
        /// 优先 ISheet.GetProperties2()；失败时回退到图纸视图 ScaleRatio。
        /// </summary>
        private static bool ReadSheetScale(ModelDoc2 doc, out double numerator, out double denominator)
        {
            numerator = 0;
            denominator = 0;
            DrawingDoc drawing = doc as DrawingDoc;
            if (drawing == null)
                return false;
            try
            {
                ISheet sheet = drawing.GetCurrentSheet() as ISheet;
                if (sheet != null)
                {
                    double[] props = sheet.GetProperties2() as double[];
                    if (props != null && props.Length >= 4 && props[2] > 0 && props[3] > 0)
                    {
                        numerator = props[2];
                        denominator = props[3];
                        return true;
                    }
                }
            }
            catch (Exception) { }
            try
            {
                IView sheetView = drawing.GetFirstView() as IView;
                if (sheetView != null)
                {
                    double[] ratio = sheetView.ScaleRatio as double[];
                    if (ratio != null && ratio.Length >= 2 && ratio[0] > 0 && ratio[1] > 0)
                    {
                        numerator = ratio[0];
                        denominator = ratio[1];
                        return true;
                    }
                }
            }
            catch (Exception) { }
            return false;
        }
    }
}
