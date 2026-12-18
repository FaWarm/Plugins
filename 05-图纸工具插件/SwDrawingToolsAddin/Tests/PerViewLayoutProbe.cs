using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>
    /// 逐视图尺寸布局分析：每个视图单独选中、单独 Analyze，输出尺寸数/移动数/跳过数。
    /// 只做分析；若个别视图真的发生移动，则 Apply 后立即 Undo 验证可恢复。
    /// </summary>
    public static class PerViewLayoutProbe
    {
        public static int Main(string[] args)
        {
            if (args.Length < 1 || !File.Exists(args[0]))
            {
                Console.Error.WriteLine("Usage: PerViewLayoutProbe.exe --drawing <SLDDRW>");
                return 2;
            }

            ISldWorks sw = null;
            ModelDoc2 doc = null;
            try
            {
                sw = Marshal.GetActiveObject("SldWorks.Application") as ISldWorks;
                if (sw == null)
                    throw new InvalidOperationException("Cannot attach to running SOLIDWORKS.");

                int errors = 0;
                int warnings = 0;
                doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
                if (doc == null)
                    throw new InvalidOperationException("OpenDoc6 failed: errors=" + errors + ", warnings=" + warnings);

                DrawingDoc drawing = doc as DrawingDoc;
                if (drawing == null)
                    throw new InvalidOperationException("Active document is not a DrawingDoc.");

                var names = new List<string>();
                IView view = drawing.GetFirstView() as IView;
                int viewIndex = 0;
                while (view != null && viewIndex < 100)
                {
                    string name = "";
                    try { name = view.Name; }
                    catch (Exception) { }
                    object dimsObj = view.GetDisplayDimensions();
                    object[] dims = dimsObj as object[];
                    int count = dims == null ? 0 : dims.Length;
                    bool visible = true;
                    try { visible = view.GetVisible(); } catch (Exception) { }
                    Console.WriteLine("VIEW " + viewIndex + " " + name + " displayDims=" + count + (visible ? "" : " (hidden, skipped)"));
                    if (visible && count > 0 && name.Length > 0)
                        names.Add(name);
                    view = view.GetNextView() as IView;
                    viewIndex++;
                }

                var options = new LayoutOptions();
                options.GapMm = 4;
                options.TextHeightMm = 3.5;
                options.IncludeNonLinear = System.Environment.GetEnvironmentVariable("SW_INCLUDE_NONLINEAR") == "1";
                options.FixLineConflicts = System.Environment.GetEnvironmentVariable("SW_FIX_LINES") == "1";
                options.AutoArrange = System.Environment.GetEnvironmentVariable("SW_AUTO_LAYOUT") == "1";
                if (options.AutoArrange)
                {
                    options.AutoFirstMm = ParseEnv("SW_AUTO_FIRST", 7);
                    options.AutoSpacingMm = ParseEnv("SW_AUTO_SPACE", 7);
                    options.AutoMaxMoveMm = ParseEnv("SW_AUTO_MAX", 60);
                }

                var layout = new DimLayoutService(sw);
                int totalDims = 0;
                int totalMoved = 0;
                int totalSkipped = 0;

                Console.WriteLine("--- PER VIEW ANALYSIS ---");
                string filter = System.Environment.GetEnvironmentVariable("SW_VIEW_FILTER");
                for (int i = 0; i < names.Count; i++)
                {
                    if (!string.IsNullOrEmpty(filter) && !names[i].Contains(filter)) continue;
                    doc.ClearSelection2(true);
                    bool selected = doc.Extension.SelectByID2(names[i], "DRAWINGVIEW", 0, 0, 0,
                        false, 0, null, 0);
                    if (!selected)
                    {
                        Console.WriteLine("VIEW " + names[i] + " SELECT_FAILED");
                        continue;
                    }

                    LayoutReport report = layout.Analyze(options);
                    Console.WriteLine("VIEW " + i + " " + names[i] +
                        " dims=" + report.DimensionCount +
                        " moved=" + report.MovedCount +
                        " skipped=" + report.SkippedCount +
                        (report.AutoLayoutEnabled
                            ? " auto(cand=" + report.AutoCandidateCount + ",moved=" + report.AutoMovedCount +
                              ",kept=" + report.AutoKeptCount + ",limited=" + report.AutoLimitedCount + ")"
                            : ""));
                    totalDims += report.DimensionCount;
                    totalMoved += report.MovedCount;
                    totalSkipped += report.SkippedCount;

                    bool verbose = System.Environment.GetEnvironmentVariable("SW_LAYOUT_VERBOSE") == "1";
                    foreach (DimItem item in report.Items)
                    {
                        if (item.Moved)
                        {
                            Console.WriteLine("  MOVED " + item.Name + " " + item.Side +
                                " (" + F(item.OldX) + "," + F(item.OldY) + ") -> (" +
                                F(item.NewX) + "," + F(item.NewY) + ") " + item.Reason);
                        }
                        else if (verbose && item.Reason != "保持原位置")
                        {
                            Console.WriteLine("  KEEP " + item.Name + " " + item.Side +
                                " (" + F(item.OldX) + "," + F(item.OldY) + ") " + item.Reason);
                        }
                    }

                    if (report.MovedCount > 0)
                    {
                        int applied = layout.Apply(report);
                        int undone = layout.Undo(report);
                        Console.WriteLine("  APPLY_UNDO applied=" + applied + " undone=" + undone);
                        if (applied != undone)
                            throw new InvalidOperationException("Apply/Undo mismatch on view " + names[i]);
                    }
                }

                Console.WriteLine("TOTAL views=" + names.Count + " dims=" + totalDims +
                    " moved=" + totalMoved + " skipped=" + totalSkipped);
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine(exc.ToString());
                return 1;
            }
            finally
            {
                if (doc != null && sw != null)
                {
                    try { sw.CloseDoc(doc.GetPathName()); }
                    catch (Exception) { }
                }
            }
        }

        private static string F(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static double ParseEnv(string name, double fallback)
        {
            string raw = System.Environment.GetEnvironmentVariable(name);
            double v;
            if (!string.IsNullOrEmpty(raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out v) &&
                v >= 0 && !double.IsInfinity(v))
                return v;
            return fallback;
        }
    }
}
