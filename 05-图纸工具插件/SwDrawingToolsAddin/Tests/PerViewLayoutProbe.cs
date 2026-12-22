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
    /// 逐视图应用尺寸布局，用应用后的显示几何检查文字冲突，然后撤销。
    /// 在图纸副本上运行，探针不会保存图纸。
    /// </summary>
    public static class PerViewLayoutProbe
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length < 1 || !File.Exists(args[0]))
            {
                Console.Error.WriteLine("Usage: PerViewLayoutProbe.exe <SLDDRW>");
                return 2;
            }

            ISldWorks sw = null;
            ModelDoc2 doc = null;
            try
            {
                sw = Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application")) as ISldWorks;
                if (sw == null)
                    throw new InvalidOperationException("Cannot attach to running SOLIDWORKS.");

                int errors = 0;
                int warnings = 0;
                Console.WriteLine("OPEN " + Path.GetFullPath(args[0]));
                doc = sw.OpenDoc6(Path.GetFullPath(args[0]), (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
                if (doc == null)
                    throw new InvalidOperationException("OpenDoc6 failed: errors=" + errors + ", warnings=" + warnings);
                Console.WriteLine("OPENED " + doc.GetTitle());

                DrawingDoc drawing = doc as DrawingDoc;
                if (drawing == null)
                    throw new InvalidOperationException("Active document is not a DrawingDoc.");

                var views = new List<KeyValuePair<string, IView>>();
                IView view = drawing.GetFirstView() as IView;
                int viewIndex = 0;
                while (view != null && viewIndex < 100)
                {
                    string name = "";
                    try { name = view.Name; }
                    catch (Exception) { }
                    Console.WriteLine("READ " + viewIndex + " " + name);
                    object dimsObj = view.GetDisplayDimensions();
                    object[] dims = dimsObj as object[];
                    int count = dims == null ? 0 : dims.Length;
                    bool visible = true;
                    try { visible = view.GetVisible(); } catch (Exception) { }
                    Console.WriteLine("VIEW " + viewIndex + " " + name + " displayDims=" + count + (visible ? "" : " (hidden, skipped)"));
                    if (visible && count > 0 && name.Length > 0)
                        views.Add(new KeyValuePair<string, IView>(name, view));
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
                var checker = new DrawingCheckService(sw);
                var checkOptions = new CheckOptions { Bounds = false, Projection = true, Crossings = false, Spacing = false };
                double width = 0, height = 0;
                ((ISheet)drawing.GetCurrentSheet()).GetSize(ref width, ref height);
                Console.WriteLine("SHEET " + F(width * 1000) + " x " + F(height * 1000) +
                    " mm; margin=" + F(options.MarginMm) + "; maxMove=" + F(options.MaxMoveMm));
                int totalDims = 0;
                int totalMoved = 0;
                int totalSkipped = 0;

                Console.WriteLine("--- PER VIEW ANALYSIS ---");
                var before = TextIssues(checker.Scan(checkOptions));
                foreach (var issue in before)
                    Console.WriteLine("  BASELINE " + issue);
                int checkedViews = 0;
                string filter = System.Environment.GetEnvironmentVariable("SW_VIEW_FILTER");
                for (int i = 0; i < views.Count; i++)
                {
                    string name = views[i].Key;
                    if (!string.IsNullOrEmpty(filter) && !name.Contains(filter)) continue;

                    Console.WriteLine("ANALYZE " + name);
                    LayoutReport report = layout.Analyze(options, new[] { views[i].Value });
                    Console.WriteLine("VIEW " + i + " " + name +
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

                    int applied = 0;
                    try
                    {
                        if (report.MovedCount > 0) applied = layout.Apply(report);
                        var after = before;
                        if (report.UndoItems.Count > 0)
                        {
                            doc.GraphicsRedraw2();
                            after = TextIssues(checker.Scan(checkOptions));
                        }
                        Console.WriteLine("  TEXT before=" + before.Count + " after=" + after.Count + " applied=" + applied);
                        foreach (var issue in after)
                            if (!before.Contains(issue) || issue.StartsWith(name + " | ", StringComparison.Ordinal))
                                Console.WriteLine((before.Contains(issue) ? "  REMAINING " : "  NEW ") + issue);
                    }
                    finally
                    {
                        if (report.UndoItems.Count > 0)
                        {
                            int undone = layout.Undo(report);
                            if (applied != undone || report.UndoItems.Count != 0)
                                throw new InvalidOperationException("Apply/Undo mismatch on view " + name);
                            doc.GraphicsRedraw2();
                        }
                    }
                    checkedViews++;
                }

                Console.WriteLine("TOTAL views=" + checkedViews + " dims=" + totalDims +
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

        private static HashSet<string> TextIssues(CheckReport report)
        {
            var issues = new HashSet<string>(StringComparer.Ordinal);
            foreach (CheckIssue issue in report.Issues)
                if (issue.Id == "D01" || issue.Id == "D05")
                    issues.Add(issue.ViewName + " | " + issue.Id + " | " + issue.ObjectName + " | " + issue.Detail);
            return issues;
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
