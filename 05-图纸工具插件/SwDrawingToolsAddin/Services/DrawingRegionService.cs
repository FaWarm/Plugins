using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// P1-A：只读识别纸张、图框、禁入区与视图范围。分类结果仅用于预览与检查范围选择；
    /// 不删除源图内容、不移动标注、不改变导出范围。
    /// </summary>
    public sealed class DrawingRegionService
    {
        private readonly ISldWorks _sw;

        public DrawingRegionService(ISldWorks sw)
        {
            if (sw == null) throw new ArgumentNullException("sw");
            _sw = sw;
            ProjectionSession.RememberSw(sw);
        }

        public RegionReport Scan(RegionOptions options)
        {
            using (ProjectionSession.Enter(_sw, _sw.ActiveDoc as ModelDoc2))
                return ScanCore(options);
        }

        private RegionReport ScanCore(RegionOptions options)
        {
            if (options == null) options = new RegionOptions();
            ModelDoc2 doc = _sw.ActiveDoc as ModelDoc2;
            if (doc == null) throw new InvalidOperationException("没有活动的 SolidWorks 文档。");
            if (doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                throw new InvalidOperationException("当前文档不是工程图。");
            DrawingDoc drawing = doc as DrawingDoc;
            if (drawing == null) throw new InvalidOperationException("无法读取工程图视图。");

            var report = new RegionReport {
                Document = doc.GetPathName(),
                SheetName = DimLayoutService.CurrentSheet(doc)
            };
            ISheet sheet = drawing.GetCurrentSheet() as ISheet;
            if (sheet == null) throw new InvalidOperationException("无法读取当前图纸页。");
            double w = 0, h = 0;
            sheet.GetSize(ref w, ref h);
            report.SheetWidth = w * 1000;
            report.SheetHeight = h * 1000;
            report.Paper = new RegionRect(0, 0, report.SheetWidth, report.SheetHeight);
            if (!report.Paper.Valid)
            {
                report.Warnings.Add("纸张尺寸无效，越界判定已暂停；其他视图信息仍可查看。");
                return report;
            }
            report.Frame = TemplateFrame(sheet, report.Paper, options, report);

            IView view = drawing.IGetFirstView();
            int guard = 0;
            while (view != null && guard < 500)
            {
                string name = "";
                try { name = view.Name; } catch (Exception) { name = "视图" + guard; }
                int type = -1;
                try { type = view.Type; } catch (Exception) { }
                // 图纸页自身（swDrawingViewType=1）不是几何视图，不参与分类。
                if (type == 1)
                {
                    ReadTables(view, report);
                    try { view = view.IGetNextView(); } catch (Exception) { view = null; }
                    guard++;
                    continue;
                }
                var region = new ViewRegion {
                    Name = name, ViewType = type,
                    ViewTypeName = ViewTypeName(type)
                };
                double[] outline = null;
                try { outline = DrawingDimensionReader.OutlineMm(view); } catch (Exception) { }
                if (outline != null && outline.Length >= 4)
                {
                    region.Body = new RegionRect(outline[0], outline[1], outline[2], outline[3]);
                    if (!region.Body.Valid) region.Body = new RegionRect(0, 0, 0, 0);
                }

                object dimsObj = null;
                try { dimsObj = view.GetDisplayDimensions(); } catch (Exception) { }
                object[] dims = dimsObj as object[];
                var items = DrawingDimensionReader.Read(dims, name, 3.5, false);
                foreach (DimItem item in items)
                {
                    if (!Visibility(view, item)) continue;
                    region.DimensionCount++;
                    item.Side = CheckRules.Side(item, OutlineOrNull(region.Body));
                    var geometry = TextGeometryReader.Read(item.DisplayDimension, item, 3.5, item.Side);
                    double[] bounds = geometry.HasActualData ? geometry.Bounds() : null;
                    if (bounds == null)
                    {
                        double hw = CheckRules.HalfW(item, item.Side, 3.5);
                        double hh = CheckRules.HalfH(item, item.Side, 3.5);
                        bounds = new[] { item.OldX-hw, item.OldY-hh, item.OldX+hw, item.OldY+hh };
                    }
                    region.Markups.Union(new RegionRect(bounds[0], bounds[1], bounds[2], bounds[3]));
                    double m = Math.Max(0, options.Inset);
                    if (bounds[0] < m || bounds[1] < m ||
                        bounds[2] > report.SheetWidth - m || bounds[3] > report.SheetHeight - m)
                    {
                        region.OutsideObjects.Add(item.Name);
                        region.OutsideCount++;
                        region.D07Count++;
                    }
                }
                region.Combined = region.Body.Clone();
                region.Combined.Union(region.Markups);
                LayoutSpace probe = null;
                try
                {
                    probe = new LayoutSpace();
                    DimLayoutService.ReadProjection(view, probe);
                    region.ProjectionMissing = probe.SegmentCount == 0;
                }
                catch (Exception) { region.ProjectionMissing = true; }
                Classify(region, report, options);
                report.Views.Add(region);
                report.TotalDimensions += region.DimensionCount;
                report.TotalOutside += region.OutsideCount;
                report.TotalD07 += region.D07Count;
                ReadTables(view, report);
                try { view = view.IGetNextView(); } catch (Exception) { view = null; }
                guard++;
            }
            if (report.TableNotes.Count == 0)
                report.TableNotes.Add("未定位表区（标题栏/明细表/修订表）：无法读取边界，禁入区待人工复核。");
            return report;
        }

        private static double[] OutlineOrNull(RegionRect body)
        {
            return body.Valid ? new[] { body.Left, body.Bottom, body.Right, body.Top } : null;
        }

        private static bool Visibility(IView view, DimItem item)
        {
            if (item.Annotation == null) return false;
            try
            {
                return item.Annotation.Visible == (int)swAnnotationVisibilityState_e.swAnnotationVisible;
            }
            catch (COMException) { return false; }
        }

        private static string ViewTypeName(int type)
        {
            return type.ToString(CultureInfo.InvariantCulture);
        }

        public static void Classify(ViewRegion region, RegionReport report, RegionOptions options)
        {
            if (!region.Body.Valid)
            {
                region.Classification = "无法判定";
                region.Basis = "视图投影范围不可读；保留视图，不自动排除。";
                return;
            }
            RegionRect f = report.Frame;
            bool bodyIn = region.Body.Left >= f.Left - options.UncertainMm && region.Body.Right <= f.Right + options.UncertainMm &&
                          region.Body.Bottom >= f.Bottom - options.UncertainMm && region.Body.Top <= f.Top + options.UncertainMm;
            bool bodyOut = region.Body.Right < f.Left - options.UncertainMm || region.Body.Left > f.Right + options.UncertainMm ||
                           region.Body.Top < f.Bottom - options.UncertainMm || region.Body.Bottom > f.Top + options.UncertainMm;
            double area = region.Body.Area;
            double inside = 0;
            if (area > 0 && f.Valid)
            {
                double l = Math.Max(region.Body.Left, f.Left), b = Math.Max(region.Body.Bottom, f.Bottom);
                double r = Math.Min(region.Body.Right, f.Right), t = Math.Min(region.Body.Top, f.Top);
                if (r > l && t > b) inside = (r - l) * (t - b) / area;
            }
            if (bodyOut || inside <= 0)
            {
                region.Classification = "框外";
                region.Basis = "视图主体完全在" + report.FrameFrom + "外；主体 " + R(region.Body) + "，图框 " + R(f) + "。";
            }
            else if (bodyIn && inside >= options.InsideRatio && InsideBox(region.Markups, f, options.UncertainMm))
            {
                region.Classification = "框内";
                region.Basis = "视图主体与标注均在" + report.FrameFrom + "内（主体重叠 " + (inside * 100).ToString("0", CultureInfo.InvariantCulture) + "%）。";
            }
            else
            {
                region.Classification = "跨框";
                region.Basis = "主体重叠 " + (inside * 100).ToString("0", CultureInfo.InvariantCulture) +
                               "%；主体 " + R(region.Body) + "，标注 " + R(region.Markups) + "。须逐项核对越界对象。";
            }
            if (region.ProjectionMissing)
                region.Basis += " 缺投影线，分类仅供复核。";
        }

        private static bool InsideBox(RegionRect box, RegionRect frame, double tolerance)
        {
            if (!box.Valid) return true;
            return box.Left >= frame.Left - tolerance && box.Right <= frame.Right + tolerance &&
                   box.Bottom >= frame.Bottom - tolerance && box.Top <= frame.Top + tolerance;
        }

        private static string R(RegionRect r)
        {
            if (!r.Valid) return "不可读";
            return "(" + r.Left.ToString("0.0", CultureInfo.InvariantCulture) + "," +
                   r.Bottom.ToString("0.0", CultureInfo.InvariantCulture) + ")-(" +
                   r.Right.ToString("0.0", CultureInfo.InvariantCulture) + "," +
                   r.Top.ToString("0.0", CultureInfo.InvariantCulture) + ")";
        }

        private static RegionRect TemplateFrame(ISheet sheet, RegionRect paper, RegionOptions options, RegionReport report)
        {
            try
            {
                Sketch sketch = sheet.GetTemplateSketch() as Sketch;
                if (sketch != null)
                {
                    object[] segs = sketch.GetSketchSegments() as object[];
                    if (segs != null)
                    {
                        ReadTemplateGrids(segs, paper, report);
                        var xs = new List<double>();
                        var ys = new List<double>();
                        foreach (object obj in segs)
                        {
                            SketchLine line = obj as SketchLine;
                            if (line == null) continue;
                            object a = line.GetStartPoint(), b = line.GetEndPoint();
                            double[] p = Point(a), q = Point(b);
                            if (p == null || q == null) continue;
                            double x1 = p[0] * 1000, y1 = p[1] * 1000, x2 = q[0] * 1000, y2 = q[1] * 1000;
                            if (Math.Abs(y1 - y2) < 1 && Math.Abs(x1 - x2) > paper.Width * .3)
                            { ys.Add(y1); ys.Add(y2); }
                            if (Math.Abs(x1 - x2) < 1 && Math.Abs(y1 - y2) > paper.Height * .3)
                            { xs.Add(x1); xs.Add(x2); }
                        }
                        if (xs.Count >= 4 && ys.Count >= 4)
                        {
                            xs.Sort(); ys.Sort();
                            double xL = ClusterEdge(xs, 0, paper.Width);
                            double xR = ClusterEdge(xs, paper.Width, paper.Width);
                            double yB = ClusterEdge(ys, 0, paper.Height);
                            double yT = ClusterEdge(ys, paper.Height, paper.Height);
                            xL = Math.Max(paper.Left, Math.Min(xL, paper.Right));
                            xR = Math.Max(paper.Left, Math.Min(xR, paper.Right));
                            yB = Math.Max(paper.Bottom, Math.Min(yB, paper.Top));
                            yT = Math.Max(paper.Bottom, Math.Min(yT, paper.Top));
                            var frame = new RegionRect(xL, yB, xR, yT);
                            if (frame.Valid && frame.Width > paper.Width * .5 && frame.Height > paper.Height * .5)
                            {
                                report.FrameFrom = "模板草图";
                                report.FrameNote = "模板格式：" + SafeName(sheet);
                                return frame;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                report.Warnings.Add("模板图框读取失败，回退纸张留边：" + ex.Message);
            }
            double m = Math.Max(0, options.Inset);
            report.FrameFrom = "纸张估算";
            report.FrameNote = "未取得闭合模板外框，按纸张留边 " + m.ToString("0.0", CultureInfo.InvariantCulture) + " mm 估算。";
            return new RegionRect(m, m, paper.Width - m, paper.Height - m);
        }

        private static string SafeName(ISheet sheet)
        {
            try { return sheet.GetSheetFormatName() ?? ""; } catch (Exception) { return ""; }
        }

        private static double ClusterEdge(List<double> values, double target, double paperSize)
        {
            double best = target, gap = double.MaxValue;
            foreach (double v in values)
            {
                double d = Math.Abs(v - target);
                if (d < gap) { gap = d; best = v; }
            }
            return gap <= Math.Max(2, paperSize * .02) ? best : target;
        }

        private static double[] Point(object sketchPoint)
        {
            try
            {
                // SW 2022 returns the endpoint coordinates directly as a double[3] in metres.
                double[] xyz = sketchPoint as double[];
                if (xyz != null && xyz.Length >= 2) return xyz;
                SketchPoint sp = sketchPoint as SketchPoint;
                if (sp == null) return null;
                return ((IAnnotation)sp).GetPosition() as double[];
            }
            catch (Exception) { return null; }
        }

        private static void ReadTemplateGrids(object[] segments, RegionRect paper, RegionReport report)
        {
            var strokes = new List<double[]>();
            foreach (var segment in segments)
            {
                var line = segment as SketchLine;
                if (line == null || ((ISketchSegment)line).ConstructionGeometry) continue;
                var a = Point(line.GetStartPoint());
                var b = Point(line.GetEndPoint());
                if (a != null && b != null)
                    strokes.Add(new[] { a[0]*1000,a[1]*1000,b[0]*1000,b[1]*1000 });
            }
            TemplateCells.Find(strokes,paper,report);
        }

        private static void ReadTables(IView view, RegionReport report)
        {
            object[] tables = null;
            try { tables = view.GetTableAnnotations() as object[]; } catch (Exception) { }
            if (tables == null) return;
            foreach (object obj in tables)
            {
                var table = obj as ITableAnnotation;
                if (table == null)
                {
                    report.TableNotes.Add("无法读取表格对象。");
                    continue;
                }

                try
                {
                    IAnnotation annotation = table.GetAnnotation();
                    if (annotation == null) continue;
                    if (annotation.Visible == (int)swAnnotationVisibilityState_e.swAnnotationHidden)
                        continue;
                    double[] position = annotation.GetPosition() as double[];
                    if (position == null || position.Length < 2)
                    {
                        report.TableNotes.Add("表格锚点待复核。");
                        continue;
                    }

                    double width = 0, height = 0;
                    for (int column = 0; column < table.TotalColumnCount; column++)
                        if (!table.get_ColumnHidden(column)) width += table.GetColumnWidth(column) * 1000;
                    for (int row = 0; row < table.TotalRowCount; row++)
                        if (!table.get_RowHidden(row)) height += table.GetRowHeight(row) * 1000;
                    double x = position[0] * 1000, y = position[1] * 1000;
                    var anchor = (swBOMConfigurationAnchorType_e)table.AnchorType;
                    double left, bottom;
                    switch (anchor)
                    {
                        case swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_TopLeft:
                            left = x; bottom = y - height; break;
                        case swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_TopRight:
                            left = x - width; bottom = y - height; break;
                        case swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_BottomLeft:
                            left = x; bottom = y; break;
                        case swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_BottomRight:
                            left = x - width; bottom = y; break;
                        default:
                            report.TableNotes.Add("未知表格锚点类型，边界待复核。");
                            continue;
                    }
                    var bounds = new RegionRect(left, bottom, left + width, bottom + height);
                    if (!bounds.Valid || double.IsInfinity(bounds.Area))
                    {
                        report.TableNotes.Add("表格行列尺寸无效，边界待复核。");
                        continue;
                    }
                    report.TableZones.Add(bounds);
                    report.TableNotes.Add(string.Format(CultureInfo.InvariantCulture,
                        "表格 {0} ({1:0.###},{2:0.###})–({3:0.###},{4:0.###}) mm",
                        annotation.GetName(), bounds.Left, bounds.Bottom, bounds.Right, bounds.Top));
                }
                catch (Exception ex)
                {
                    report.TableNotes.Add("无法读取表格边界：" + ex.Message);
                }
            }
        }
    }
}



