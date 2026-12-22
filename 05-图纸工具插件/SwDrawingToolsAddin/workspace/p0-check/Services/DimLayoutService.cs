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

        private static List<IView> SelectedViews(ModelDoc2 doc)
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

        private static double[] AsDoubles(object value, int expected)
        {
            var arr = value as double[];
            if (arr != null && arr.Length >= expected)
                return arr;
            var objArr = value as object[];
            if (objArr != null && objArr.Length >= expected)
            {
                var result = new double[objArr.Length];
                for (int i = 0; i < objArr.Length; i++)
                    result[i] = Convert.ToDouble(objArr[i], System.Globalization.CultureInfo.InvariantCulture);
                return result;
            }
            return null;
        }

        /// <summary>
        /// SolidWorks 2022 返回 4 元素 [left,bottom,right,top]；部分版本返回 6 元素
        /// [left,bottom,z,right,top,z]。统一换算为 mm 的 4 元素外框。
        /// </summary>
        private static double[] OutlineMm(IView view)
        {
            double[] raw = AsDoubles(view.GetOutline(), 4);
            if (raw == null)
                return null;
            var result = new double[4];
            result[0] = raw[0] * 1000.0;
            result[1] = raw[1] * 1000.0;
            if (raw.Length >= 6)
            {
                result[2] = raw[3] * 1000.0;
                result[3] = raw[4] * 1000.0;
            }
            else
            {
                result[2] = raw[2] * 1000.0;
                result[3] = raw[3] * 1000.0;
            }
            return result;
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

            foreach (IView view in views)
            {
                string viewName = "";
                try { viewName = view.Name; }
                catch (Exception) { viewName = "未命名视图"; }

                double[] outlineMm = OutlineMm(view);
                if (outlineMm == null)
                    continue;

                object dimsObj = view.GetDisplayDimensions();
                var dims = dimsObj as object[];
                if (dims == null)
                    continue;

                foreach (object dimObj in dims)
                {
                    IDisplayDimension dd = dimObj as IDisplayDimension;
                    if (dd == null)
                        continue;
                    IAnnotation ann = dd.GetAnnotation() as IAnnotation;
                    if (ann == null)
                        continue;
                    double[] pos = AsDoubles(ann.GetPosition(), 3);
                    if (pos == null)
                        continue;

                    var item = new DimItem();
                    item.ViewName = viewName;
                    item.DisplayDimension = dd;
                    item.Annotation = ann;
                    item.OldX = pos[0] * 1000.0;
                    item.OldY = pos[1] * 1000.0;
                    item.OldZ = pos[2];
                    item.WidthM = DimLayoutEngine.EstimateWidth(TextOf(dd), options.TextHeightMm);

                    try { item.Name = ann.GetName(); }
                    catch (Exception) { item.Name = SafeName(dd); }
                    if (string.IsNullOrEmpty(item.Name))
                        item.Name = SafeName(dd);
                    item.Text = TextOf(dd);

                    try { item.TypeCode = dd.Type2; }
                    catch (Exception) { item.TypeCode = 0; }
                    item.TypeName = Enum.GetName(typeof(swDimensionType_e), item.TypeCode) ?? item.TypeCode.ToString();

                    try { item.OldOffsetText = dd.OffsetText; }
                    catch (Exception) { item.OldOffsetText = false; }

                    report.Items.Add(item);
                }
            }

            report.DimensionCount = report.Items.Count;
            if (report.DimensionCount == 0)
                throw new InvalidOperationException("选中视图中没有可处理的显示尺寸。");

            // 每个视图独立布局，避免跨视图串位。
            var byView = new Dictionary<string, List<DimItem> >();
            foreach (DimItem item in report.Items)
            {
                List<DimItem> list;
                if (!byView.TryGetValue(item.ViewName, out list))
                {
                    list = new List<DimItem>();
                    byView[item.ViewName] = list;
                }
                list.Add(item);
            }
            foreach (KeyValuePair<string, List<DimItem> > kv in byView)
            {
                IView view = null;
                foreach (IView candidate in views)
                {
                    string n = "";
                    try { n = candidate.Name; } catch (Exception) { }
                    if (n == kv.Key) { view = candidate; break; }
                }
                if (view == null)
                    continue;
                double[] mm = OutlineMm(view);
                if (mm == null)
                    continue;
                DimLayoutEngine.Plan(kv.Value, mm, options);
            }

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

        private static string SafeName(IDisplayDimension dd)
        {
            try { return dd.GetNameForSelection(); }
            catch (Exception) { return "DIM"; }
        }

        private static string TextOf(IDisplayDimension dd)
        {
            string prefix = "";
            string suffix = "";
            string above = "";
            string below = "";
            try { prefix = dd.GetText((int)swDimensionTextParts_e.swDimensionTextPrefix) ?? ""; }
            catch (Exception) { }
            try { suffix = dd.GetText((int)swDimensionTextParts_e.swDimensionTextSuffix) ?? ""; }
            catch (Exception) { }
            try { above = dd.GetText((int)swDimensionTextParts_e.swDimensionTextCalloutAbove) ?? ""; }
            catch (Exception) { }
            try { below = dd.GetText((int)swDimensionTextParts_e.swDimensionTextCalloutBelow) ?? ""; }
            catch (Exception) { }
            string text = prefix + above + below + suffix;
            return text.Trim();
        }

        private static string CurrentSheet(ModelDoc2 doc)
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

        private static bool Move(DimItem item, bool undo)
        {
            try
            {
                if (item.OldOffsetText) item.DisplayDimension.OffsetText = false;
                bool ok = item.Annotation.SetPosition2((undo ? item.OldX : item.NewX) / 1000.0,
                    (undo ? item.OldY : item.NewY) / 1000.0, item.OldZ);
                if (!ok) item.Reason = undo ? "撤销失败" : "定位失败";
                return ok;
            }
            catch (Exception ex)
            {
                item.Reason = (undo ? "撤销失败：" : "定位失败：") + ex.Message;
                return false;
            }
            finally
            {
                if (item.OldOffsetText)
                {
                    try { item.DisplayDimension.OffsetText = true; }
                    catch (Exception ex) { item.Reason += " 文字偏移恢复失败：" + ex.Message; }
                }
            }
        }

        public int Apply(LayoutReport report)
        {
            Validate(report);
            if (report != _lastReport || report.Applied)
                throw new InvalidOperationException("请重新分析后再应用。");
            report.Applied = true;
            foreach (DimItem item in report.Items)
            {
                if (!item.Moved || item.Skipped || item.Annotation == null) continue;
                if (Move(item, false)) report.UndoItems.Add(item);
                else item.Skipped = true;
            }
            return report.UndoItems.Count;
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
