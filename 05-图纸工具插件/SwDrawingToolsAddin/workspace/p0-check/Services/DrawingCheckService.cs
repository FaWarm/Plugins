using System;
using System.Collections.Generic;
using System.Globalization;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 标注检查：扫描当前工程图的所有视图与标注，执行可由 COM 读取的自动检查项，
    /// 其余需设计意图判断的检查项列入人工复核清单。仅读取，不修改图纸。
    /// 检查项 ID 与"尺寸标注规则与检查规范.md"第二部分对应。
    /// </summary>
    public sealed class DrawingCheckService
    {
        private readonly ISldWorks _sw;

        public DrawingCheckService(ISldWorks sw)
        {
            if (sw == null) throw new ArgumentNullException("sw");
            _sw = sw;
        }

        private ModelDoc2 RequireDrawing(out string error)
        {
            error = "";
            ModelDoc2 doc = _sw.ActiveDoc as ModelDoc2;
            if (doc == null) { error = "没有活动的 SolidWorks 文档。"; return null; }
            if (doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
            { error = "当前文档不是工程图，标注检查仅支持 SLDDRW。"; return null; }
            return doc;
        }

        private static double[] OutlineMm(IView view)
        {
            object rawObj = view.GetOutline();
            double[] raw = rawObj as double[];
            if (raw == null)
            {
                object[] objArr = rawObj as object[];
                if (objArr == null || objArr.Length < 4) return null;
                raw = new double[objArr.Length];
                for (int i = 0; i < objArr.Length; i++)
                    raw[i] = Convert.ToDouble(objArr[i], CultureInfo.InvariantCulture);
            }
            if (raw.Length < 4) return null;
            var mm = new double[4];
            mm[0] = raw[0] * 1000.0;
            mm[1] = raw[1] * 1000.0;
            if (raw.Length >= 6) { mm[2] = raw[3] * 1000.0; mm[3] = raw[4] * 1000.0; }
            else { mm[2] = raw[2] * 1000.0; mm[3] = raw[3] * 1000.0; }
            return mm;
        }

        private static string TextOf(IDisplayDimension dd)
        {
            string prefix = "", suffix = "", above = "", below = "";
            try { prefix = dd.GetText((int)swDimensionTextParts_e.swDimensionTextPrefix) ?? ""; } catch (Exception) { }
            try { suffix = dd.GetText((int)swDimensionTextParts_e.swDimensionTextSuffix) ?? ""; } catch (Exception) { }
            try { above = dd.GetText((int)swDimensionTextParts_e.swDimensionTextCalloutAbove) ?? ""; } catch (Exception) { }
            try { below = dd.GetText((int)swDimensionTextParts_e.swDimensionTextCalloutBelow) ?? ""; } catch (Exception) { }
            string text = prefix + above + below + suffix;
            // 注意：SolidWorks 2022 下线性尺寸主值无法通过 GetText 读出，
            // 属性文字为空时按保守宽度估算文字框（与 DimLayoutEngine 一致）。
            return (text ?? "").Trim();
        }

        private sealed class ScanItem
        {
            public DimItem Dim;
            public string Layer;
            public int AnnType;
            public bool HasText;
        }

        public CheckReport Scan(CheckOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null) throw new InvalidOperationException(error);

            DrawingDoc dd = doc as DrawingDoc;
            if (dd == null) throw new InvalidOperationException("无法读取工程图视图。");

            var report = new CheckReport();
            report.Document = doc.GetPathName();

            var items = new List<ScanItem>();
            var layerIssues = new List<CheckIssue>();
            double textH = Math.Max(1, options.TextHeightMm);

            IView view = dd.IGetFirstView();
            int guard = 0;
            while (view != null && guard < 500)
            {
                string viewName = "";
                try { viewName = view.Name; } catch (Exception) { viewName = "视图" + guard.ToString(CultureInfo.InvariantCulture); }
                double[] outline = null;
                try { outline = OutlineMm(view); } catch (Exception) { }

                // 尺寸标注（含文字，参与 D01/C01/A05/C05）。
                object dimsObj = null;
                try { dimsObj = view.GetDisplayDimensions(); } catch (Exception) { }
                object[] dims = dimsObj as object[];
                if (dims != null)
                {
                    foreach (object dimObj in dims)
                    {
                        IDisplayDimension dim = dimObj as IDisplayDimension;
                        if (dim == null) continue;
                        IAnnotation ann = dim.GetAnnotation() as IAnnotation;
                        if (ann == null) continue;
                        double[] pos = ann.GetPosition() as double[];
                        if (pos == null || pos.Length < 2) continue;

                        string text = TextOf(dim);
                        var item = new DimItem();
                        item.ViewName = viewName;
                        try { item.Name = ann.GetName(); } catch (Exception) { item.Name = "DIM"; }
                        item.Text = text;
                        item.OldX = pos[0] * 1000.0;
                        item.OldY = pos[1] * 1000.0;
                        item.WidthM = DimLayoutEngine.EstimateWidth(text, textH);
                        item.Side = CheckRules.Side(item, outline);
                        try { item.TypeCode = dim.Type2; } catch (Exception) { item.TypeCode = 0; }
                        item.TypeName = Enum.GetName(typeof(swDimensionType_e), item.TypeCode) ?? item.TypeCode.ToString();

                        var scan = new ScanItem { Dim = item, HasText = text.Length > 0 };
                        try { scan.Layer = ann.Layer ?? ""; } catch (Exception) { scan.Layer = ""; }
                        try { scan.AnnType = ann.GetType(); } catch (Exception) { scan.AnnType = -1; }
                        items.Add(scan);
                    }
                }

                // 图层检查（B10/E01/E02）：基于 IAnnotation.Layer。
                object annsObj = null;
                try { annsObj = view.GetAnnotations(); } catch (Exception) { }
                object[] anns = annsObj as object[];
                if (anns != null && options.CheckLayers)
                {
                    foreach (object annObj in anns)
                    {
                        IAnnotation ann = annObj as IAnnotation;
                        if (ann == null) continue;
                        int type = -1;
                        string layer = "";
                        try { type = ann.GetType(); } catch (Exception) { }
                        try { layer = ann.Layer ?? ""; } catch (Exception) { }
                        string target = DrawingLayerService.TypeSummary(type);
                        if (target == "(unmapped)") continue;
                        if (string.IsNullOrEmpty(layer) || layer == "0")
                        {
                            layerIssues.Add(new CheckIssue
                            {
                                Id = "E01",
                                Level = "W",
                                Category = "CAD 制图专项",
                                Title = "标注未归入国标图层",
                                ViewName = viewName,
                                ObjectName = TypeName(type),
                                Detail = "标注位于默认图层（" + (string.IsNullOrEmpty(layer) ? "空" : layer) +
                                         "），按 GB/T 14665-2012 应归入 " + target + "。",
                                Suggestion = "导出时插件会自动分层；如需源图纸同步，可在 CAD 端按图层映射处理。"
                            });
                        }
                    }
                }

                try { view = view.IGetNextView(); } catch (Exception) { view = null; }
                guard++;
            }

            report.ScannedViews = guard;
            report.ScannedAnnotations = items.Count;

            // D01 文字框重叠（W）。对所有尺寸生效：文字读不到时按保守宽度估算。
            for (int i = 0; i < items.Count; i++)
            {
                for (int j = i + 1; j < items.Count; j++)
                {
                    if (items[i].Dim.ViewName != items[j].Dim.ViewName) continue;
                    double ratio = CheckRules.OverlapRatio(items[i].Dim, items[j].Dim, textH);
                    if (ratio >= options.OverlapRatio)
                    {
                        report.Issues.Add(new CheckIssue
                        {
                            Id = "D01",
                            Level = "W",
                            Category = "清晰性/冲突",
                            Title = "尺寸文字框重叠",
                            ViewName = items[i].Dim.ViewName,
                            ObjectName = items[i].Dim.Name + " / " + items[j].Dim.Name,
                            Detail = "两个尺寸文字框重叠约 " + (ratio * 100).ToString("0", CultureInfo.InvariantCulture) +
                                     "%，可能造成数字难以辨认。",
                            Suggestion = "在“尺寸布局”页分析并应用自动布局，或手工移动其中一个尺寸。"
                        });
                    }
                    else if (options.CheckDuplicates && CheckRules.IsDuplicate(items[i].Dim, items[j].Dim, 2.0))
                    {
                        report.Issues.Add(new CheckIssue
                        {
                            Id = "C01",
                            Level = "W",
                            Category = "正确性/合理性",
                            Title = "重复标注",
                            ViewName = items[i].Dim.ViewName,
                            ObjectName = items[i].Dim.Name + " / " + items[j].Dim.Name,
                            Detail = "两个尺寸文字相同且位置几乎一致（" + items[i].Dim.Text + "）。",
                            Suggestion = "同一尺寸一般只标注一次，请删除其中一个。"
                        });
                    }
                }
            }

            // A05 单位 / C05 参考尺寸。
            foreach (ScanItem item in items)
            {
                if (!item.HasText) continue;
                string unitIssue = CheckRules.UnitIssue(item.Dim.Text);
                if (unitIssue != null)
                {
                    report.Issues.Add(new CheckIssue
                    {
                        Id = "A05",
                        Level = "W",
                        Category = "完整性",
                        Title = "单位标注不当",
                        ViewName = item.Dim.ViewName,
                        ObjectName = item.Dim.Name,
                        Detail = unitIssue,
                        Suggestion = "以 mm 为单位时删除单位代号；其他单位保留并确认。"
                    });
                }
                string t = item.Dim.Text;
                if (t.StartsWith("(", StringComparison.Ordinal) && t.EndsWith(")", StringComparison.Ordinal))
                {
                    report.Issues.Add(new CheckIssue
                    {
                        Id = "C05",
                        Level = "I",
                        Category = "正确性/合理性",
                        Title = "参考尺寸",
                        ViewName = item.Dim.ViewName,
                        ObjectName = item.Dim.Name,
                        Detail = "带括号尺寸为参考尺寸（" + t + "）。",
                        Suggestion = "确认其不作为加工依据、不参与尺寸链封闭。"
                    });
                }
            }

            report.Issues.AddRange(layerIssues);

            // 人工复核项：COM 无法可靠读取，需按规则文档逐项人工判断。
            report.ManualReview.Add("A01 尺寸四要素齐全（界线/线/终端/数字）——图形元素需人工确认");
            report.ManualReview.Add("A02 尺寸界线引出正确且超出约 2 mm ——人工确认");
            report.ManualReview.Add("A03 尺寸线单独画出、未与其他图线重合 ——人工确认");
            report.ManualReview.Add("A04 终端形式正确（圆/圆弧/角度用箭头）——人工确认");
            report.ManualReview.Add("B01/B02/B03 尺寸线平行于标注线段、过圆心、角度为圆弧 ——人工确认");
            report.ManualReview.Add("B04/B05/B06 数字方向、角度水平、数字未被图线穿越 ——人工确认");
            report.ManualReview.Add("B07/B08/B09 字高与图幅匹配、字体正体、终端一致 ——人工确认");
            report.ManualReview.Add("C02/C03/C04 标注于最清晰视图、完工尺寸、数值与几何一致 ——人工确认");
            report.ManualReview.Add("C06~C11 封闭尺寸链、功能尺寸直接注出、基准唯一与联系尺寸、加工面分开、标注形式 ——需设计意图判断");
            report.ManualReview.Add("D02/D03/D04 尺寸线交叉、间距、界线垂直 ——人工确认（间距推荐值非国标强制）");
            report.ManualReview.Add("D05/D06 文字与图线冲突、引出标注可读性 ——人工确认");
            report.ManualReview.Add("E03/E04 导出 DWG 字体可渲染、线宽组一致 ——导出后按映射说明校验");

            report.Recount();
            return report;
        }

        private static string TypeName(int type)
        {
            return DrawingLayerService.TypeSummary(type);
        }

        /// <summary>将检查结果保存为文本报告，返回路径。</summary>
        public string SaveReport(CheckReport report)
        {
            if (report == null) throw new ArgumentNullException("report");
            ToolConfig.EnsureDirectories();
            string dir = System.IO.Path.Combine(ToolConfig.WorkspaceDir, "checks");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, "check-" + ToolConfig.Timestamp() + ".txt");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("图纸标注检查报告");
            sb.AppendLine("文档：" + report.Document);
            sb.AppendLine("时间：" + report.CreatedAt);
            sb.AppendLine("视图数：" + report.ScannedViews.ToString(CultureInfo.InvariantCulture) +
                          "，标注数：" + report.ScannedAnnotations.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("错误 E：" + report.ErrorCount.ToString(CultureInfo.InvariantCulture) +
                          "，警告 W：" + report.WarningCount.ToString(CultureInfo.InvariantCulture) +
                          "，提示 I：" + report.InfoCount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine();
            sb.AppendLine("== 自动检查项 ==");
            if (report.Issues.Count == 0)
                sb.AppendLine("（无）");
            foreach (CheckIssue issue in report.Issues)
            {
                sb.AppendLine("[" + issue.Level + "] " + issue.Id + " " + issue.Title +
                              " | " + issue.ViewName + " | " + issue.ObjectName);
                sb.AppendLine("  " + issue.Detail);
                sb.AppendLine("  建议：" + issue.Suggestion);
            }
            sb.AppendLine();
            sb.AppendLine("== 需人工复核项 ==");
            foreach (string line in report.ManualReview)
                sb.AppendLine("- " + line);
            System.IO.File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8);
            return path;
        }
    }
}
