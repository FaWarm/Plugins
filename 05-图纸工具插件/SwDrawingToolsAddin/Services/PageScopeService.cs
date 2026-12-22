using System;
using System.Collections.Generic;
using System.Globalization;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// P1-D：页范围扫描与逐页比例读取。所有操作结束后恢复原活动页。
    /// </summary>
    public sealed class PageScopeService
    {
        private readonly SolidWorks.Interop.sldworks.ISldWorks _sw;
        private readonly DimLayoutService _layout;

        public PageScopeService(SolidWorks.Interop.sldworks.ISldWorks sw, DimLayoutService layout)
        {
            if (sw == null) throw new ArgumentNullException("sw");
            _sw = sw;
            _layout = layout;
            ProjectionSession.RememberSw(sw);
        }

        private ModelDoc2 RequireDrawing(out DrawingDoc dd)
        {
            dd = null;
            ModelDoc2 doc = _sw.ActiveDoc as ModelDoc2;
            if (doc == null || doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                throw new InvalidOperationException("当前文档不是工程图。");
            dd = (DrawingDoc)doc;
            return doc;
        }

        public static List<IView> SheetViews(ISheet sheet)
        {
            var result = new List<IView>();
            object[] views = null;
            try { views = sheet.GetViews() as object[]; } catch (Exception) { }
            if (views == null) return result;
            foreach (object obj in views)
            {
                IView view = obj as IView;
                if (view == null) continue;
                int type = -1;
                try { type = view.Type; } catch (Exception) { }
                if (type == 1) continue; // 图纸页自身
                bool visible = true;
                try { visible = view.GetVisible(); } catch (Exception) { }
                if (!visible) continue; // 隐藏视图不显示，不纳入页面分析与布局
                result.Add(view);
            }
            return result;
        }

        private static List<string> SheetNames(DrawingDoc dd)
        {
            var result = new List<string>();
            object[] names = dd.GetSheetNames() as object[];
            if (names == null) return result;
            foreach (object o in names)
            {
                string s = Convert.ToString(o);
                if (!string.IsNullOrEmpty(s)) result.Add(s);
            }
            return result;
        }

        private static string Activate(DrawingDoc dd, string sheet)
        {
            if (string.IsNullOrEmpty(sheet)) return "";
            dd.ActivateSheet(sheet);
            return DimLayoutService.CurrentSheet((ModelDoc2)dd);
        }

        public PageReport Scan(PageScopeSpec spec)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            DrawingDoc dd;
            ModelDoc2 doc = RequireDrawing(out dd);
            string active = DimLayoutService.CurrentSheet(doc);
            var report = new PageReport {
                Document = doc.GetPathName(), ActiveSheet = active,
                Scope = spec.Scope, RestoredSheet = active
            };
            try
            {
                foreach (string name in SheetNames(dd))
                {
                    if (!spec.Includes(name, active)) continue;
                    Activate(dd, name);
                    ISheet sheet = dd.GetCurrentSheet() as ISheet;
                    if (sheet == null) { report.Warnings.Add(name + "：无法读取图纸页。"); continue; }
                    var info = ReadSheet(sheet, name);
                    report.Sheets.Add(info);
                }
            }
            finally
            {
                report.RestoredSheet = Activate(dd, active);
            }
            return report;
        }

        public List<LayoutReport> Analyze(PageScopeSpec spec, LayoutOptions options)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            using (ProjectionSession.Enter(_sw, _sw.ActiveDoc as ModelDoc2))
                return AnalyzeCore(spec, options);
        }

        private List<LayoutReport> AnalyzeCore(PageScopeSpec spec, LayoutOptions options)
        {
            DrawingDoc dd;
            ModelDoc2 doc = RequireDrawing(out dd);
            string active = DimLayoutService.CurrentSheet(doc);
            var result = new List<LayoutReport>();
            try
            {
                foreach (string name in SheetNames(dd))
                {
                    if (!spec.Includes(name, active)) continue;
                    Activate(dd, name);
                    ISheet sheet = dd.GetCurrentSheet() as ISheet;
                    if (sheet == null) continue;
                    var views = SheetViews(sheet);
                    if (views.Count == 0) continue;
                    LayoutReport layout = _layout.Analyze(options, views);
                    SheetPageInfo info = ReadSheet(sheet, name);
                    layout.SheetScale = info.SheetScale;
                    layout.DetailViewCount = info.DetailViews.Count;
                    result.Add(layout);
                }
            }
            finally
            {
                Activate(dd, active);
            }
            return result;
        }

        public int Apply(LayoutReport report)
        {
            return OnSheet(report, true);
        }

        public int Undo(LayoutReport report)
        {
            return OnSheet(report, false);
        }

        private int OnSheet(LayoutReport report, bool apply)
        {
            DrawingDoc dd;
            ModelDoc2 doc = RequireDrawing(out dd);
            string active = DimLayoutService.CurrentSheet(doc);
            try
            {
                if (DimLayoutService.CurrentSheet(doc) != report.SheetName)
                    Activate(dd, report.SheetName);
                return apply ? _layout.Apply(report) : _layout.Undo(report);
            }
            finally
            {
                Activate(dd, active);
            }
        }

        internal static SheetPageInfo ReadSheet(ISheet sheet, string name)
        {
            var info = new SheetPageInfo { Name = name };
            double w = 0, h = 0;
            try { sheet.GetSize(ref w, ref h); } catch (Exception) { }
            info.WidthMm = w * 1000;
            info.HeightMm = h * 1000;
            var scales = new List<double>();
            foreach (IView view in SheetViews(sheet))
            {
                double scale = -1;
                int type = -1, useSheet = 0;
                string vname = "";
                try { scale = view.ScaleDecimal; } catch (Exception) { }
                try { type = view.Type; } catch (Exception) { }
                try { useSheet = view.UseSheetScale; } catch (Exception) { }
                try { vname = view.Name; } catch (Exception) { }
                info.ViewCount++;
                if (scale > 0 && useSheet == 1) scales.Add(scale);
                bool detail = PageRules.IsDetail(type, vname, scale, 0);
                if (detail)
                    info.DetailViews.Add(new DetailViewInfo { Name = vname, Scale = scale, Type = type });
            }
            if (scales.Count == 0)
                foreach (IView view in SheetViews(sheet))
                {
                    double scale = -1;
                    try { scale = view.ScaleDecimal; } catch (Exception) { }
                    if (scale > 0) scales.Add(scale);
                }
            info.SheetScale = PageRules.ModeScale(scales);
            // 用已确定的页比例二次判定局部放大视图。
            foreach (DetailViewInfo d in new List<DetailViewInfo>(info.DetailViews))
                if (Math.Abs(d.Scale - info.SheetScale) < 1e-9)
                    info.DetailViews.Remove(d);
            return info;
        }
    }
}
