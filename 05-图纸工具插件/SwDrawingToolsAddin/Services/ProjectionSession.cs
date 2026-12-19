using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 视图投影线只读会话：在活动图纸的临时副本上调用 IView.GetPolylines7 读取投影线。
    /// 实测 SolidWorks 2022 对正在编辑的活动图纸调用 IView.GetPolylines7 后，再保存该图纸会把视图
    /// 几何缓存写残（局部视图轮廓、部分投影轮廓在 DWG 导出和下次打开时丢失，且原文件被保存后不可恢复；
    /// GraphicsRedraw2/EditRebuild3/ForceRebuild3 均无法修复）。在临时副本上调用则不影响原图，
    /// 副本读取后直接关闭并删除。
    /// </summary>
    internal sealed class ProjectionSession : IDisposable
    {
        [ThreadStatic] private static ProjectionSession _current;
        private static ISldWorks _lastSw;

        private readonly ISldWorks _sw;
        private readonly string _livePath;
        private readonly string _scratchPath;
        private readonly ModelDoc2 _scratchDoc;
        private readonly List<IView> _views = new List<IView>();
        private readonly List<string> _names = new List<string>();
        private bool _disposed;

        private ProjectionSession(ISldWorks sw, string livePath, string scratchPath, ModelDoc2 scratchDoc)
        {
            _sw = sw;
            _livePath = livePath;
            _scratchPath = scratchPath;
            _scratchDoc = scratchDoc;
        }

        /// <summary>记录宿主 ISldWorks，供未显式 Enter 的只读诊断调用兜底打开临时副本。</summary>
        public static void RememberSw(ISldWorks sw)
        {
            if (sw != null) _lastSw = sw;
        }

        public static bool HasCurrent
        {
            get { return _current != null && !_current._disposed; }
        }

        /// <summary>
        /// 在作用域内读取投影线时复用同一份临时副本；嵌套调用返回 null 表示外层已建立会话。
        /// 创建失败同样返回 null（调用方随后退回只读兜底，不写原图）。
        /// </summary>
        public static IDisposable Enter(ISldWorks sw, ModelDoc2 liveDoc)
        {
            if (sw == null || liveDoc == null) return null;
            RememberSw(sw);
            if (_current != null && !_current._disposed)
            {
                string path = "";
                try { path = liveDoc.GetPathName() ?? ""; } catch (Exception) { }
                if (string.Equals(_current._livePath, path, StringComparison.OrdinalIgnoreCase))
                    return null; // 嵌套复用外层会话
            }
            ProjectionSession session = TryCreate(sw, liveDoc);
            if (session == null) return null;
            _current = session;
            return session;
        }

        /// <summary>
        /// 读取指定活动图纸视图的投影折线（GetPolylines7 原始数组）。有会话时走临时副本；
        /// 无会话时（只读诊断工具直接调用）用已记录的宿主打开一次性临时副本，仍避免触碰原图。
        /// </summary>
        public static bool TryReadPolylines(IView liveView, out double[] polylines)
        {
            polylines = null;
            if (liveView == null) return false;
            ProjectionSession current = _current;
            if (current != null && !current._disposed)
                return current.ReadFromScratch(liveView, out polylines);

            ISldWorks sw = _lastSw;
            if (sw == null) return false;
            ModelDoc2 doc = null;
            try { doc = sw.ActiveDoc as ModelDoc2; } catch (Exception) { }
            if (doc == null) return false;
            ProjectionSession temp = TryCreate(sw, doc);
            if (temp == null) return false;
            try { return temp.ReadFromScratch(liveView, out polylines); }
            finally { temp.Dispose(); }
        }

        private static ProjectionSession TryCreate(ISldWorks sw, ModelDoc2 liveDoc)
        {
            string scratchPath = null;
            try
            {
                string livePath = liveDoc.GetPathName();
                if (string.IsNullOrEmpty(livePath) || !File.Exists(livePath)) return null;
                string dir = Path.GetDirectoryName(livePath);
                if (string.IsNullOrEmpty(dir)) return null;
                // 副本与源图同目录，保证图纸引用的零件/装配体相对路径可解析；读后即删。
                scratchPath = Path.Combine(dir, Path.GetFileNameWithoutExtension(livePath) +
                    "-projtmp-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".SLDDRW");
                File.Copy(livePath, scratchPath, false);

                int errors = 0;
                int warnings = 0;
                ModelDoc2 scratchDoc = sw.OpenDoc6(scratchPath,
                    (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
                if (scratchDoc == null)
                {
                    TryDelete(scratchPath);
                    return null;
                }
                var session = new ProjectionSession(sw, livePath, scratchPath, scratchDoc);
                session.CollectViews();
                // 副本打开后会把活动文档切到副本；立即切回原图，分析代码仍以原图为 ActiveDoc。
                try
                {
                    if (scratchDoc != null)
                    {
                        int e = 0;
                        sw.ActivateDoc3(livePath, false,
                            (int)swOpenDocOptions_e.swOpenDocOptions_Silent, ref e);
                    }
                }
                catch (Exception) { }
                return session;
            }
            catch (Exception)
            {
                TryDelete(scratchPath);
                return null;
            }
        }

        private void CollectViews()
        {
            DrawingDoc dd = _scratchDoc as DrawingDoc;
            if (dd == null) return;
            string originalSheet = "";
            try { originalSheet = DimLayoutService.CurrentSheet(_scratchDoc); } catch (Exception) { }
            object[] sheetNames = null;
            try { sheetNames = dd.GetSheetNames() as object[]; } catch (Exception) { }
            if (sheetNames != null)
            {
                foreach (object o in sheetNames)
                {
                    string sheetName = Convert.ToString(o);
                    if (string.IsNullOrEmpty(sheetName)) continue;
                    try { dd.ActivateSheet(sheetName); } catch (Exception) { continue; }
                    ISheet sheet = null;
                    try { sheet = dd.GetCurrentSheet() as ISheet; } catch (Exception) { }
                    if (sheet == null) continue;
                    object[] views = null;
                    try { views = sheet.GetViews() as object[]; } catch (Exception) { }
                    if (views == null) continue;
                    foreach (object vo in views)
                    {
                        IView v = vo as IView;
                        if (v == null) continue;
                        AddView(v);
                    }
                }
            }
            // 补充图纸页根视图（swDrawingViewType=1 的图纸1）等不在 sheet.GetViews() 中的对象。
            try
            {
                IView v = dd.IGetFirstView();
                int guard = 0;
                while (v != null && guard < 500)
                {
                    AddView(v);
                    v = v.IGetNextView();
                    guard++;
                }
            }
            catch (Exception) { }
            if (!string.IsNullOrEmpty(originalSheet))
            {
                try { dd.ActivateSheet(originalSheet); } catch (Exception) { }
            }
        }

        private void AddView(IView view)
        {
            if (view == null) return;
            string name = SafeName(view);
            int type = -1;
            try { type = view.Type; } catch (Exception) { }
            for (int i = 0; i < _views.Count; i++)
            {
                if (!string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase)) continue;
                int existingType = -1;
                try { existingType = _views[i].Type; } catch (Exception) { }
                if (existingType == type) return;
            }
            _views.Add(view);
            _names.Add(name ?? "");
        }

        private static string SafeName(IView view)
        {
            try
            {
                string name = view.GetName2();
                if (!string.IsNullOrEmpty(name)) return name;
            }
            catch (Exception) { }
            try { return view.Name ?? ""; } catch (Exception) { return ""; }
        }

        private bool ReadFromScratch(IView liveView, out double[] polylines)
        {
            polylines = null;
            string liveName = SafeName(liveView);
            int liveType = -1;
            try { liveType = liveView.Type; } catch (Exception) { }
            double[] liveOutline = null;
            try { liveOutline = DrawingDimensionReader.OutlineMm(liveView); } catch (Exception) { }

            int best = -1, nameOnly = -1;
            for (int i = 0; i < _views.Count; i++)
            {
                if (!string.Equals(_names[i], liveName, StringComparison.OrdinalIgnoreCase)) continue;
                if (nameOnly < 0) nameOnly = i;
                int type = -1;
                try { type = _views[i].Type; } catch (Exception) { }
                if (liveType >= 0 && type != liveType) continue;
                double[] outline = null;
                try { outline = DrawingDimensionReader.OutlineMm(_views[i]); } catch (Exception) { }
                if (liveOutline != null && outline != null && outline.Length >= 4 && liveOutline.Length >= 4 &&
                    Math.Abs(outline[0] - liveOutline[0]) < 0.5 && Math.Abs(outline[1] - liveOutline[1]) < 0.5 &&
                    Math.Abs(outline[2] - liveOutline[2]) < 0.5 && Math.Abs(outline[3] - liveOutline[3]) < 0.5)
                {
                    best = i;
                    break;
                }
                if (best < 0) best = i;
            }
            if (best < 0) best = nameOnly;
            if (best < 0) return false;

            try
            {
                object data;
                _views[best].GetPolylines7((short)swCrossHatchFilter_e.swCrossHatchExclude, out data);
                polylines = data as double[];
                return polylines != null;
            }
            catch (COMException) { return false; }
            catch (Exception) { return false; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (ReferenceEquals(_current, this)) _current = null;
            try
            {
                if (_scratchDoc != null)
                {
                    bool dirty = false;
                    try { dirty = _scratchDoc.GetSaveFlag(); } catch (Exception) { }
                    if (dirty)
                    {
                        // 只在临时副本上保存，避免关闭时弹保存对话框；副本随后删除。
                        int errors = 0, warnings = 0;
                        try
                        {
                            _scratchDoc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                                ref errors, ref warnings);
                        }
                        catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
            try { _sw.CloseDoc(_scratchPath); } catch (Exception) { }
            try
            {
                ModelDoc2 active = _sw.ActiveDoc as ModelDoc2;
                string activePath = active == null ? "" : (active.GetPathName() ?? "");
                if (!string.Equals(activePath, _livePath, StringComparison.OrdinalIgnoreCase))
                {
                    int errors = 0;
                    _sw.ActivateDoc3(_livePath, false,
                        (int)swOpenDocOptions_e.swOpenDocOptions_Silent, ref errors);
                }
            }
            catch (Exception) { }
            _views.Clear();
            _names.Clear();
            TryDelete(_scratchPath);
        }

        private static void TryDelete(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }
    }
}
