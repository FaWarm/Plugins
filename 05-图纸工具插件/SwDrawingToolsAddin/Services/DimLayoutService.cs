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
        private readonly HashSet<string> _locks = new HashSet<string>(StringComparer.Ordinal);
        private ModelDoc2 _lockDoc;
        private string _lockSheet;

        private static string Key(DimItem item)
        {
            return item.ViewName + "\n" + item.DisplayDimension.GetNameForSelection();
        }

        public void SetLocked(LayoutReport report, DimItem item, bool locked)
        {
            Validate(report);
            if (report != _lastReport || report.Applied || !report.Items.Contains(item) || item.Hidden)
                throw new InvalidOperationException("请在当前分析中选择可见尺寸。");
            string key = Key(item);
            if (locked) _locks.Add(key);
            else _locks.Remove(key);
            item.Locked = locked;
            item.Included = !locked;
        }

        internal static void Highlight(ModelDoc2 doc, params IAnnotation[] targets)
        {
            Highlight(doc, null, targets);
        }

        /// <summary>
        /// 只选中给定标注，并优先缩放到 focusBox（文字框+冲突图线的并集，mm）；
        /// 无 focusBox 时退回缩放到所选对象。用于“文字压线”只定位文本与线，不选中无关对象。
        /// </summary>
        internal static void Highlight(ModelDoc2 doc, double[] focusBox, params IAnnotation[] targets)
        {
            if (targets == null || targets.Length == 0)
                throw new InvalidOperationException("当前结果没有关联标注，请重新分析。");
            foreach (var ann in targets)
                if (ann == null || ann.Visible != (int)swAnnotationVisibilityState_e.swAnnotationVisible)
                    throw new InvalidOperationException("标注隐藏或不可用，未改变其可见性。");
            doc.ClearSelection2(true);
            try
            {
                foreach (var ann in targets)
                    if (!ann.Select3(true, null)) throw new InvalidOperationException("选择标注失败，请刷新结果。");
                if (((SelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(-1) != targets.Length)
                    throw new InvalidOperationException("选择结果不完整，请刷新结果。");
                if (focusBox != null && focusBox.Length >= 4 &&
                    focusBox[2] - focusBox[0] > .1 && focusBox[3] - focusBox[1] > .1)
                {
                    double pad = 2.0;
                    doc.ViewZoomTo2((focusBox[0] - pad) / 1000.0, (focusBox[1] - pad) / 1000.0, 0.0,
                        (focusBox[2] + pad) / 1000.0, (focusBox[3] + pad) / 1000.0, 0.0);
                }
                else doc.ViewZoomToSelection();
            }
            catch
            {
                doc.ClearSelection2(true);
                throw;
            }
        }

        public void Locate(LayoutReport report, DimItem item)
        {
            Validate(report);
            if (!report.Items.Contains(item)) throw new InvalidOperationException("请选择当前分析结果。");
            var targets = new List<IAnnotation> { item.Annotation };
            if (item.ConflictAnnotations != null)
                foreach (IAnnotation ann in item.ConflictAnnotations)
                    if (ann != null && !targets.Contains(ann)) targets.Add(ann);
            Highlight(report.Source, item.ConflictBox, targets.ToArray());
        }

        public DimLayoutService(ISldWorks sw)
        {
            if (sw == null)
                throw new ArgumentNullException("sw");
            _sw = sw;
            ProjectionSession.RememberSw(sw);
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

        public LayoutReport Analyze(LayoutOptions options, ICollection<IView> viewsOverride = null)
        {
            // 投影线从临时副本读取（ProjectionSession），分析全程复用同一份副本，结束即关闭删除。
            using (ProjectionSession.Enter(_sw, _sw.ActiveDoc as ModelDoc2))
                return AnalyzeCore(options, viewsOverride);
        }

        private LayoutReport AnalyzeCore(LayoutOptions options, ICollection<IView> viewsOverride)
        {
            if (options == null)
                throw new ArgumentNullException("options");
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null)
                throw new InvalidOperationException(error);

            List<IView> views = viewsOverride == null
                ? SelectedViews(doc)
                : new List<IView>(viewsOverride);
            if (views.Count == 0)
                throw new InvalidOperationException(viewsOverride == null
                    ? "请先在工程图中选中一个或多个视图，再执行尺寸布局优化。"
                    : "指定图纸页没有可用视图。");

            var report = new LayoutReport();
            report.Document = doc.GetPathName();
            report.Source = doc;
            report.SheetName = CurrentSheet(doc);
            report.ViewCount = views.Count;
            report.AutoLayoutEnabled = options.AutoArrange;
            if (!ReferenceEquals(_lockDoc, doc) || _lockSheet != report.SheetName)
            {
                _locks.Clear();
                _lockDoc = doc;
                _lockSheet = report.SheetName;
            }

            var sheet = (ISheet)((DrawingDoc)doc).GetCurrentSheet();
            double width = 0, height = 0;
            sheet.GetSize(ref width, ref height);
            // P1-D：逐页比例与局部放大视图计数（只读）。
            SheetPageInfo page = PageScopeService.ReadSheet(sheet, report.SheetName);
            report.SheetScale = page.SheetScale;
            report.DetailViewCount = page.DetailViews.Count;
            // P1-C：页级避让区，所有选中视图共用；排除自身视图的标注。
            AvoidanceReport avoidance = AvoidanceService.Scan(sheet, views, options,
                options.AvoidTables ? new DrawingRegionService(_sw).Scan(new RegionOptions()) : null,
                ((IDrawingDoc)doc).IGetFirstView());
            report.AvoidZones.AddRange(avoidance.Zones);
            report.AvoidanceNotes.AddRange(avoidance.Notes);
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
                space.AvoidZones.AddRange(avoidance.Zones);
                ReadProjection(view, space);
                report.SegmentCount += space.SegmentCount;
                if (space.SegmentCount == 0) report.MissingGeometryViews++;
                // 视图本体包围框：优先取投影折线范围（不含标注），缺失/退化或超出视图外框时退回视图外框。
                double[] body = space.ProjectionBounds();
                if (body == null || body[2] - body[0] < 1 || body[3] - body[1] < 1
                    || body[0] < outline[0] - 2 || body[1] < outline[1] - 2
                    || body[2] > outline[2] + 2 || body[3] > outline[3] + 2) body = outline;
                space.BodyBounds = body;
                // Keep each view independent even when two view names match.
                var items = DrawingDimensionReader.Read(view.GetDisplayDimensions() as object[],
                    viewName, options.TextHeightMm, true);
                // 实际文字框与标注显示图线：文字重叠/文字压线按真实几何判定，读不到时布局引擎回退估算框。
                foreach (var item in items)
                {
                    if (item.Hidden || item.DisplayDimension == null) continue;
                    item.Side = CheckRules.Side(item, outline);
                    TextGeometry geometry = TextGeometryReader.Read(item.DisplayDimension, item,
                        options.TextHeightMm, item.Side);
                    item.TextRects = geometry.Texts;
                    item.Geometry = geometry;
                    space.AddAnnotationGeometry(item, geometry);
                }
                // 锁定项在规划前排除，保证不会被避让/重叠规则推动。
                if (_locks.Count != 0)
                    foreach (var item in items)
                        if (!item.Hidden && _locks.Contains(Key(item)))
                        {
                            item.Locked = true;
                            item.Included = false;
                        }
                DimLayoutEngine.Plan(items, outline, options, space);
                var identityRead = new HashSet<DimItem>();
                for (int i = 0; i < items.Count; i++)
                    for (int j = i + 1; j < items.Count; j++)
                    {
                        DimItem a = items[i], b = items[j];
                        if (a.Hidden || b.Hidden || string.IsNullOrWhiteSpace(a.Text) || a.Text != b.Text) continue;
                        if (identityRead.Add(a)) DrawingDimensionReader.ReadMeasurementIdentity(a, doc, view);
                        if (identityRead.Add(b)) DrawingDimensionReader.ReadMeasurementIdentity(b, doc, view);
                        bool confirmed = CheckRules.IsConfirmedDuplicate(a, b);
                        if (!confirmed && !CheckRules.IsSuspectedDuplicate(a, b)) continue;
                        if (confirmed)
                        {
                            double aGap = DistanceOutside(a, body), bGap = DistanceOutside(b, body);
                            bool keepA = a.Locked != b.Locked ? a.Locked :
                                a.OldOffsetText != b.OldOffsetText ? a.OldOffsetText : aGap <= bGap;
                            (keepA ? a : b).DuplicateReview = "确认重复 " + a.Text + "，建议保留本条";
                            (keepA ? b : a).DuplicateReview = "确认重复 " + a.Text + "，建议复核移除本条";
                        }
                        else
                        {
                            if (!a.NeedsReview) a.DuplicateReview = "疑似重复 " + a.Text + "，请核对测量对象";
                            if (!b.NeedsReview) b.DuplicateReview = "疑似重复 " + b.Text + "，请核对测量对象";
                        }
                        a.Included = false;
                        b.Included = false;
                        a.AddConflictAnnotation(b.Annotation);
                        b.AddConflictAnnotation(a.Annotation);
                        if (a.Geometry != null && b.Geometry != null)
                        {
                            double[] box = SheetLineRules.FocusBoxOfRects(a.Geometry.Texts, b.Geometry.Texts, 2);
                            a.MergeConflictBox(box);
                            b.MergeConflictBox(box);
                        }
                    }
                if (space.AutoStats != null)
                {
                    report.AutoCandidateCount += space.AutoStats.CandidateCount;
                    report.AutoMovedCount += space.AutoStats.MovedCount;
                    report.AutoKeptCount += space.AutoStats.KeptCount;
                    report.AutoLimitedCount += space.AutoStats.LimitedCount;
                }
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

        private static double DistanceOutside(DimItem item, double[] body)
        {
            double x = Math.Max(0, Math.Max(body[0] - item.OldX, item.OldX - body[2]));
            double y = Math.Max(0, Math.Max(body[1] - item.OldY, item.OldY - body[3]));
            return x * x + y * y;
        }

        internal static void ReadProjection(IView view, LayoutSpace space)
        {
            try
            {
                // 关键：不能对用户正在编辑的活动图纸直接调用 IView.GetPolylines7。
                // 实测 SW 2022 调用后保存图纸会丢失视图几何缓存（局部视图轮廓等），
                // 改由 ProjectionSession 在临时副本上读取；副本读取失败时按“未读取到投影线”降级。
                double[] polylines;
                if (!ProjectionSession.TryReadPolylines(view, out polylines) || polylines == null)
                    return;
                // GetPolylines7 返回视图本地轴向的模型坐标（米）；GetXform 给视图在图纸上的中心(x,y)与比例。
                double[] xf = ToDoubles(view.GetXform());
                if (xf != null && xf.Length >= 3 && xf[2] > 0)
                {
                    space.ReadPolylines(polylines);
                    space.MapProjection(xf[2], xf[0] * 1000, xf[1] * 1000);
                    return;
                }
                var transform = view.ModelToViewTransform;
                if (transform != null)
                    space.ReadPolylines(polylines, (double[])transform.ArrayData);
            }
            catch (COMException) { /* Some display modes have no projected curves. */ }
        }

        private static double[] ToDoubles(object value)
        {
            double[] d = value as double[];
            if (d != null) return d;
            object[] o = value as object[];
            if (o == null) return null;
            d = new double[o.Length];
            for (int i = 0; i < o.Length; i++)
                try { d[i] = Convert.ToDouble(o[i]); } catch (Exception) { return null; }
            return d;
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

        public static string CurrentSheet(ModelDoc2 doc)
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
                if (item.Requested && (item.Annotation == null ||
                    item.Annotation.Visible != (int)swAnnotationVisibilityState_e.swAnnotationVisible ||
                    item.DisplayDimension.OffsetText || !AtPosition(item, item.OldX, item.OldY)))
                    throw new InvalidOperationException("标注位置或偏移状态已变化，请重新分析。");
            if (report.RequestedCount == 0) return 0;
            report.Applied = true;
            int applied = 0;
            foreach (DimItem item in report.Items)
            {
                if (!item.Requested) continue;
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
