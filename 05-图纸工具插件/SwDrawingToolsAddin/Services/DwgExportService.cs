using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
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

        /// <summary>只释放本插件创建的临时 RCW；宿主传入的 ISldWorks 及 ActiveDoc 不在此释放。</summary>
        internal static void ReleaseCom(object com)
        {
            if (com == null) return;
            try { Marshal.ReleaseComObject(com); }
            catch (Exception) { }
        }

        private static string UniquePath(string folder, string baseName)
        {
            string path = Path.Combine(folder, baseName + ".dwg");
            if (!File.Exists(path))
                return path;
            string stem = baseName + "_" + ToolConfig.Timestamp();
            path = Path.Combine(folder, stem + ".dwg");
            for (int i = 2; File.Exists(path); i++)
                path = Path.Combine(folder, stem + "_" + i + ".dwg");
            return path;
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
                    ToolConfig.LogError("恢复设置失败 " + name, ex);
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

        public static ProcessStartInfo CreatePythonProcess(string file, string arguments)
        {
            return DwgPostProcessor.CreatePythonProcess(file, arguments);
        }

        public ExportResult Export(string profilePath, string outputFolder)
        {
            return Export(profilePath, outputFolder, true, "");
        }

        /// <summary>
        /// P2：批处理可显式指定输出基名；仍未通过 UniquePath 覆盖任何已有文件。
        /// </summary>
        public ExportResult Export(string profilePath, string outputFolder, bool saveApproved)
        {
            return Export(profilePath, outputFolder, saveApproved, "");
        }

        public ExportResult Export(string profilePath, string outputFolder, bool saveApproved, string outputName)
        {
            return ExportCore(profilePath, outputFolder, saveApproved, outputName, null);
        }

        /// <summary>带进度回调的导出：回调在后台线程被调用，调用方需自行切回 UI 线程。</summary>
        public ExportResult Export(string profilePath, string outputFolder, bool saveApproved,
            string outputName, Action<string> progress)
        {
            return ExportCore(profilePath, outputFolder, saveApproved, outputName, progress);
        }

        /// <summary>
        /// P0-A：saveApproved=false 表示用户明确拒绝了保存；此时不得改动原图、偏好或全局字体映射。
        /// </summary>
        private ExportResult ExportCore(string profilePath, string outputFolder, bool saveApproved,
            string outputName, Action<string> progress)
        {
            var watch = Stopwatch.StartNew();
            Action<string> step = delegate(string text) { if (progress != null) progress(text); };
            ToolConfig.EnsureDirectories();
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null)
                throw new InvalidOperationException(error);
            if (doc.IsOpenedReadOnly())
                throw new InvalidOperationException("原图只读，已停止导出；未改动任何文件。");
            if (!saveApproved && doc.GetSaveFlag())
                throw new InvalidOperationException("用户未确认保存改动，已取消导出；原图保持不变。");

            if (string.IsNullOrEmpty(outputFolder))
                outputFolder = Path.GetDirectoryName(doc.GetPathName());
            Directory.CreateDirectory(outputFolder);

            var result = new ExportResult();
            step("准备映射与字体配置");
            object profile = DwgMappingBuilder.LoadProfile(profilePath);
            double scaleNumerator = 0;
            double scaleDenominator = 0;
            bool hasSheetScale = ReadSheetScale(doc, out scaleNumerator, out scaleDenominator);
            var options = DwgExportOptions.FromProfile(profile);
            string specJson = DwgProfileService.BuildPolishJson(profile, scaleNumerator, scaleDenominator);
            IDictionary<string, string> entityLayers = DwgProfileService.EntityLayers(profile);
            string stamp = ToolConfig.Timestamp() + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            string mapPath = Path.Combine(ToolConfig.WorkspaceDir, "maps", "map-" + stamp + ".txt");
            // SolidWorks rewrites the [Entities] section of the mapping file it consumes.
            // Keep the complete generated map for traceability and hand SW a runtime copy.
            string runtimeMapPath = Path.Combine(ToolConfig.WorkspaceDir, "maps", "map-" + stamp + "-sw.txt");
            string fontPath = Path.Combine(ToolConfig.WorkspaceDir, "fonts", "drawfontmap.fragment-" + stamp + ".txt");
            DwgMappingBuilder.GenerateMapFile(profile, mapPath);
            File.WriteAllText(runtimeMapPath,
                BuildRuntimeMap(File.ReadAllText(mapPath, Encoding.Default)), Encoding.Default);
            DwgMappingBuilder.GenerateFontFragment(profile, fontPath);

            result.MapPath = mapPath;
            result.FontFragmentPath = fontPath;
            // drawfontmap is only used by AutoCAD Standard font mode (0). In TrueType mode (1)
            // no Program Files write is needed, so keep the export free of permission warnings.
            // P0-A：先检查写入条件，条件不满足时跳过全局字体映射合并，不产生伪成功结果。
            if (options.FontMode == 0)
            {
                string fontIssue = FontMapInstaller.CheckWriteCondition(FontMapInstaller.DefaultFontMapPath);
                result.FontMapMessage = fontIssue == null
                    ? FontMapInstaller.Apply(fontPath, FontMapInstaller.DefaultFontMapPath)
                    : "字体映射（非阻断提示，不影响本次 DWG）：未合并全局 drawfontmap.txt（" +
                      fontIssue + "）；片段：" + fontPath;
            }
            else
            {
                result.FontMapMessage = "TrueType 模式跳过 drawfontmap 合并（片段已生成：" + fontPath + "）";
            }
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
            string baseName = string.IsNullOrEmpty(outputName)
                ? Path.GetFileNameWithoutExtension(sourcePath)
                : Path.GetFileNameWithoutExtension(outputName);
            string targetPath = UniquePath(outputFolder, baseName);

            // P1-1：只保留导出前这一次保存；副本方案已消除原先导出后的第二次 Save()。
            // P0-A：未获保存授权时已有前置检查；这里只在确认后写原图。
            long prepMs = watch.ElapsedMilliseconds;
            result.Stages.Add("准备映射=" + prepMs + "ms");
            if (saveApproved)
            {
                step("保存原图");
                long saveStart = watch.ElapsedMilliseconds;
                DimLayoutService.SaveChecked(doc);
                result.SavedBeforeExport = true;
                result.Stages.Add("保存原图=" + (watch.ElapsedMilliseconds - saveStart) + "ms");
            }
            else if (doc.GetSaveFlag())
                throw new InvalidOperationException("原图仍有未保存改动，已停止导出。");

            // P0-2：在源目录建立临时副本再导出。SaveAs4 只切换副本，用户当前 SLDDRW 始终不动，
            // 因此不再需要 CloseDoc(DWG) + OpenDoc6(原图) 这两个最慢的 COM 往返。
            // 副本与源同目录，图纸引用的零件相对路径保持不变。
            string tempDocPath = Path.Combine(sourceDir,
                baseName + "-dwgtmp-" + Guid.NewGuid().ToString("N") + ".slddrw");

            PrefSnapshot prefs = null;
            DrawingLayerService layerService = null;
            DrawingFontService fontService = null;
            IList<DrawingLayerService.NotePosition> notePositions = null;
            // 本方法自己 OpenDoc6 打开的临时副本 RCW，必须在 CloseDoc 之后显式释放；
            // _sw 是宿主传入引用，绝不能由插件释放。
            ModelDoc2 exportDoc = null;
            IModelView modelView = null;
            try
            {
                step("打开导出副本");
                long openStart = watch.ElapsedMilliseconds;
                File.Copy(sourcePath, tempDocPath, false);
                int openErrors = 0;
                int openWarnings = 0;
                exportDoc = _sw.OpenDoc6(tempDocPath,
                    (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    "", ref openErrors, ref openWarnings);
                if (exportDoc == null)
                    throw new InvalidOperationException("无法打开导出副本（errors=" +
                        openErrors.ToString(CultureInfo.InvariantCulture) + "）。");

                result.Stages.Add("打开副本=" + (watch.ElapsedMilliseconds - openStart) + "ms");
                step("标注分层");
                long layerStart = watch.ElapsedMilliseconds;
                // 大量 IAnnotation.Layer 赋值会逐次触发图形刷新（实测 999 次约 53 秒）。
                // 临时关闭图形更新；导出前恢复并重绘，避免慢速刷新但不改变图层结果。
                bool graphicsUpdate = true;
                try
                {
                    modelView = exportDoc.ActiveView as IModelView;
                    if (modelView != null)
                    {
                        graphicsUpdate = modelView.EnableGraphicsUpdate;
                        modelView.EnableGraphicsUpdate = false;
                    }
                }
                catch (Exception) { modelView = null; }
                try
                {
                    // Assign annotations to GB/T 14665-2012 layers first; keep SW layers on export so the
                    // assignments are honored. Mapping file still contributes the reference layer table.
                    layerService = new DrawingLayerService(_sw);
                    int assigned = layerService.Apply(exportDoc, entityLayers);
                    notePositions = layerService.NotePositions;
                    result.Messages.Add("标注分层：" + assigned + " 个标注已分配到配置图层");
                }
                finally
                {
                    if (modelView != null)
                    {
                        try { modelView.EnableGraphicsUpdate = graphicsUpdate; } catch (Exception) { }
                        if (graphicsUpdate)
                        {
                            try { exportDoc.GraphicsRedraw2(); } catch (Exception) { }
                        }
                    }
                }
                result.Stages.Add("标注分层=" + (watch.ElapsedMilliseconds - layerStart) + "ms");

                if (string.IsNullOrEmpty(options.OutputFont))
                {
                    result.Messages.Add("输出字体：沿用图纸原有字体（未设置替换字体）");
                }
                else
                {
                    fontService = new DrawingFontService();
                    int fontChanged = fontService.Apply(exportDoc, options.OutputFont);
                    result.Messages.Add("输出字体：已临时替换 " + fontChanged + " 处文字格式为 " + options.OutputFont);
                }

                prefs = SavePrefs();
                // 固定按 SW 图纸比例导出：swDxfOutputNoScale=1 -> 模型空间保持 1:1 真实尺寸，
                // 图框/文字/符号按图纸比例放大（1:5 图纸图框放大 5 倍），这样 AutoCAD 中测量值
                // 与 SW 标注一致，DIMSCALE/LTSCALE 同步为图纸放大系数。旧 no_scale 配置不再允许
                // 切换到纸面缩放模式，避免 DWG 比例与 SW 不一致。
                ApplyMapPrefs(prefs, runtimeMapPath, true, options.FontMode, options.LineStyles, options.Version, options.UseMapping, false);

                step("SolidWorks 转换 DWG（可能数十秒）");
                long saveAsStart = watch.ElapsedMilliseconds;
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

                result.Stages.Add("SW 转换DWG=" + (watch.ElapsedMilliseconds - saveAsStart) + "ms");
                result.OutputPath = targetPath;
                result.Messages.Add("DWG 已生成：" + targetPath);
            }
            finally
            {
                step("清理临时副本并恢复设置");
                long cleanupStart = watch.ElapsedMilliseconds;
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
                    // 原图可能已经处于活动状态；此时 ActivateDoc3 会返回 null，但不应判为恢复失败。
                    bool alreadyActive = false;
                    try
                    {
                        ModelDoc2 active = _sw.ActiveDoc as ModelDoc2;
                        alreadyActive = active != null && string.Equals(
                            active.GetPathName(), sourcePath, StringComparison.OrdinalIgnoreCase);
                    }
                    catch (Exception) { }
                    if (!alreadyActive)
                    {
                        if (_sw.ActivateDoc3(sourcePath, false,
                            (int)swOpenDocOptions_e.swOpenDocOptions_Silent, ref errors) == null || errors != 0)
                            throw new InvalidOperationException("无法重新激活原图，错误码 " + errors);
                    }
                }
                catch (Exception ex) { result.RecoveryFailed = true; result.Messages.Add("导出清理或恢复失败：" + ex.Message); }
                // 自己创建的临时 COM 对象在 CloseDoc 之后释放；宿主 _sw 不释放。
                ReleaseCom(modelView);
                ReleaseCom(exportDoc);
                result.Stages.Add("清理恢复=" + (watch.ElapsedMilliseconds - cleanupStart) + "ms");
            }
            step("DWG 样式后处理（AutoCAD/LibreDWG）");
            long polishStart = watch.ElapsedMilliseconds;
            try { DwgPostProcessor.Run(targetPath, specJson, result, notePositions); }
            catch (Exception ex)
            {
                result.Messages.Add("样式处理失败：" + ex.Message);
                ToolConfig.LogError("DWG 样式后处理失败：" + targetPath, ex);
            }
            result.Stages.Add("样式后处理=" + (watch.ElapsedMilliseconds - polishStart) + "ms");
            // P0-B：核验失败不改 DWG、不删除产物，只标记状态并附证据路径。
            if (!result.PolishComplete)
            {
                result.VerificationStatus = "Failed";
                result.VerificationDetail = "样式后处理未完成，原始 DWG 不能作为线宽合格成品。";
                result.Messages.Add(result.VerificationDetail);
                return result;
            }
            step("导出核验");
            long verifyStart = watch.ElapsedMilliseconds;
            try { new DwgVerificationService().Run(result.OutputPath, result, specJson); }
            catch (Exception ex)
            {
                result.VerificationStatus = "Failed";
                result.VerificationDetail = ex.Message;
                result.Messages.Add("导出核验失败：" + ex.Message);
                ToolConfig.LogError("DWG 导出核验失败：" + result.OutputPath, ex);
            }
            result.Stages.Add("核验=" + (watch.ElapsedMilliseconds - verifyStart) + "ms");
            result.Stages.Add("总计=" + watch.ElapsedMilliseconds + "ms");
            step("导出完成");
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
