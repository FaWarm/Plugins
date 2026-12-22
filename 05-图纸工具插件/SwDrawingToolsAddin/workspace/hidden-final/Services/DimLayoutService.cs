using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 读取当前工程图选中视图的尺寸，计算布局并执行；所有 COM 调用在 UI/COM 线程同步完成。
    /// </summary>
    public sealed class DimLayoutService
    {
        private readonly ISldWorks _sw;
        private LayoutReport _lastReport;

        public DimLayoutService(ISldWorks sw)
        {
            if (sw == null)
                throw new ArgumentNullException("sw");
            _sw = sw;
        }

        public LayoutReport LastReport { get { return _lastReport; } }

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
                error = "当前文档不是工程图，尺寸布局仅支持 SLDDRW。";
                return null;
            }
            return doc;
        }

        internal static List<IView> SelectedViews(ModelDoc2 doc)
        {
            var views = new List<IView>();
            SelectionMgr sel = doc.SelectionManager as SelectionMgr;
            if (sel == null)
                return views;
            int count = sel.GetSelectedObjectCount2(-1);
            for (int i = 1; i <= count; i++)
            {
                object obj = sel.GetSelectedObject(i);
                IView view = obj as IView;
                if (view != null && views.IndexOf(view) < 0)
                    views.Add(view);
            }
            return views;
        }

        public LayoutReport Analyze(LayoutOptions options)
        {
            if (options == null)
                throw new ArgumentNullException("options");
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null)
                throw new InvalidOperationException(error);

            List<IView> views = SelectedViews(doc);
            if (views.Count == 0)
                throw new InvalidOperationException("请先在工程图中选中一个或多个视图，再执行尺寸布局优化。");

            var report = new LayoutReport();
            report.Document = doc.GetPathName();
            report.Source = doc;
            report.SheetName = CurrentSheet(doc);
            report.ViewCount = views.Count;

            var sheet = (ISheet)((DrawingDoc)doc).GetCurrentSheet();
            double width = 0, height = 0;
            sheet.GetSize(ref width, ref height);
            double margin = options.MarginMm;
            if (!(width * 1000 > 2 * margin && height * 1000 > 2 * margin && margin >= 0))
                throw new InvalidOperationException("图纸尺寸无效或留边过大。");
            var outlines = new Dictionary<IView, double[]>();
            foreach (object obj in (object[])sheet.GetViews())
            {
                var candidate = obj as IView;
                if (candidate == null) continue;
                var bounds = DrawingDimensionReader.OutlineMm(candidate);
                if (bounds != null) outlines[candidate] = bounds;
            }
            foreach (IView view in views)
            {
                string viewName = "";
                try { viewName = view.Name; }
                catch (Exception) { viewName = "未命名视图"; }

                double[] outline;
                if (!outlines.TryGetValue(view, out outline)) continue;
                var space = new LayoutSpace { Bounds = new[] { margin, margin, width * 1000 - margin, height * 1000 - margin } };
                foreach (var pair in outlines)
                    if (pair.Key != view) space.Neighbors.Add(pair.Value);
                try
                {
                    object data;
                    view.GetPolylines7((short)swCrossHatchFilter_e.swCrossHatchExclude, out data);
                    var transform = view.ModelToViewTransform;
                    if (transform != null)
                        space.ReadPolylines(data as double[], (double[])transform.ArrayData);
                }
                catch (COMException) { /* Some display modes have no projected curves. */ }
                report.SegmentCount += space.SegmentCount;
                if (space.SegmentCount == 0) report.MissingGeometryViews++;
                // Keep each view independent even when two view names match.
                var items = DrawingDimensionReader.Read(view.GetDisplayDimensions() as object[],
                    viewName, options.TextHeightMm, true);
                DimLayoutEngine.Plan(items, outline, options, space);
                report.Items.AddRange(items);
            }

            report.DimensionCount = report.Items.Count;
            if (report.DimensionCount == 0)
                throw new InvalidOperationException("选中视图中没有可处理的显示尺寸。");

            report.MovedCount = CountMoved(report.Items);
            report.SkippedCount = CountSkipped(report.Items);
            _lastReport = report;
            return report;
        }

        private static int CountMoved(List<DimItem> items)
        {
            int n = 0;
            foreach (DimItem item in items)
                if (item.Moved) n++;
            return n;
        }

        private static int CountSkipped(List<DimItem> items)
        {
            int n = 0;
            foreach (DimItem item in items)
                if (item.Skipped) n++;
            return n;
        }

        internal static string CurrentSheet(ModelDoc2 doc)
        {
            return ((ISheet)((DrawingDoc)doc).GetCurrentSheet()).GetName();
        }

        private void Validate(LayoutReport report)
        {
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null || report == null || !ReferenceEquals(report.Source, doc)
                || report.Document != doc.GetPathName() || report.SheetName != CurrentSheet(doc))
                throw new InvalidOperationException("请返回分析时的工程图和图纸页。");
        }

        private static bool AtPosition(DimItem item, double x, double y)
        {
            var pos = item.Annotation.GetPosition() as double[];
            return pos != null && pos.Length >= 2 &&
                Math.Abs(pos[0]*1000 - x) <= .001 && Math.Abs(pos[1]*1000 - y) <= .001;
        }

        private static bool Move(DimItem item, bool undo)
        {
            try
            {
                double x = undo ? item.OldX : item.NewX;
                double y = undo ? item.OldY : item.NewY;
                if (item.DisplayDimension.OffsetText)
                {
                    item.Reason = "文字偏移已启用，未移动";
                    return false;
                }
                bool ok = item.Annotation.SetPosition2(x/1000, y/1000, item.OldZ);
                if (ok && AtPosition(item, x, y)) return true;
                item.Reason = undo ? "撤销位置未确认" : "定位未确认";
            }
            catch (Exception ex)
            {
                item.Reason = (undo ? "撤销失败：" : "定位失败：") + ex.Message;
            }
            return false;
        }

        public int RemoveHiddenDimensions(Func<string, bool> confirm)
        {
            string error;
            var doc = RequireDrawing(out error);
            if (doc == null) throw new InvalidOperationException(error);
            return HiddenDimensionCleaner.Run(_sw, doc, confirm, () => _lastReport = null);
        }

        public int Apply(LayoutReport report)
        {
            Validate(report);
            if (report != _lastReport || report.Applied)
                throw new InvalidOperationException("请重新分析后再应用。");
            foreach (var item in report.Items)
                if (item.Moved && !item.Skipped && (item.Annotation == null ||
                    item.Annotation.Visible != (int)swAnnotationVisibilityState_e.swAnnotationVisible ||
                    item.DisplayDimension.OffsetText || !AtPosition(item, item.OldX, item.OldY)))
                    throw new InvalidOperationException("标注位置或偏移状态已变化，请重新分析。");
            report.Applied = true;
            int applied = 0;
            foreach (DimItem item in report.Items)
            {
                if (!item.Moved || item.Skipped || item.Annotation == null) continue;
                if (Move(item, false))
                {
                    report.UndoItems.Add(item);
                    applied++;
                    continue;
                }
                item.Skipped = true;
                // A constrained dimension may move even when the requested point was rejected.
                bool unchanged = false;
                try { unchanged = AtPosition(item, item.OldX, item.OldY); }
                catch (COMException) { }
                if (unchanged || Move(item, true))
                    item.Reason = "无法准确定位，已确认保留原位";
                else
                {
                    item.Reason = "回退失败，请重试撤销并复核";
                    report.UndoItems.Add(item);
                    break;
                }
            }
            return applied;
        }

        public int Undo(LayoutReport report)
        {
            Validate(report);
            _lastReport = null;
            return report.UndoItems.RemoveAll(item => item.Annotation != null && Move(item, true));
        }

        internal static void SaveChecked(ModelDoc2 doc)
        {
            int errors = 0, warnings = 0;
            if (doc.IsOpenedReadOnly() || !doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                ref errors, ref warnings) || errors != 0 || doc.GetSaveFlag())
                throw new InvalidOperationException("原图只读或保存未完成，已停止。错误码 " + errors + "，警告码 " + warnings);
        }

        public bool Save()
        {
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null)
                throw new InvalidOperationException(error);
            SaveChecked(doc);
            return true;
        }
    }
}
