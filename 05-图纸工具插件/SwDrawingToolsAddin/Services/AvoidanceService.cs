using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using SolidWorks.Interop.sldworks;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// P1-C：只读扫描表区、符号/说明注释与邻视图标注范围，供布局避让。
    /// 所有坐标换算为纸面毫米；无法可靠定位的对象只记估算区与备注，不改图纸。
    /// </summary>
    internal sealed class AvoidanceService
    {
        private static object SafeInvoke(object obj, string name, params object[] args)
        {
            if (obj == null) return null;
            try
            {
                MethodInfo mi = null;
                foreach (MethodInfo m in obj.GetType().GetMethods())
                    if (m.Name == name && m.GetParameters().Length == args.Length) { mi = m; break; }
                return mi == null ? null : mi.Invoke(obj, args);
            }
            catch (Exception) { return null; }
        }

        private static void AddSymbolZones(IView view, AvoidanceReport report)
        {
            if (view == null) return;
            object[] annotations;
            try { annotations = view.GetAnnotations() as object[]; }
            catch (Exception) { return; }
            foreach (object obj in annotations ?? new object[0])
            {
                var annotation = obj as IAnnotation;
                if (annotation == null) continue;
                try
                {
                    int kind = annotation.GetType();
                    if ((kind != 5 && kind != 6) || annotation.Visible != 1) continue;
                    var data = annotation.IGetDisplayData();
                    string name = annotation.GetName();
                    int before = report.Zones.Count;
                    if (data != null)
                    {
                        var frame = new RegionRect(0,0,0,0);
                        if (kind == 5)
                        {
                            double left=double.PositiveInfinity, bottom=left;
                            double right=double.NegativeInfinity, top=right;
                            for (int i=0; i<data.GetLineCount(); i++)
                            {
                                var line=data.GetLineAtIndex3(i) as double[];
                                if (line == null || line.Length < 10) continue;
                                left=Math.Min(left,Math.Min(line[4],line[7])*1000);
                                right=Math.Max(right,Math.Max(line[4],line[7])*1000);
                                bottom=Math.Min(bottom,Math.Min(line[5],line[8])*1000);
                                top=Math.Max(top,Math.Max(line[5],line[8])*1000);
                            }
                            frame = new RegionRect(left,bottom,right,top);
                            if (frame.Valid) report.Zones.Add(new AvoidZone("符号说明",name,
                                new[] {left,bottom,right,top},"实际"));
                        }
                        for (int i=0; i<data.GetTextCount(); i++)
                        {
                            var pos=data.GetTextPositionAtIndex(i) as double[];
                            double angle=data.GetTextAngleAtIndex(i);
                            double width=data.GetTextInBoxWidthAtIndex(i)*1000;
                            double height=data.GetTextHeightAtIndex(i)*1000;
                            if (pos==null || pos.Length<2 || !(width>0 && height>0)) continue;
                            var rect=new TextRect(pos[0]*1000+Math.Cos(angle)*width/2,
                                pos[1]*1000+Math.Sin(angle)*width/2,angle,width,height,true);
                            report.Zones.Add(new AvoidZone("符号说明",name,rect.Bounds(),"实际"));
                        }
                    }
                    if (report.Zones.Count == before) report.Notes.Add(name + " 缺少显示轮廓，边界待复核。");
                }
                catch (Exception ex) { report.Notes.Add("符号说明轮廓读取失败：" + ex.Message); }
            }
        }

        private static string SafeName(object obj, string fallback)
        {
            try
            {
                object name = SafeInvoke(obj, "GetName");
                string s = name == null ? "" : Convert.ToString(name);
                return string.IsNullOrEmpty(s) ? fallback : s;
            }
            catch (Exception) { return fallback; }
        }

        /// <summary>扫描当前页的避让区。exclude 中的视图不作为"邻视图"来源。</summary>
        internal static AvoidanceReport Scan(ISheet sheet, ICollection<IView> exclude,
            LayoutOptions options, RegionReport region, IView sheetView)
        {
            var report = new AvoidanceReport();
            if (sheet == null) return report;
            try { report.SheetName = sheet.GetName(); } catch (Exception) { report.SheetName = ""; }

            if (options.AvoidTables && region != null)
            {
                foreach (double[][] polygon in region.TemplateCellPolygons)
                {
                    var rect = new[] { polygon.Min(p=>p[0]), polygon.Min(p=>p[1]),
                        polygon.Max(p=>p[0]), polygon.Max(p=>p[1]) };
                    report.Zones.Add(new AvoidZone("表区","图框表格单元格",rect,"实际") { Polygon=polygon });
                }
                foreach (RegionRect zone in region.TableZones)
                {
                    if (zone == null || !zone.Valid)
                    {
                        report.Notes.Add("表区只有锚点，边界待人工复核，未加入自动避让。");
                        continue;
                    }
                    report.Zones.Add(new AvoidZone("表区", "模板表区",
                        new[] { zone.Left, zone.Bottom, zone.Right, zone.Top }, "实际"));
                }
            }

            if (options.AvoidSymbols) AddSymbolZones(sheetView, report);
            object[] views = null;
            try { views = sheet.GetViews() as object[]; } catch (Exception) { }
            if (views == null) return report;

            foreach (object obj in views)
            {
                IView view = obj as IView;
                if (view == null) continue;
                bool excluded = false;
                if (exclude != null)
                    foreach (IView x in exclude) if (ReferenceEquals(x, view)) { excluded = true; break; }
                string viewName = SafeName(view, "未命名视图");

                if (options.AvoidSymbols && !ReferenceEquals(view,sheetView)) AddSymbolZones(view,report);

                // 邻视图标注：优先用 P1-B 的实际文字框。
                if (!options.AvoidNeighborText || excluded) continue;
                object[] dims = null;
                try { dims = view.GetDisplayDimensions() as object[]; } catch (Exception) { }
                if (dims == null) continue;
                var items = DrawingDimensionReader.Read(dims, viewName, options.TextHeightMm, false);
                foreach (DimItem item in items)
                {
                    TextGeometry geometry = TextGeometryReader.Read(item.DisplayDimension, item,
                        options.TextHeightMm, "");
                    foreach (TextRect rect in geometry.Texts)
                    {
                        double[] b = rect.Bounds();
                        if (!(b[2] > b[0] && b[3] > b[1])) continue;
                        report.Zones.Add(new AvoidZone("邻视图标注", viewName + "/" + item.Name, b,
                            rect.Exact ? "实际" : "估算"));
                    }
                }
            }

            AvoidanceRules.Count(report);
            return report;
        }
    }
}
