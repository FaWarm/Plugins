using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    // P1-C/D 实图只读验证：逐页比例、局部放大视图、避让区与分析计数。
    internal static class PageScopeProbe
    {
        private static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        private static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Usage: PageScopeProbe.exe <SLDDRW> <out.txt> [当前页|指定页|全部页] [sheet]");
                return 2;
            }
            var lines = new List<string>();
            ModelDoc2 doc = null;
            SolidWorks.Interop.sldworks.ISldWorks sw = null;
            try
            {
                sw = (SolidWorks.Interop.sldworks.ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
                int err = 0, warn = 0;
                doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
                if (doc == null) throw new InvalidOperationException("OpenDoc failed " + err + "/" + warn);
                var spec = new PageScopeSpec {
                    Scope = args.Length > 2 ? args[2] : "全部页",
                    SheetName = args.Length > 3 ? args[3] : ""
                };
                var layout = new DimLayoutService(sw);
                var pages = new PageScopeService(sw, layout);
                PageReport scan = pages.Scan(spec);
                lines.Add("SCAN " + scan.Summary());
                foreach (SheetPageInfo s in scan.Sheets)
                {
                    lines.Add("SHEET " + s.Name + " " + F(s.WidthMm) + "x" + F(s.HeightMm) +
                              " scale=" + PageRules.ScaleText(s.SheetScale) +
                              " views=" + s.ViewCount + " detail=" + s.DetailViews.Count);
                    foreach (DetailViewInfo d in s.DetailViews)
                        lines.Add("  DETAIL " + d.Name + " type=" + d.Type + " scale=" + PageRules.ScaleText(d.Scale));
                }

                var options = new LayoutOptions(); // 与 UI 默认一致：表区/符号关，邻视图标注开
                List<LayoutReport> reports = pages.Analyze(spec, options);
                lines.Add("ANALYZE reports=" + reports.Count);
                foreach (LayoutReport r in reports)
                {
                    int exact = 0, estimated = 0;
                    foreach (AvoidZone z in r.AvoidZones)
                    {
                        if (string.Equals(z.Confidence, "实际", StringComparison.Ordinal)) exact++;
                        else estimated++;
                    }
                    lines.Add("LAYOUT " + r.SheetName + " scale=" + PageRules.ScaleText(r.SheetScale) +
                              " detail=" + r.DetailViewCount + " views=" + r.ViewCount +
                              " dims=" + r.DimensionCount + " moved=" + r.MovedCount +
                              " skipped=" + r.SkippedCount + " zones=" + r.AvoidZones.Count +
                              "(actual=" + exact + ",est=" + estimated + ")" +
                              " segs=" + r.SegmentCount);
                    foreach (string n in r.AvoidanceNotes)
                        lines.Add("  NOTE " + n);
                }
                // 单视图分析：验证邻视图标注避让区确实被生成。
                if (reports.Count > 0)
                {
                    ISheet sheet0 = ((DrawingDoc)doc).GetCurrentSheet() as ISheet;
                    var one = PageScopeService.SheetViews(sheet0);
                    if (one.Count > 0)
                    {
                        LayoutReport single = layout.Analyze(options, new[] { one[0] });
                        int act = 0, est = 0;
                        foreach (AvoidZone z in single.AvoidZones)
                        {
                            if (string.Equals(z.Confidence, "实际", StringComparison.Ordinal)) act++;
                            else est++;
                        }
                        lines.Add("SINGLE_VIEW zones=" + single.AvoidZones.Count +
                                  "(actual=" + act + ",est=" + est + ") dims=" + single.DimensionCount);
                        LayoutReport sym = layout.Analyze(new LayoutOptions { AvoidSymbols = true },
                            new[] { one[0] });
                        lines.Add("SYMBOL_ON zones=" + sym.AvoidZones.Count +
                                  " notes=" + sym.AvoidanceNotes.Count);
                    }
                }
                lines.Add("DONE");
            }
            catch (Exception ex) { lines.Add("FATAL " + ex); }
            finally
            {
                if (doc != null) try { sw.CloseDoc(doc.GetPathName()); } catch { }
            }
            File.WriteAllLines(args[1], lines.ToArray());
            Console.WriteLine(string.Join("\n", lines));
            return lines.Exists(l => l.StartsWith("FATAL")) ? 1 : 0;
        }
    }
}
