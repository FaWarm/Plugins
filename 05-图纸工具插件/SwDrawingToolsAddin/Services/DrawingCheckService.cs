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
            ProjectionSession.RememberSw(sw);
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

        public void Locate(CheckReport report, CheckIssue issue)
        {
            if (report == null || issue == null || !report.Issues.Contains(issue) ||
                !ReferenceEquals(_sw.ActiveDoc, report.Source) ||
                report.SheetName != DimLayoutService.CurrentSheet(report.Source))
                throw new InvalidOperationException("请回到原图纸页重新检查。");
            DimLayoutService.Highlight(report.Source, issue.FocusBox, issue.Targets);
        }

        /// <summary>D05 定位目标：文字所属标注 + 冲突图线所属标注（去重，不含无关对象）。</summary>
        private static IAnnotation[] TargetsFor(DimItem text, List<DimItem> owners)
        {
            var targets = new List<IAnnotation> { text.Annotation };
            if (owners != null)
                foreach (DimItem owner in owners)
                    if (owner != null && owner.Annotation != null &&
                        !targets.Exists(t => ReferenceEquals(t, owner.Annotation)))
                        targets.Add(owner.Annotation);
            return targets.ToArray();
        }

        private sealed class ScanItem
        {
            public DimItem Dim;
            public CheckRules.Axis? Axis;
            public string Layer;
            public int AnnType;
            public bool HasText;
            public TextGeometry Geometry;
            public List<Segment2D> PrimaryLines;
        }

        private static bool Visible(IAnnotation ann)
        {
            try { return ann != null && ann.Visible == (int)swAnnotationVisibilityState_e.swAnnotationVisible; }
            catch (System.Runtime.InteropServices.COMException) { return false; }
        }

        private static CheckRules.Axis? ReadAxis(DimItem item)
        {
            if (item.TypeName != "swLinearDimension") return null;
            try
            {
                var display = item.Annotation.IGetDisplayData();
                if (display == null) return null;
                int count = display.GetLineCount();
                CheckRules.Axis? found = null;
                for (int i = 0; i < count; i++)
                {
                    var d = display.GetLineAtIndex3(i) as double[];
                    if (d == null || d.Length != 10) continue;
                    double x = d[4]*1000, y = d[5]*1000, u = d[7]*1000, v = d[8]*1000;
                    CheckRules.Axis axis;
                    if (Math.Abs(y-v) < .001 && Math.Abs(y-item.OldY) < .05)
                        axis = new CheckRules.Axis(false, y, x, u);
                    else if (Math.Abs(x-u) < .001 && Math.Abs(x-item.OldX) < .05)
                        axis = new CheckRules.Axis(true, x, y, v);
                    else continue;
                    double anchor = axis.Vertical ? item.OldY : item.OldX;
                    if (axis.End-axis.Start < .1 || anchor < axis.Start-.05 || anchor > axis.End+.05) continue;
                    if (found.HasValue) return null;
                    found = axis;
                }
                return found;
            }
            catch (System.Runtime.InteropServices.COMException) { return null; }
        }

        /// <summary>P1-B：用实际显示几何判定斜向/断开尺寸线与圆弧；端点接触不报交叉。</summary>
        private static void CheckGeometryPair(ScanItem a, ScanItem b, CheckOptions options, CheckReport report)
        {
            bool crossed = false;
            double minGap = double.PositiveInfinity;
            report.PrecisePairCount++;

            if (options.Crossings)
            {
                foreach (Segment2D sa in a.PrimaryLines)
                    foreach (Segment2D sb in b.PrimaryLines)
                        if (sa.ProperIntersects(sb, .02)) crossed = true;

                foreach (Arc2D arc in a.Geometry.Arcs)
                {
                    foreach (Segment2D seg in arc.Segments(16))
                        foreach (Segment2D sb in b.PrimaryLines)
                            if (seg.ProperIntersects(sb, .02)) crossed = true;
                }
                foreach (Arc2D arc in b.Geometry.Arcs)
                {
                    foreach (Segment2D seg in arc.Segments(16))
                        foreach (Segment2D sa in a.PrimaryLines)
                            if (seg.ProperIntersects(sa, .02)) crossed = true;
                }
            }

            if (options.Spacing)
            {
                foreach (Segment2D sa in a.PrimaryLines)
                    foreach (Segment2D sb in b.PrimaryLines)
                    {
                        double? gap = sa.ParallelGap(sb);
                        if (!gap.HasValue) continue;
                        double g = gap.Value;
                        if (g > .05 && g + .001 < options.MinLineGapMm && g < minGap) minGap = g;
                    }
            }

            if (crossed)
                report.Issues.Add(Geometry(a.Dim, b.Dim, "D02", "疑似尺寸线交叉",
                    "实际显示几何在各自线段内部相交；端点相接不计。"));
            if (minGap < double.PositiveInfinity)
                report.Issues.Add(Geometry(a.Dim, b.Dim, "D03", "平行尺寸线间距偏小",
                    "实际显示几何间距 " + minGap.ToString("0.###", CultureInfo.InvariantCulture) +
                    " mm，低于设定参考值 " + options.MinLineGapMm + " mm。"));
        }

        private static CheckIssue Geometry(DimItem item, DimItem other, string id, string title, string detail)
        {
            return new CheckIssue {
                Id = id, Level = id == "D03" ? "I" : "W", Category = "布局复核", Title = title,
                ViewName = item.ViewName, ObjectName = item.Name + (other == null ? "" : " / " + other.Name),
                Targets = other == null ? new[] { item.Annotation } : new[] { item.Annotation, other.Annotation },
                Detail = detail, Suggestion = "点击定位问题，核对实际图面后再调整。"
            };
        }

        public CheckReport Scan(CheckOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            using (ProjectionSession.Enter(_sw, _sw.ActiveDoc as ModelDoc2))
                return ScanCore(options);
        }

        private CheckReport ScanCore(CheckOptions options)
        {
            string error;
            ModelDoc2 doc = RequireDrawing(out error);
            if (doc == null) throw new InvalidOperationException(error);

            DrawingDoc dd = doc as DrawingDoc;
            if (dd == null) throw new InvalidOperationException("无法读取工程图视图。");

            var report = new CheckReport();
            report.Document = doc.GetPathName();
            report.Source = doc;
            report.SheetName = DimLayoutService.CurrentSheet(doc);

            double width = 0, height = 0;
            if (options.Bounds)
            {
                ((ISheet)dd.GetCurrentSheet()).GetSize(ref width, ref height);
                width *= 1000; height *= 1000;
                if (!(options.Inset >= 0 && 2*options.Inset < Math.Min(width,height)))
                    throw new ArgumentException("图纸留边过大或纸张尺寸不可用。");
            }
            var items = new List<ScanItem>();
            var layerIssues = new List<CheckIssue>();
            double textH = Math.Max(1, options.TextHeightMm);

            IView view = dd.IGetFirstView();
            int guard = 0;
            int hiddenViews = 0;
            while (view != null && guard < 500)
            {
                string viewName = "";
                try { viewName = view.Name; } catch (Exception) { viewName = "视图" + guard.ToString(CultureInfo.InvariantCulture); }
                // 隐藏视图不显示、不打印：其标注与图线不参与任何检查，避免对隐藏视图误报压线/重叠等。
                bool viewVisible = true;
                try { viewVisible = view.GetVisible(); } catch (Exception) { }
                if (!viewVisible)
                {
                    hiddenViews++;
                    try { view = view.IGetNextView(); } catch (Exception) { view = null; }
                    guard++;
                    continue;
                }
                double[] outline = null;
                try { outline = DrawingDimensionReader.OutlineMm(view); } catch (Exception) { }

                // 尺寸标注（含文字，参与 D01/C01/A05/C05）。
                object dimsObj = null;
                try { dimsObj = view.GetDisplayDimensions(); } catch (Exception) { }
                var space = new LayoutSpace();
                if (options.Projection && dimsObj is object[] && ((object[])dimsObj).Length > 0)
                {
                    DimLayoutService.ReadProjection(view, space);
                    if (space.SegmentCount == 0) report.MissingViews++;
                }
                foreach (DimItem item in DrawingDimensionReader.Read(dimsObj as object[], viewName, textH, false))
                {
                    if (!Visible(item.Annotation)) { report.HiddenCount++; continue; }
                    item.Side = CheckRules.Side(item, outline);
                    TextGeometry geometry = TextGeometryReader.Read(item.DisplayDimension, item, textH, item.Side);
                    item.Geometry = geometry;
                    if (geometry.HasActualData) report.ActualTextCount += geometry.Texts.Count;
                    else report.EstimatedTextCount++;
                    report.ActualLineCount += geometry.Lines.Count;
                    report.ActualArcCount += geometry.Arcs.Count;
                    var scan = new ScanItem {
                        Dim = item, HasText = item.Text.Length > 0, Geometry = geometry,
                        PrimaryLines = TextGeometryReader.PrimaryLines(geometry, item)
                    };
                    try { scan.Layer = item.Annotation.Layer ?? ""; } catch (Exception) { scan.Layer = ""; }
                    try { scan.AnnType = item.Annotation.GetType(); } catch (Exception) { scan.AnnType = -1; }
                    if (options.Crossings || options.Spacing) scan.Axis = ReadAxis(item);
                    if (scan.Axis.HasValue) report.AxisCount++;
                    double w = CheckRules.HalfW(item, item.Side, textH), h = CheckRules.HalfH(item, item.Side, textH);
                    double x = item.OldX, y = item.OldY, margin = options.Inset;
                    // D05 文字压线在收集完全部标注的实际图线后统一判定（需与同视图其他标注的尺寸线/界线/引线比对）。
                    double[] bounds = geometry.HasActualData ? geometry.Bounds() : null;
                    if (bounds == null) bounds = new[] { x-w, y-h, x+w, y+h };
                    if (options.Bounds && (bounds[0] < margin || bounds[1] < margin ||
                                           bounds[2] > width-margin || bounds[3] > height-margin))
                        report.Issues.Add(Geometry(item,null,"D07","疑似超出纸张可用区",
                            (geometry.HasActualData ? "实际文字范围" : "估算文字框") +
                            "越过纸张边界或进入留边区，留边 " + margin + " mm。"));
                    items.Add(scan);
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
                        if (!Visible(ann)) continue;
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
                                Targets = new[] { ann },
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

            report.ScannedViews = guard - hiddenViews;
            report.ScannedAnnotations = items.Count + report.HiddenCount;

            // D05 文字压线：只与实际显示的标注图线（尺寸线/尺寸界线/引线/符号框线）比对。
            // 说明：视图投影多段线包含被遮挡/隐藏边（分离工程图无法枚举可见实体），纳入会把不可见图线误报为压线，
            // 故投影线仅用于 P1-A/P1-B 视图几何统计与 D02/D03，不再作为压线判据。
            if (options.Projection)
            {
                var sheetLines = new List<SheetLine>();
                foreach (ScanItem scan in items)
                {
                    foreach (Segment2D seg in LayoutSpace.AnnotationSegments(scan.Geometry))
                        sheetLines.Add(new SheetLine { Segment = seg, Owner = scan.Dim });
                }
                foreach (ScanItem scan in items)
                {
                    var hitRects = new List<TextRect>();
                    var hitSegs = new List<Segment2D>();
                    var owners = new List<DimItem>();
                    bool fallbackHit = false;
                    if (scan.Geometry.HasActualData)
                    {
                        foreach (TextRect rect in scan.Geometry.Texts)
                            foreach (SheetLine line in sheetLines)
                            {
                                if (ReferenceEquals(line.Owner, scan.Dim)) continue; // 自身尺寸线在文字框基线边，属标准排布
                                if (!TextLineRules.Crosses(rect, line.Segment)) continue;
                                hitRects.Add(rect);
                                hitSegs.Add(line.Segment);
                                if (line.Owner != null && !owners.Contains(line.Owner)) owners.Add(line.Owner);
                            }
                    }
                    else
                    {
                        // 无实际文字框时按估算框与标注图线判定。
                        double w = CheckRules.HalfW(scan.Dim, scan.Dim.Side, textH), h = CheckRules.HalfH(scan.Dim, scan.Dim.Side, textH);
                        var probe = new TextRect(scan.Dim.OldX, scan.Dim.OldY, 0, 2 * w, 2 * h, false);
                        foreach (SheetLine line in sheetLines)
                        {
                            if (ReferenceEquals(line.Owner, scan.Dim)) continue;
                            if (!TextLineRules.Crosses(probe, line.Segment)) continue;
                            hitRects.Add(probe); hitSegs.Add(line.Segment);
                            if (line.Owner != null && !owners.Contains(line.Owner)) owners.Add(line.Owner);
                        }
                        fallbackHit = hitRects.Count > 0;
                    }
                    if (hitRects.Count == 0) continue;
                    double[] focus = null;
                    foreach (TextRect rect in hitRects)
                        foreach (Segment2D seg in hitSegs)
                            focus = SheetLineRules.UnionBox(focus, SheetLineRules.FocusBox(rect, seg, 2.0));
                    string ownerText = owners.Count == 0 ? "" :
                        "；冲突线属于：" + string.Join("、", owners.ConvertAll(o => o.Name).ToArray()) + " 的尺寸线/尺寸界线/引线";
                    report.Issues.Add(new CheckIssue
                    {
                        Targets = TargetsFor(scan.Dim, owners),
                        FocusBox = focus,
                        Id = "D05",
                        Level = "W",
                        Category = "清晰性/冲突",
                        Title = "疑似文字压线",
                        ViewName = scan.Dim.ViewName,
                        ObjectName = scan.Dim.Name + ownerText,
                        Detail = (scan.Geometry.HasActualData
                            ? "实际字形范围（含旋转/多行/上下偏差，已按显示文字收紧框宽并扣除上下行距）"
                            : "估算文字框中心区域") + "被标注图线（尺寸线/尺寸界线/引线）穿过" +
                            (fallbackHit ? "。" : "，位于文字框内部" + ownerText + "。"),
                        Suggestion = "尺寸数字不可被任何图线通过（GB/T 4458.4）；点击定位只选中该文字与冲突线，在“尺寸布局”页分析并应用自动布局或手工调整。"
                    });
                }
            }

            // D01 文字框重叠（W）。实际几何按墨迹框口径（扣除框边行距），估算框沿用可配置比例。
            for (int i = 0; i < items.Count; i++)
            {
                for (int j = i + 1; j < items.Count; j++)
                {
                    if (items[i].Dim.ViewName != items[j].Dim.ViewName) continue;
                    bool precisePair = items[i].Geometry.HasActualData && items[j].Geometry.HasActualData;
                    if (precisePair && (options.Crossings || options.Spacing))
                    {
                        CheckGeometryPair(items[i], items[j], options, report);
                    }
                    else if (items[i].Axis.HasValue && items[j].Axis.HasValue)
                    {
                        var a = items[i].Axis.Value;
                        var b = items[j].Axis.Value;
                        if (options.Crossings && a.Crosses(b))
                            report.Issues.Add(Geometry(items[i].Dim,items[j].Dim,"D02","疑似尺寸线交叉","两条尺寸线在各自线段内部相交。"));
                        if (options.Spacing && a.TooClose(b, options.MinLineGapMm))
                            report.Issues.Add(Geometry(items[i].Dim,items[j].Dim,"D03","平行尺寸线间距偏小",
                                "实测 " + Math.Abs(a.Fixed-b.Fixed).ToString("0.###") + " mm，低于设定参考值 " + options.MinLineGapMm + " mm。"));
                    }
                    double ratio = precisePair
                        ? items[i].Geometry.InkOverlapRatio(items[j].Geometry)
                        : CheckRules.OverlapRatio(items[i].Dim, items[j].Dim, textH);
                    double threshold = precisePair ? options.PreciseOverlapRatio : options.OverlapRatio;
                    if (ratio >= threshold)
                    {
                        report.Issues.Add(new CheckIssue
                        {
                            Targets = new[] { items[i].Dim.Annotation, items[j].Dim.Annotation },
                            FocusBox = precisePair ? SheetLineRules.FocusBoxOfRects(
                                items[i].Geometry.Texts, items[j].Geometry.Texts, 2.0) : null,
                            Id = "D01",
                            Level = "W",
                            Category = "清晰性/冲突",
                            Title = "尺寸文字框重叠",
                            ViewName = items[i].Dim.ViewName,
                            ObjectName = items[i].Dim.Name + " / " + items[j].Dim.Name,
                            Detail = "两个" + (precisePair ? "实际文字范围（墨迹框）" : "估算文字框") + "重叠约 " +
                                     (ratio * 100).ToString("0", CultureInfo.InvariantCulture) +
                                     "%，可能造成数字难以辨认。",
                            Suggestion = "在“尺寸布局”页分析并应用自动布局，或手工移动其中一个尺寸。"
                        });
                    }
                    if (options.CheckDuplicates && CheckRules.IsSuspectedDuplicate(items[i].Dim, items[j].Dim))
                    {
                        report.Issues.Add(new CheckIssue
                        {
                            Targets = new[] { items[i].Dim.Annotation, items[j].Dim.Annotation },
                            Id = "C01",
                            Level = "W",
                            Category = "正确性/合理性",
                            Title = "疑似重复标注",
                            ViewName = items[i].Dim.ViewName,
                            ObjectName = items[i].Dim.Name + " / " + items[j].Dim.Name,
                            Detail = "标注内容相同，且显示几何或标注位置相符（" + items[i].Dim.Text + "）。",
                            Suggestion = "确认指向同一测量对象后，保留靠近轮廓且清楚的一处标注。"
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
                        Targets = new[] { item.Dim.Annotation },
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
                        Targets = new[] { item.Dim.Annotation },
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

            report.ManualReview.Add("P1-B：文字框优先取实际显示范围（旋转/多行/上下偏差）；交叉与间距按实际线段/圆弧判定，端点接触不报。");
            report.ManualReview.Add("断开线按实际分段判定；复杂组合标注、标题栏与明细表仍需人工复核。");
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
            sb.AppendLine("隐藏或状态未知 " + report.HiddenCount + "，识别直线尺寸 " + report.AxisCount + "，投影线缺失视图 " + report.MissingViews);
            sb.AppendLine("P1-B 精度：实际文字块 " + report.ActualTextCount + "，回退估算 " + report.EstimatedTextCount +
                          "，实际线段 " + report.ActualLineCount + "，实际圆弧 " + report.ActualArcCount +
                          "，精确配对 " + report.PrecisePairCount);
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
