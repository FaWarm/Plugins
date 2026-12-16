using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using SolidWorks.Interop.sldworks;

namespace SwTplAddin
{
    /// <summary>
    /// SolidWorks 直连操作层：把 tpl_lib + SWCtrl session.py 中 M2/M3 用到的
    /// COM 操作按早绑定 API 在进程内实现。所有方法都应在 SwComHost 的 STA 线程内调用。
    /// </summary>
    public sealed class SwDirect
    {
        private const int SW_DOC_PART = 1;
        private const int SW_DOC_DRAWING = 3;
        private const int SW_OPEN_DOC_SILENT = 1;
        private const int SW_SAVE_AS_CURRENT_VERSION = 0;
        private const int SW_SAVE_AS_OPTIONS_SILENT = 1;
        private const int SW_DIMENSION_PARAM_ANGULAR = 1;
        private const int SW_CUSTOM_INFO_TEXT = 30;
        private const int SW_ANNOTATION_NOTE = 6;
        private const int SW_INSERT_DIMENSIONS_MARKED_FOR_DRAWING = 32768;
        private const int SW_DELETE_ABSORBED = 2;
        private const int SW_THIS_CONFIGURATION = 1;

        private readonly ISldWorks _sw;

        public SwDirect(ISldWorks sw)
        {
            if (sw == null)
                throw new TplUserException("SolidWorks 应用对象为空，无法执行直连操作",
                    "连接校验", "请确认 SolidWorks 已启动并已加载模板库插件，然后重试。");
            _sw = sw;
        }

        private static IModelDoc2 AsModel(object value)
        {
            return value as IModelDoc2;
        }

        private IModelDoc2 Active()
        {
            return AsModel(_sw.ActiveDoc);
        }

        private IModelDoc2 Require()
        {
            IModelDoc2 model = Active();
            if (model == null)
                throw new InvalidOperationException("没有打开任何 SolidWorks 文档。");
            return model;
        }

        private IModelDoc2 RequirePart()
        {
            IModelDoc2 model = Require();
            if (model.GetType() != SW_DOC_PART)
                throw new InvalidOperationException("当前活动文档不是零件（.sldprt）。");
            return model;
        }

        private IModelDoc2 RequireDrawing()
        {
            IModelDoc2 model = Require();
            if (model.GetType() != SW_DOC_DRAWING)
                throw new InvalidOperationException("当前活动文档不是工程图（.slddrw）。");
            return model;
        }

        private static List<IModelDoc2> OpenDocuments(ISldWorks sw)
        {
            var result = new List<IModelDoc2>();
            foreach (object raw in DirectJson.ComArray(sw.GetDocuments()))
            {
                IModelDoc2 doc = AsModel(raw);
                if (doc != null)
                    result.Add(doc);
            }
            return result;
        }

        public Dictionary<string, object> DescribeDocument()
        {
            IModelDoc2 model = Active();
            if (model == null)
                return DirectJson.Dict("ok", true, "active_document", null);
            string configuration = null;
            try
            {
                IConfiguration config = model.ConfigurationManager.ActiveConfiguration;
                if (config != null)
                    configuration = config.Name;
            }
            catch (Exception) { }
            return DirectJson.Dict(
                "ok", true,
                "title", model.GetTitle(),
                "path", model.GetPathName(),
                "type", DocType(model.GetType()),
                "modified", model.GetSaveFlag(),
                "configuration", configuration);
        }

        private static string DocType(int type)
        {
            if (type == SW_DOC_PART) return "part";
            if (type == 2) return "assembly";
            if (type == SW_DOC_DRAWING) return "drawing";
            return "other";
        }

        public Dictionary<string, object> GetStatus()
        {
            IModelDoc2 model = Active();
            string revision = "?";
            try
            {
                string value = Convert.ToString(_sw.RevisionNumber(), CultureInfo.InvariantCulture);
                revision = value;
            }
            catch (Exception) { }
            return DirectJson.Dict(
                "ok", true, "connected", true, "app", "tpl-direct",
                "revision", revision,
                "active_document", model == null ? null : model.GetTitle(),
                "active_type", model == null ? null : DocType(model.GetType()));
        }

        public void ActivateDocumentPath(string path)
        {
            TplGuard.FileExists(path, "请先在 SolidWorks 中打开对应文档副本后重试。");
            string wanted = Path.GetFullPath(path);
            foreach (IModelDoc2 doc in OpenDocuments(_sw))
            {
                if (SamePath(doc.GetPathName(), wanted))
                {
                    int errors = 0;
                    _sw.ActivateDoc3(doc.GetTitle(), true, 0, ref errors);
                    return;
                }
            }
            throw new InvalidOperationException("文档未打开：" + wanted);
        }

        public static bool SamePath(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
                return false;
            try
            {
                return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
                                     StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
            }
        }

        public Dictionary<string, object> OpenDocument(string path)
        {
            TplGuard.FileExists(path, "请确认文档仍在原路径且未被其它程序占用。");
            string full = Path.GetFullPath(path);
            string ext = Path.GetExtension(full).ToLowerInvariant();
            int docType;
            if (ext == ".sldprt") docType = SW_DOC_PART;
            else if (ext == ".slddrw") docType = SW_DOC_DRAWING;
            else if (ext == ".sldasm") docType = 2;
            else throw new TplUserException("不支持的文档格式：" + ext, "入参校验",
                "一期只支持 .sldprt / .sldasm / .slddrw 文档。");
            int errors = 0, warnings = 0;
            IModelDoc2 model = _sw.OpenDoc6(full, docType, SW_OPEN_DOC_SILENT, "", ref errors, ref warnings);
            if (model == null)
                throw new InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "SolidWorks 打不开：{0}（OpenDoc6 errors={1}, warnings={2}）",
                    full, errors, warnings));
            return DirectJson.Dict("ok", true, "title", model.GetTitle(),
                "path", model.GetPathName(), "type", DocType(model.GetType()),
                "modified", model.GetSaveFlag());
        }

        public Dictionary<string, object> OpenPartCopy(string source, string destDir)
        {
            TplGuard.FileExists(source, TplGuard.LibraryRemedy);
            if (string.IsNullOrWhiteSpace(destDir))
                throw new TplUserException("副本目录不能为空", "入参校验",
                    "请先在插件中打开模板，由程序自动生成工作副本目录。");
            string absSource = Path.GetFullPath(source);
            if (!string.Equals(Path.GetExtension(absSource), ".sldprt", StringComparison.OrdinalIgnoreCase))
                throw new TplUserException("一期只支持零件（.sldprt）", "入参校验",
                    "请为模板关联 .sldprt 模型文件后重试。");
            foreach (IModelDoc2 doc in OpenDocuments(_sw))
            {
                if (SamePath(doc.GetPathName(), absSource) && doc.GetSaveFlag())
                    throw new InvalidOperationException("源零件正在 SolidWorks 中且有未保存修改；先保存或关闭。");
                if (string.Equals(doc.GetTitle(), Path.GetFileName(absSource), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("'" + doc.GetTitle() +
                        "' 已在 SolidWorks 中打开；同文件名文档不能并存。");
            }
            string destRoot = Path.GetFullPath(destDir);
            if (SamePath(destRoot, Path.GetDirectoryName(absSource)))
                throw new InvalidOperationException("副本目录不能与源目录相同。");
            Directory.CreateDirectory(destRoot);
            string copyPath = Path.Combine(destRoot, Path.GetFileName(absSource));
            if (File.Exists(copyPath))
                throw new InvalidOperationException("副本已存在：" + copyPath);
            string before = DirectJson.Sha256(absSource);
            File.Copy(absSource, copyPath, false);
            if (DirectJson.Sha256(absSource) != before || DirectJson.Sha256(copyPath) != before)
                throw new InvalidOperationException("复制校验失败：源文件变化或副本不一致。");
            var result = DirectJson.Dict("ok", true, "source", absSource,
                "source_sha256", before, "copy", copyPath,
                "bytes", new FileInfo(copyPath).Length, "opened", false);
            result["document"] = OpenDocument(copyPath);
            result["opened"] = true;
            return result;
        }

        public Dictionary<string, object> OpenDrawingCopy(string partSource, string drawingSource, string destDir)
        {
            TplGuard.FileExists(partSource, TplGuard.LibraryRemedy);
            TplGuard.FileExists(drawingSource,
                "请在模板管理中重新关联 .slddrw 图纸文件后重试。");
            if (string.IsNullOrWhiteSpace(destDir))
                throw new TplUserException("副本目录不能为空", "入参校验",
                    "请先打开零件副本，再执行“打开图纸”。");
            string absPart = Path.GetFullPath(partSource);
            if (!string.Equals(Path.GetExtension(absPart), ".sldprt", StringComparison.OrdinalIgnoreCase))
                throw new TplUserException("一期只支持零件（.sldprt）", "入参校验",
                    "请为模板关联 .sldprt 模型文件后重试。");
            string absDrawing = Path.GetFullPath(drawingSource);
            if (!string.Equals(Path.GetExtension(absDrawing), ".slddrw", StringComparison.OrdinalIgnoreCase))
                throw new TplUserException("图纸必须是 .slddrw", "入参校验",
                    "请在模板管理中重新关联正确的图纸文件。");
            string destRoot = Path.GetFullPath(destDir);
            if (SamePath(destRoot, Path.GetDirectoryName(absPart)))
                throw new InvalidOperationException("副本目录不能与模板库目录相同。");
            Directory.CreateDirectory(destRoot);

            string partCopy = Path.Combine(destRoot, Path.GetFileName(absPart));
            bool partReused = File.Exists(partCopy);
            if (!partReused)
                CopyVerified(absPart, partCopy);
            string drawingCopy = Path.Combine(destRoot, Path.GetFileName(absDrawing));
            foreach (IModelDoc2 doc in OpenDocuments(_sw))
            {
                if (SamePath(doc.GetPathName(), absDrawing) && doc.GetSaveFlag())
                    throw new InvalidOperationException("源图纸正在 SolidWorks 中且有未保存修改。");
                if (string.Equals(doc.GetTitle(), Path.GetFileName(absDrawing), StringComparison.OrdinalIgnoreCase) &&
                    !SamePath(doc.GetPathName(), drawingCopy))
                    throw new InvalidOperationException("'" + doc.GetTitle() + "' 已在 SolidWorks 中打开。");
            }
            bool drawingReused = File.Exists(drawingCopy);
            if (!drawingReused)
                CopyVerified(absDrawing, drawingCopy);

            var storedRefs = new List<string>();
            foreach (object raw in DirectJson.ComArray(
                _sw.GetDocumentDependencies2(drawingCopy, false, false, false)))
            {
                string text = Convert.ToString(raw, CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(text) && Path.IsPathRooted(text) &&
                    (string.Equals(Path.GetExtension(text), ".sldprt", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(Path.GetExtension(text), ".sldasm", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(Path.GetExtension(text), ".slddrw", StringComparison.OrdinalIgnoreCase)))
                    storedRefs.Add(text);
            }

            var opened = OpenDocument(drawingCopy);
            IModelDoc2 model = Require();
            if (model.GetType() != SW_DOC_DRAWING)
                throw new InvalidOperationException("打开后活动文档不是工程图。");
            var drawing = (IDrawingDoc)model;
            bool replaced = false;
            foreach (string reference in storedRefs)
            {
                if (!SamePath(reference, partCopy))
                {
                    _sw.ReplaceReferencedDocument(drawingCopy, reference, partCopy);
                    replaced = true;
                }
            }
            if (replaced)
                model.ForceRebuild3(false);

            var refs = new List<string>();
            foreach (IView view in Views(drawing))
            {
                string reference = view.GetReferencedModelName();
                if (!string.IsNullOrEmpty(reference))
                    refs.Add(reference);
            }
            foreach (string reference in refs)
            {
                if (!SamePath(reference, partCopy))
                    throw new InvalidOperationException("图纸副本参考零件仍指向：" + reference);
            }
            var viewNames = new List<string>();
            foreach (IView view in Views(drawing))
                viewNames.Add(view.GetName2());
            return DirectJson.Dict("ok", true, "part_copy", partCopy, "part_reused", partReused,
                "drawing_copy", drawingCopy, "drawing_reused", drawingReused,
                "drawing_sha256", DirectJson.Sha256(drawingCopy), "title", model.GetTitle(),
                "references", refs.ToArray(), "replaced_references", replaced,
                "stored_references", storedRefs.ToArray(), "views", viewNames.ToArray());
        }

        private static void CopyVerified(string source, string dest)
        {
            string before = DirectJson.Sha256(source);
            File.Copy(source, dest, false);
            if (DirectJson.Sha256(source) != before || DirectJson.Sha256(dest) != before)
                throw new InvalidOperationException("复制校验失败：" + source);
        }

        public Dictionary<string, object> SaveDocument(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new TplUserException("保存路径不能为空", "入参校验",
                    "请确认会话已正确打开副本；必要时关闭会话后重新打开模板。");
            IModelDoc2 model = Require();
            string full = Path.GetFullPath(path);
            int want = model.GetType() == SW_DOC_PART ? 1 :
                       model.GetType() == SW_DOC_DRAWING ? 3 : 2;
            string suffix = want == 1 ? ".sldprt" : want == 3 ? ".slddrw" : ".sldasm";
            if (!full.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                full += suffix;
            model.SaveAs3(full, SW_SAVE_AS_CURRENT_VERSION, SW_SAVE_AS_OPTIONS_SILENT);
            System.Threading.Thread.Sleep(100);
            var info = new FileInfo(full);
            if (!info.Exists || info.Length <= 0)
                throw new InvalidOperationException("写入失败：" + full);
            if (model.GetSaveFlag())
                throw new InvalidOperationException("文件已写出但文档仍有未保存修改：" + full);
            return DirectJson.Dict("ok", true, "path", full, "bytes", info.Length);
        }

        public Dictionary<string, object> CloseDocumentPath(string path, bool force)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new TplUserException("关闭路径不能为空", "入参校验",
                    "请确认会话已正确打开副本；必要时刷新插件面板后重试。");
            string full = Path.GetFullPath(path);
            foreach (IModelDoc2 doc in OpenDocuments(_sw))
            {
                if (!SamePath(doc.GetPathName(), full))
                    continue;
                string title = doc.GetTitle();
                bool dirty = doc.GetSaveFlag();
                if (dirty && !force)
                    throw new InvalidOperationException("'" + title + "' 有未保存修改。");
                _sw.CloseDoc(title);
                return DirectJson.Dict("ok", true, "closed", title, "discarded_changes", dirty);
            }
            return DirectJson.Dict("ok", true, "closed", null, "missing", true);
        }

        public void ExitSketch()
        {
            IModelDoc2 model = Active();
            if (model == null)
                return;
            try
            {
                if (model.GetActiveSketch2() != null)
                    model.SketchManager.InsertSketch(true);
            }
            catch (Exception) { }
        }

        public Dictionary<string, object> SetDimension(string name, double value)
        {
            TplGuard.Name(name, "尺寸名称");
            TplGuard.Finite(value, "尺寸值");
            IModelDoc2 model = Require();
            var dim = model.Parameter(name) as IDimension;
            if (dim == null)
                throw new InvalidOperationException("找不到尺寸 '" + name + "'（用 D1@特征名 形式）。");
            bool angular = dim.GetType() == SW_DIMENSION_PARAM_ANGULAR;
            if (!angular && value < 0)
                throw new InvalidOperationException("尺寸不能为负：" + value.ToString(CultureInfo.InvariantCulture));
            string unit = angular ? "deg" : "mm";
            double old = angular ? dim.SystemValue * 180.0 / Math.PI : dim.SystemValue * 1000.0;
            double target = angular ? value * Math.PI / 180.0 : value / 1000.0;
            double original = dim.SystemValue;
            bool rebuildOk = false;
            for (int i = 0; i < 2; i++)
            {
                dim.SystemValue = target;
                rebuildOk = model.ForceRebuild3(false);
                if (Math.Abs(dim.SystemValue - target) < 1e-9)
                    break;
            }
            double applied = dim.SystemValue;
            if (Math.Abs(applied - target) >= 1e-9)
            {
                dim.SystemValue = original;
                model.ForceRebuild3(false);
                throw new InvalidOperationException("'" + name + "' 没有接受 " +
                    value.ToString(CultureInfo.InvariantCulture) + " " + unit +
                    "；可能是从动尺寸或受方程控制。");
            }
            double newValue = angular ? applied * 180.0 / Math.PI : applied * 1000.0;
            return DirectJson.Dict("ok", true, "dimension", name,
                "old_value_" + unit, Math.Round(old, 6),
                "new_value_" + unit, Math.Round(newValue, 6),
                "rebuild_ok", rebuildOk,
                "mass_properties", GetMassProperties()["mass_properties"]);
        }

        public Dictionary<string, object> LocateDimension(string name)
        {
            TplGuard.Name(name, "尺寸名称");
            IModelDoc2 model = Require();
            IFeature feature;
            Dictionary<string, object> entry;
            FindDimensionOwner(model, name, out feature, out entry);
            if (feature == null)
                throw new InvalidOperationException("找不到尺寸 '" + name + "'。");
            var extension = model.Extension;
            bool entered = false, selected = false;
            string featureType = feature.GetTypeName2();
            if (IsSketchType(featureType))
            {
                model.ClearSelection2(true);
                if (extension.SelectByID2(feature.Name, "SKETCH", 0, 0, 0, false, 0, null, 0))
                {
                    try { model.EditSketch(); }
                    catch (Exception) { }
                    entered = model.GetActiveSketch2() != null;
                    model.ClearSelection2(true);
                }
            }
            selected = extension.SelectByID2(name, "DIMENSION", 0, 0, 0, false, 0, null, 0);
            if (!selected && !entered)
            {
                string[] types = new string[] { "BODYFEATURE", "SKETCH", "REFPLANE" };
                foreach (string type in types)
                {
                    if (extension.SelectByID2(feature.Name, type, 0, 0, 0, false, 0, null, 0))
                    {
                        selected = true;
                        break;
                    }
                }
            }
            bool zoomed = false;
            if (selected)
            {
                try
                {
                    model.ViewZoomToSelection();
                    zoomed = true;
                }
                catch (Exception) { }
            }
            if (!zoomed)
            {
                try { model.ViewZoomtofit2(); }
                catch (Exception) { }
            }
            model.GraphicsRedraw2();
            return DirectJson.Dict("ok", true, "dimension", name, "feature", feature.Name,
                "feature_type", featureType, "selected", selected, "sketch_editing", entered,
                "zoomed", zoomed, "value", DirectJson.Get(entry, "value"),
                "unit", DirectJson.Get(entry, "unit"));
        }

        private static bool IsSketchType(string type)
        {
            return type == "ProfileFeature" || type == "3DProfileFeature" || type == "Sketch";
        }

        private static IEnumerable<IFeature> Features(IModelDoc2 model)
        {
            object raw = model.FirstFeature();
            while (raw != null)
            {
                var feature = raw as IFeature;
                if (feature == null)
                    break;
                yield return feature;
                raw = feature.GetNextFeature();
            }
        }

        private static IEnumerable<IFeature> History(IModelDoc2 model)
        {
            bool afterOrigin = false;
            foreach (IFeature feature in Features(model))
            {
                string type = feature.GetTypeName2();
                if (afterOrigin)
                {
                    if (type != "ConfigTableFolder")
                        yield return feature;
                }
                else if (type == "OriginProfileFeature")
                {
                    afterOrigin = true;
                }
            }
        }

        private static IEnumerable<IDisplayDimension> DisplayDimensions(IFeature feature)
        {
            object raw = feature.GetFirstDisplayDimension();
            while (raw != null)
            {
                var display = raw as IDisplayDimension;
                if (display == null)
                    break;
                yield return display;
                raw = feature.GetNextDisplayDimension(display);
            }
        }

        private static List<Dictionary<string, object>> DimensionEntries(IFeature feature)
        {
            var result = new List<Dictionary<string, object>>();
            string featureType = "";
            try { featureType = feature.GetTypeName2() ?? ""; }
            catch (Exception) { }
            bool isSketch = featureType == "ProfileFeature" ||
                            featureType.IndexOf("Sketch", StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (IDisplayDimension display in DisplayDimensions(feature))
            {
                var dim = display.GetDimension2(0) as IDimension;
                if (dim == null)
                    continue;
                bool angular = display.GetType() == 3;
                double value = dim.SystemValue;
                result.Add(DirectJson.Dict(
                    "name", dim.GetNameForSelection(),
                    "feature", feature.Name,
                    "feature_type", featureType,
                    "sketch", isSketch ? feature.Name : null,
                    "value", Math.Round(angular ? value * 180.0 / Math.PI : value * 1000.0, 6),
                    "unit", angular ? "deg" : "mm",
                    "driving", dim.DrivenState == 2,
                    "in_equation", false));
            }
            return result;
        }

        /// <summary>
        /// 导入/关联专用：打开库内零件副本，提取全部尺寸并校验每个尺寸是否为可驱动
        /// （能被 model.Parameter 定位）；若由本方法打开则提取后关闭并丢弃改动。
        /// </summary>
        public Dictionary<string, object> PartLinkSnapshot(string path)
        {
            TplGuard.FileExists(path, TplGuard.LibraryRemedy);
            string full = Path.GetFullPath(path);

            IModelDoc2 target = null;
            foreach (IModelDoc2 doc in OpenDocuments(_sw))
            {
                if (SamePath(doc.GetPathName(), full))
                {
                    target = doc;
                    break;
                }
            }
            bool openedHere = false;
            IModelDoc2 previous = Active();
            string previousTitle = previous == null ? null : previous.GetTitle();
            bool switched = false;
            if (target == null)
            {
                int errors = 0, warnings = 0;
                target = _sw.OpenDoc6(full, SW_DOC_PART, SW_OPEN_DOC_SILENT, "", ref errors, ref warnings);
                if (target == null)
                    throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture,
                        "SolidWorks 打不开待关联零件：{0}（errors={1}, warnings={2}）", full, errors, warnings));
                openedHere = true;
            }
            else
            {
                switched = previous == null || !SamePath(previous.GetPathName(), full);
                if (switched)
                {
                    int errors = 0;
                    _sw.ActivateDoc3(target.GetTitle(), true, 0, ref errors);
                }
            }

            try
            {
                var dimensions = new List<Dictionary<string, object>>();
                var seen = new HashSet<string>();
                foreach (IFeature feature in Features(target))
                {
                    foreach (Dictionary<string, object> dim in DimensionEntries(feature))
                    {
                        string name = DirectJson.Str(dim, "name");
                        if (string.IsNullOrEmpty(name) || !seen.Add(name))
                            continue;
                        // 校验：能按名称定位到参数才视为可关联尺寸。
                        bool locatable = false;
                        try { locatable = target.Parameter(name) != null; }
                        catch (Exception) { }
                        dim["locatable"] = locatable;
                        dimensions.Add(dim);
                    }
                }
                return DirectJson.Dict("ok", true, "path", full,
                    "dimensions", dimensions.ToArray(), "dimension_count", dimensions.Count);
            }
            finally
            {
                if (switched && !string.IsNullOrEmpty(previousTitle))
                {
                    int errors = 0;
                    _sw.ActivateDoc3(previousTitle, true, 0, ref errors);
                }
                if (openedHere)
                {
                    try { _sw.CloseDoc(target.GetTitle()); }
                    catch (Exception) { }
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint flags);

        /// <summary>
        /// 导出零件缩略图（等轴测视图 PNG）。首选 GetPreviewBitmapFile：直接读取
        /// SLDPRT/SLDASM 内保存的预览位图，无需打开文档、不干扰用户当前编辑状态。
        /// 老文件没有内嵌预览时，退回打开副本、设为等轴测并抓取图形区。
        /// </summary>
        public Dictionary<string, object> CaptureThumbnail(string documentPath, string outputPngPath)
        {
            TplGuard.FileExists(documentPath, TplGuard.LibraryRemedy);
            if (string.IsNullOrWhiteSpace(outputPngPath))
                throw new TplUserException("缩略图输出路径不能为空", "入参校验",
                    "请确认模板已设置缩略图输出路径后重试。");
            string full = Path.GetFullPath(documentPath);
            string outFull = Path.GetFullPath(outputPngPath);
            string outDir = Path.GetDirectoryName(outFull);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            string tempBmp = Path.Combine(string.IsNullOrEmpty(outDir) ? "." : outDir,
                "sw_preview_" + Guid.NewGuid().ToString("N") + ".bmp");
            string source = "preview";
            bool previewDone = false;
            var configs = new List<string>();
            configs.Add("");
            try
            {
                foreach (object raw in DirectJson.ComArray(_sw.GetConfigurationNames(full)))
                {
                    string cfg = Convert.ToString(raw, CultureInfo.InvariantCulture);
                    if (!string.IsNullOrEmpty(cfg) && !configs.Contains(cfg))
                        configs.Add(cfg);
                }
            }
            catch (Exception) { }

            foreach (string cfg in configs)
            {
                try
                {
                    if (File.Exists(tempBmp)) File.Delete(tempBmp);
                    if (_sw.GetPreviewBitmapFile(full, cfg ?? "", tempBmp) &&
                        File.Exists(tempBmp) && new FileInfo(tempBmp).Length > 32)
                    {
                        previewDone = true;
                        break;
                    }
                }
                catch (Exception) { }
            }

            if (previewDone)
            {
                // SolidWorks 的预览 BMP 是 8 位 RLE 且省略调色板，GDI+ 会按 RLE 数据
                // 错误推断颜色（表现为整幅红色）。补上 Windows 默认 256 色表再解码。
                byte[] bmp = RepairPreviewBmp(File.ReadAllBytes(tempBmp));
                using (var stream = new MemoryStream(bmp))
                using (var image = Image.FromStream(stream))
                using (var bitmap = new Bitmap(image))
                    bitmap.Save(outFull, ImageFormat.Png);
            }
            else
            {
                source = "view";
                CaptureViewThumbnail(full, outFull);
            }
            try { if (File.Exists(tempBmp)) File.Delete(tempBmp); }
            catch (Exception) { }

            var info = new FileInfo(outFull);
            if (!info.Exists || info.Length < 64)
                throw new InvalidOperationException("未能从 SolidWorks 生成缩略图。");
            using (var verify = Image.FromFile(outFull))
                return DirectJson.Dict("ok", true, "path", outFull, "source", source,
                    "width", verify.Width, "height", verify.Height, "bytes", info.Length,
                    "configurations", configs.Count - 1);
        }

        /// <summary>
        /// SolidWorks 内嵌预览是 8 位 RLE8 BMP，但没有写调色板（bfOffBits=54）。
        /// GDI+ 会把前 1024 字节 RLE 数据当成调色板，导致整幅变红。这里插入标准
        /// Windows 256 色表并修正文件头，使其能正确解码为 PNG。
        /// </summary>
        private static byte[] RepairPreviewBmp(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 54)
                return bytes ?? new byte[0];
            int offset = BitConverter.ToInt32(bytes, 10);
            int bpp = BitConverter.ToInt32(bytes, 28) & 0xffff;
            int compression = BitConverter.ToInt32(bytes, 30);
            if (offset != 54 || bpp != 8 || compression != 1)
                return bytes;

            const int paletteBytes = 256 * 4;
            int newOffset = 54 + paletteBytes;
            var result = new byte[bytes.Length + paletteBytes];
            Array.Copy(bytes, 0, result, 0, 54);
            int pos = 54;
            int[,] vga =
            {
                {0,0,0}, {128,0,0}, {0,128,0}, {128,128,0},
                {0,0,128}, {128,0,128}, {0,128,128}, {192,192,192},
                {128,128,128}, {255,128,128}, {128,255,128}, {255,255,128},
                {128,128,255}, {255,128,255}, {128,255,255}, {255,255,255}
            };
            for (int i = 0; i < 16; i++)
            {
                result[pos++] = (byte)vga[i, 2];
                result[pos++] = (byte)vga[i, 1];
                result[pos++] = (byte)vga[i, 0];
                result[pos++] = 0;
            }
            for (int i = 16; i < 232; i++)
            {
                int j = i - 16;
                result[pos++] = (byte)((j % 6) * 51);
                result[pos++] = (byte)(((j / 6) % 6) * 51);
                result[pos++] = (byte)((j / 36) * 51);
                result[pos++] = 0;
            }
            for (int i = 232; i < 256; i++)
            {
                byte gray = (byte)((i - 232) * 8 + 8);
                result[pos++] = gray;
                result[pos++] = gray;
                result[pos++] = gray;
                result[pos++] = 0;
            }
            Array.Copy(bytes, offset, result, newOffset, bytes.Length - offset);
            BitConverter.GetBytes(result.Length).CopyTo(result, 2);
            BitConverter.GetBytes(newOffset).CopyTo(result, 10);
            return result;
        }

        /// <summary>预览位图不可用时的兜底：打开文档、切等轴测并抓图形窗口。</summary>
        private void CaptureViewThumbnail(string full, string outputPngPath)
        {
            IModelDoc2 target = null;
            bool openedHere = false;
            IModelDoc2 previous = Active();
            string previousTitle = previous == null ? null : previous.GetTitle();
            foreach (IModelDoc2 doc in OpenDocuments(_sw))
            {
                if (SamePath(doc.GetPathName(), full)) { target = doc; break; }
            }
            if (target == null)
            {
                int errors = 0, warnings = 0;
                target = _sw.OpenDoc6(full, SW_DOC_PART, SW_OPEN_DOC_SILENT, "", ref errors, ref warnings);
                if (target == null)
                    throw new InvalidOperationException("缩略图抓取失败：SolidWorks 打不开 " + full);
                openedHere = true;
            }
            try
            {
                if (previous == null || !SamePath(previous.GetPathName(), full))
                {
                    int errors = 0;
                    _sw.ActivateDoc3(target.GetTitle(), true, 0, ref errors);
                }
                try { target.ShowNamedView2("*Isometric*", -1); }
                catch (Exception) { }
                target.ViewZoomtofit2();
                Thread.Sleep(250);

                IModelView view = target.ActiveView as IModelView;
                if (view == null)
                    throw new InvalidOperationException("缩略图抓取失败：无法获取模型视图。");
                IntPtr hwnd = new IntPtr(view.GetViewHWndx64());
                if (hwnd == IntPtr.Zero)
                    throw new InvalidOperationException("缩略图抓取失败：视图窗口句柄为空。");
                NativeRect rect;
                if (!GetWindowRect(hwnd, out rect))
                    throw new InvalidOperationException("缩略图抓取失败：无法读取视图窗口区域。");
                int width = Math.Abs(rect.Right - rect.Left);
                int height = Math.Abs(rect.Bottom - rect.Top);
                if (width < 32 || height < 32)
                    throw new InvalidOperationException("缩略图抓取失败：视图窗口尺寸异常。");
                using (var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb))
                {
                    using (var graphics = Graphics.FromImage(bitmap))
                    {
                        IntPtr hdc = graphics.GetHdc();
                        try { PrintWindow(hwnd, hdc, 0); }
                        finally { graphics.ReleaseHdc(hdc); }
                    }
                    bitmap.Save(outputPngPath, ImageFormat.Png);
                }
            }
            finally
            {
                if (openedHere)
                {
                    try { _sw.CloseDoc(target.GetTitle()); }
                    catch (Exception) { }
                }
                else if (!string.IsNullOrEmpty(previousTitle))
                {
                    try { int errors = 0; _sw.ActivateDoc3(previousTitle, true, 0, ref errors); }
                    catch (Exception) { }
                }
            }
        }

        private static void FindDimensionOwner(IModelDoc2 model, string name,
            out IFeature owner, out Dictionary<string, object> entry)
        {
            owner = null;
            entry = null;
            foreach (IFeature feature in History(model))
            {
                foreach (Dictionary<string, object> item in DimensionEntries(feature))
                {
                    if (string.Equals(DirectJson.Str(item, "name"), name, StringComparison.Ordinal))
                    {
                        owner = feature;
                        entry = item;
                        return;
                    }
                }
            }
        }

        public Dictionary<string, object> PartSnapshotAt(string path)
        {
            TplGuard.FileExists(path, TplGuard.SessionRemedy);
            string full = Path.GetFullPath(path);
            IModelDoc2 target = null;
            foreach (IModelDoc2 doc in OpenDocuments(_sw))
            {
                if (SamePath(doc.GetPathName(), full))
                {
                    target = doc;
                    break;
                }
            }
            if (target == null)
                throw new InvalidOperationException("零件副本未在 SolidWorks 中打开：" + full);
            IModelDoc2 previous = Active();
            string previousTitle = previous == null ? null : previous.GetTitle();
            bool switched = previous == null || !SamePath(previous.GetPathName(), full);
            if (switched)
            {
                int errors = 0;
                _sw.ActivateDoc3(target.GetTitle(), true, 0, ref errors);
            }
            try
            {
                var dimensions = new List<Dictionary<string, object>>();
                var seen = new HashSet<string>();
                foreach (IFeature feature in Features(target))
                {
                    foreach (Dictionary<string, object> dim in DimensionEntries(feature))
                    {
                        string dimName = DirectJson.Str(dim, "name");
                        if (!string.IsNullOrEmpty(dimName) && seen.Add(dimName))
                            dimensions.Add(dim);
                    }
                }
                var features = new List<Dictionary<string, object>>();
                foreach (IFeature feature in History(target))
                {
                    bool suppressed = false;
                    try
                    {
                        object raw = feature.IsSuppressed2(SW_THIS_CONFIGURATION, null);
                        object[] array = raw as object[];
                        if (array != null && array.Length > 0)
                            suppressed = Convert.ToBoolean(array[0], CultureInfo.InvariantCulture);
                    }
                    catch (Exception) { }
                    features.Add(DirectJson.Dict("name", feature.Name,
                        "type", feature.GetTypeName2(), "suppressed", suppressed));
                }
                Dictionary<string, object> mass = GetMassProperties();
                string material = "";
                try
                {
                    string database;
                    string name = ((IPartDoc)target).GetMaterialPropertyName2("", out database);
                    material = name ?? "";
                }
                catch (Exception) { }
                return DirectJson.Dict("ok", true, "path", full,
                    "dimensions", dimensions.ToArray(), "features", features.ToArray(),
                    "mass_properties", mass["mass_properties"], "material", material);
            }
            finally
            {
                if (switched && !string.IsNullOrEmpty(previousTitle))
                {
                    int errors = 0;
                    _sw.ActivateDoc3(previousTitle, true, 0, ref errors);
                }
            }
        }

        public Dictionary<string, object> GetMassProperties()
        {
            IModelDoc2 model = Require();
            var extension = model.Extension;
            var mp = extension.CreateMassProperty() as IMassProperty;
            if (mp == null)
                throw new TplUserException("SolidWorks 未返回质量属性对象", "出参校验",
                    "请确认活动文档为已完全加载的零件/装配体，必要时重新打开后重试。");
            mp.UseSystemUnits = true;
            var props = DirectJson.Dict(
                "volume_mm3", mp.Volume * 1e9,
                "mass_kg", mp.Mass,
                "density_kg_m3", mp.Density);
            return DirectJson.Dict("ok", true, "mass_properties", props);
        }

        private static List<IView> Views(IDrawingDoc drawing)
        {
            var result = new List<IView>();
            foreach (object raw in DirectJson.ComArray(drawing.GetViews()))
            {
                var view = raw as IView;
                if (view != null && view.Type != 1)
                    result.Add(view);
            }
            return result;
        }

        private static string StripModelSuffix(string fullName, string modelPath)
        {
            if (string.IsNullOrEmpty(fullName) || string.IsNullOrEmpty(modelPath))
                return null;
            string stem = Path.GetFileNameWithoutExtension(modelPath);
            string suffix = "@" + stem + ".Part";
            if (fullName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return fullName.Substring(0, fullName.Length - suffix.Length);
            return null;
        }

        private static List<Dictionary<string, object>> ViewDimensions(IView view)
        {
            var result = new List<Dictionary<string, object>>();
            string reference = view.GetReferencedModelName() ?? "";
            string stem = Path.GetFileNameWithoutExtension(reference);
            foreach (object raw in DirectJson.ComArray(view.GetDisplayDimensions()))
            {
                var shown = raw as IDisplayDimension;
                if (shown == null)
                    continue;
                // 单个标注对象失效（模型引用被改动/删除）不应中断整张图纸的枚举：
                // 旧实现在读取 FullName/SystemValue 时抛异常会一路冒泡到 DrawingApply。
                try
                {
                var dim = shown.GetDimension2(0) as IDimension;
                string full = dim == null ? null : dim.FullName;
                var annotation = shown.GetAnnotation() as IAnnotation;
                bool angular = shown.GetType() == 3;
                double? value = null;
                if (dim != null)
                {
                    double system = dim.SystemValue;
                    value = Math.Round(angular ? system * 180.0 / Math.PI : system * 1000.0, 6);
                }
                result.Add(DirectJson.Dict(
                    "view", view.GetName2(),
                    "annotation", annotation == null ? null : annotation.GetName(),
                    "full_name", full,
                    "model_dim", StripModelSuffix(full, reference),
                    "value", value.HasValue ? (object)value.Value : null,
                    "unit", angular ? "deg" : "mm",
                    "text", shown.GetText(0)));
                }
                catch (Exception) { continue; }
            }
            return result;
        }

        private static List<Dictionary<string, object>> AllViewDimensions(IDrawingDoc drawing)
        {
            var result = new List<Dictionary<string, object>>();
            foreach (IView view in Views(drawing))
                result.AddRange(ViewDimensions(view));
            return result;
        }

        public Dictionary<string, object> DrawingStatus()
        {
            IModelDoc2 model = RequireDrawing();
            var drawing = (IDrawingDoc)model;
            var views = new List<Dictionary<string, object>>();
            var dimensions = new List<Dictionary<string, object>>();
            foreach (IView view in Views(drawing))
            {
                views.Add(DirectJson.Dict("name", view.GetName2(),
                    "referenced_model", view.GetReferencedModelName()));
                dimensions.AddRange(ViewDimensions(view));
            }
            return DirectJson.Dict("ok", true, "title", model.GetTitle(),
                "path", model.GetPathName(), "views", views.ToArray(),
                "dimensions", dimensions.ToArray(),
                "sheet_notes", SheetNotes(drawing)["sheets"],
                "custom_properties", CustomProperties()["properties"]);
        }

        public Dictionary<string, object> SheetNotes(IDrawingDoc drawing)
        {
            var sheets = new List<Dictionary<string, object>>();
            foreach (object raw in DirectJson.ComArray(drawing.GetViews()))
            {
                var view = raw as IView;
                if (view == null || view.Type != 1)
                    continue;
                var notes = new List<Dictionary<string, object>>();
                foreach (object noteRaw in DirectJson.ComArray(view.GetAnnotations()))
                {
                    var annotation = noteRaw as IAnnotation;
                    if (annotation == null || annotation.GetType() != SW_ANNOTATION_NOTE)
                        continue;
                    var note = annotation.GetSpecificAnnotation() as INote;
                    if (note == null)
                        continue;
                    notes.Add(DirectJson.Dict("name", annotation.GetName(),
                        "text", note.GetText(), "linked_text", note.PropertyLinkedText));
                }
                sheets.Add(DirectJson.Dict("view", view.GetName2(), "notes", notes.ToArray()));
            }
            return DirectJson.Dict("ok", true, "sheets", sheets.ToArray());
        }

        public Dictionary<string, object> CustomProperties()
        {
            IModelDoc2 model = Require();
            var manager = model.Extension.CustomPropertyManager[""];
            var properties = new List<Dictionary<string, object>>();
            foreach (object nameRaw in DirectJson.ComArray(manager.GetNames()))
            {
                string name = Convert.ToString(nameRaw, CultureInfo.InvariantCulture);
                string value, resolved;
                try { manager.Get4(name, false, out value, out resolved); }
                catch (Exception) { value = null; resolved = null; }
                properties.Add(DirectJson.Dict("name", name, "value", value,
                    "resolved_value", resolved));
            }
            return DirectJson.Dict("ok", true, "properties", properties.ToArray());
        }

        public Dictionary<string, object> DrawingDeleteDimensions(List<object> modelDims)
        {
            if (modelDims == null)
                throw new TplUserException("待删除标注列表为空（出参校验）", "入参校验",
                    "请重新执行“差异检查”生成删除计划后再同步。");
            IModelDoc2 model = RequireDrawing();
            var drawing = (IDrawingDoc)model;
            var names = new HashSet<string>(StringComparer.Ordinal);
            var exact = new List<Dictionary<string, object>>();
            foreach (object item in modelDims)
            {
                if (item is string)
                    names.Add((string)item);
                else
                {
                    var dict = DirectJson.AsDict(item);
                    if (dict != null)
                        exact.Add(dict);
                }
            }
            var deleted = new List<Dictionary<string, object>>();
            foreach (IView view in Views(drawing))
            {
                foreach (Dictionary<string, object> entry in ViewDimensions(view))
                {
                    var annotationObj = entry["annotation"];
                    if (annotationObj == null)
                        continue;
                    bool hit = names.Contains(DirectJson.Str(entry, "model_dim"));
                    foreach (Dictionary<string, object> item in exact)
                    {
                        if (string.Equals(DirectJson.Str(entry, "view"), DirectJson.Str(item, "view"), StringComparison.Ordinal) &&
                            string.Equals(DirectJson.Str(entry, "full_name"), DirectJson.Str(item, "full_name"), StringComparison.Ordinal) &&
                            string.Equals(DirectJson.Str(entry, "annotation"), DirectJson.Str(item, "annotation"), StringComparison.Ordinal))
                            hit = true;
                    }
                    if (!hit)
                        continue;
                    var found = FindAnnotation(drawing, DirectJson.Str(entry, "view"),
                                               DirectJson.Str(entry, "annotation"));
                    if (found != null && found.Select(true))
                        deleted.Add(DirectJson.Dict("view", DirectJson.Str(entry, "view"),
                            "annotation", DirectJson.Str(entry, "annotation"),
                            "model_dim", DirectJson.Str(entry, "model_dim")));
                }
            }
            if (deleted.Count > 0)
            {
                model.EditDelete();
                model.ClearSelection2(true);
                model.ForceRebuild3(false);
            }
            return DirectJson.Dict("ok", true, "deleted", deleted.ToArray());
        }

        private static IAnnotation FindAnnotation(IDrawingDoc drawing, string viewName, string annotationName)
        {
            foreach (IView view in Views(drawing))
            {
                if (!string.Equals(view.GetName2(), viewName, StringComparison.Ordinal))
                    continue;
                foreach (object raw in DirectJson.ComArray(view.GetAnnotations()))
                {
                    var annotation = raw as IAnnotation;
                    if (annotation != null &&
                        string.Equals(annotation.GetName(), annotationName, StringComparison.Ordinal))
                        return annotation;
                }
            }
            return null;
        }

        public Dictionary<string, object> MarkDimensionsForDrawing(List<string> names, bool mark)
        {
            if (names == null || names.Count == 0)
                throw new TplUserException("待标记尺寸列表为空", "入参校验",
                    "请重新执行“差异检查”后再同步。");
            RequirePart();
            var changed = new List<Dictionary<string, object>>();
            foreach (string name in names)
            {
                try
                {
                    IDisplayDimension display = FindDisplayDimension(name);
                    if (display == null)
                        continue;
                    bool previous = display.MarkedForDrawing;
                    if (previous != mark)
                    {
                        display.MarkedForDrawing = mark;
                        changed.Add(DirectJson.Dict("name", name, "before", previous));
                    }
                }
                catch (Exception exc)
                {
                    // 保留内层 COMException，调用方才能识别 RPC_E_SERVERFAULT 并中止后续写操作。
                    throw new TplUserException("标记尺寸 '" + name + "' 失败：" + exc.Message,
                        "标记出图尺寸", TplGuard.RemedyFor(exc), exc);
                }
            }
            return DirectJson.Dict("ok", true, "changed", changed.ToArray());
        }

        public Dictionary<string, object> RestoreDimensionMarks(List<object> changes)
        {
            if (changes == null)
                throw new TplUserException("待恢复标记列表为空", "入参校验",
                    "请重新执行“差异检查”后再同步。");
            RequirePart();
            var restored = new List<string>();
            foreach (object raw in changes)
            {
                var item = DirectJson.AsDict(raw);
                if (item == null)
                    continue;
                IDisplayDimension display = FindDisplayDimension(DirectJson.Str(item, "name"));
                if (display == null)
                    continue;
                bool previous = DirectJson.Bool(item, "before");
                if (display.MarkedForDrawing != previous)
                {
                    display.MarkedForDrawing = previous;
                    restored.Add(DirectJson.Str(item, "name"));
                }
            }
            return DirectJson.Dict("ok", true, "restored", restored.ToArray());
        }

        private IDisplayDimension FindDisplayDimension(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            IModelDoc2 model = Require();
            foreach (IFeature feature in History(model))
            {
                foreach (IDisplayDimension display in DisplayDimensions(feature))
                {
                    var dim = display.GetDimension2(0) as IDimension;
                    if (dim != null &&
                        string.Equals(dim.GetNameForSelection(), name, StringComparison.Ordinal))
                        return display;
                }
            }
            return null;
        }

        public Dictionary<string, object> DrawingInsertModelDimensions()
        {
            IModelDoc2 model = RequireDrawing();
            var drawing = (IDrawingDoc)model;
            var before = new HashSet<string>();
            foreach (Dictionary<string, object> item in AllViewDimensions(drawing))
                before.Add(Key(item));
            drawing.InsertModelAnnotations3(0, SW_INSERT_DIMENSIONS_MARKED_FOR_DRAWING,
                                            true, false, false, true);
            model.ForceRebuild3(false);
            var added = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> item in AllViewDimensions(drawing))
            {
                if (!before.Contains(Key(item)))
                    added.Add(item);
            }
            return DirectJson.Dict("ok", true, "added", added.ToArray(), "count", added.Count);
        }

        private static string Key(Dictionary<string, object> item)
        {
            return DirectJson.Str(item, "view") + "\u0001" +
                   DirectJson.Str(item, "full_name") + "\u0001" +
                   DirectJson.Str(item, "annotation");
        }

        public Dictionary<string, object> DrawingSetInfo(Dictionary<string, object> fields)
        {
            if (fields == null || fields.Count == 0)
                throw new TplUserException("标题栏字段为空", "入参校验",
                    "请确认差异检查生成了标题栏更新项后再同步。");
            IModelDoc2 model = RequireDrawing();
            foreach (KeyValuePair<string, object> entry in fields)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                    throw new TplUserException("标题栏字段名不能为空", "入参校验",
                        "请检查模板配置中的字段名后重试。");
            }
            var manager = model.Extension.CustomPropertyManager[""];
            var applied = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> pair in fields)
            {
                string value = Convert.ToString(pair.Value, CultureInfo.InvariantCulture);
                manager.Add3(pair.Key, SW_CUSTOM_INFO_TEXT, value, 1);
                string read, resolved;
                manager.Get4(pair.Key, false, out read, out resolved);
                if (!string.Equals(read, value, StringComparison.Ordinal))
                    throw new InvalidOperationException("自定义属性 '" + pair.Key + "' 写入失败。");
                applied[pair.Key] = value;
            }
            if (applied.Count > 0)
                model.ForceRebuild3(false);
            var notes = new Dictionary<string, object>();
            foreach (object sheetRaw in DirectJson.AsList(SheetNotes((IDrawingDoc)model)["sheets"]))
            {
                var sheet = DirectJson.AsDict(sheetRaw);
                if (sheet == null)
                    continue;
                foreach (object noteRaw in DirectJson.AsList(sheet["notes"]))
                {
                    var note = DirectJson.AsDict(noteRaw);
                    if (note == null)
                        continue;
                    string linked = DirectJson.Str(note, "linked_text") ?? "";
                    if (linked.StartsWith("$PRP", StringComparison.Ordinal))
                        notes[DirectJson.Str(note, "name")] = DirectJson.Dict(
                            "linked", linked, "text", DirectJson.Str(note, "text"));
                }
            }
            return DirectJson.Dict("ok", true, "applied", applied, "notes", notes);
        }

        public Dictionary<string, object> DrawingSaveAs(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new TplUserException("图纸另存路径不能为空", "入参校验",
                    "请填写有效图号后重试。");
            IModelDoc2 model = RequireDrawing();
            string full = Path.GetFullPath(path);
            if (!full.EndsWith(".slddrw", StringComparison.OrdinalIgnoreCase))
                full += ".slddrw";
            model.SaveAs3(full, SW_SAVE_AS_CURRENT_VERSION, SW_SAVE_AS_OPTIONS_SILENT);
            System.Threading.Thread.Sleep(100);
            var info = new FileInfo(full);
            if (!info.Exists || info.Length <= 0)
                throw new InvalidOperationException("图纸另存失败：" + full);
            return DirectJson.Dict("ok", true, "path", full, "title", model.GetTitle(),
                "bytes", info.Length);
        }
    }
}
