using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>
    /// Live smoke against the running SolidWorks instance.
    /// Opens a copied drawing, selects a drawing view with display dimensions,
    /// runs layout analyze/apply/undo/save, then exports DWG with the reference mapping.
    /// </summary>
    public static class LiveSmoke
    {
        public static int Main(string[] args)
        {
            typeof(ToolConfig).GetField("_installDir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .SetValue(null, ToolConfig.AssemblyDir);
            ToolConfig.EnsureDirectories();
            string drawing = null;
            string output = null;
            string profile = ToolConfig.ProfilePath;
            string outputFont = "";
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--drawing" && i + 1 < args.Length) drawing = args[++i];
                if (args[i] == "--output" && i + 1 < args.Length) output = args[++i];
                if (args[i] == "--profile" && i + 1 < args.Length) profile = args[++i];
                if (args[i] == "--font" && i + 1 < args.Length) outputFont = args[++i];
            }
            if (string.IsNullOrEmpty(drawing) || !File.Exists(drawing))
            {
                Console.Error.WriteLine("Usage: LiveSmoke.exe --drawing <SLDDRW> [--output <folder>]");
                return 2;
            }
            if (string.IsNullOrEmpty(output))
                output = Path.Combine(Path.GetDirectoryName(drawing), "output");
            Directory.CreateDirectory(output);

            ISldWorks sw = null;
            ModelDoc2 doc = null;
            try
            {
                sw = Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application")) as ISldWorks;
                if (sw == null)
                    throw new InvalidOperationException("Cannot attach to running SOLIDWORKS.");

                int errors = 0;
                int warnings = 0;
                doc = sw.OpenDoc6(drawing, (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
                if (doc == null)
                    throw new InvalidOperationException("OpenDoc6 failed: errors=" + errors + ", warnings=" + warnings);
                Console.WriteLine("Opened: " + doc.GetPathName());

                DrawingDoc drawingDoc = doc as DrawingDoc;
                if (drawingDoc == null)
                    throw new InvalidOperationException("Active document is not a DrawingDoc.");

                var targets = new List<IView>();
                IView view = drawingDoc.GetFirstView() as IView;
                int viewIndex = 0;
                while (view != null && viewIndex < 20)
                {
                    object dims = view.GetDisplayDimensions();
                    object[] arr = dims as object[];
                    int count = arr == null ? 0 : arr.Length;
                    Console.WriteLine("View: " + SafeName(view) + " displayDims=" + count);
                    if (count > 0)
                        targets.Add(view);
                    view = view.GetNextView() as IView;
                    viewIndex++;
                }
                if (targets.Count == 0)
                    throw new InvalidOperationException("No drawing view with display dimensions was found.");

                doc.ClearSelection2(true);
                for (int i = 0; i < targets.Count; i++)
                {
                    string viewName = SafeName(targets[i]);
                    bool selected = doc.Extension.SelectByID2(viewName, "DRAWINGVIEW", 0, 0, 0,
                        i > 0, 0, null, 0);
                    if (!selected)
                        throw new InvalidOperationException("Cannot select drawing view: " + viewName);
                    Console.WriteLine("Selected view: " + viewName);
                }

                // 标注检查：实机验证 DrawingCheckService 可扫描并产出报告。
                var checker = new DrawingCheckService(sw);
                CheckReport checkReport = checker.Scan(new CheckOptions());
                Console.WriteLine("Check: views=" + checkReport.ScannedViews +
                    " anns=" + checkReport.ScannedAnnotations +
                    " E=" + checkReport.ErrorCount +
                    " W=" + checkReport.WarningCount +
                    " I=" + checkReport.InfoCount +
                    " manual=" + checkReport.ManualReview.Count);
                Console.WriteLine("Axes=" + checkReport.AxisCount + " hidden=" + checkReport.HiddenCount + " missing=" + checkReport.MissingViews);
                Console.WriteLine("Report=" + checker.SaveReport(checkReport));
                foreach (string rule in new[] { "D02", "D03", "D05", "D07" })
                    Console.WriteLine(rule + "=" + checkReport.Issues.FindAll(x => x.Id == rule).Count);
                if (Array.IndexOf(args, "--rules") >= 0)
                {
                    var off = checker.Scan(new CheckOptions { Crossings=false, Spacing=false, Projection=false, Bounds=false });
                    if (off.Issues.Exists(x => x.Id=="D02" || x.Id=="D03" || x.Id=="D05" || x.Id=="D07"))
                        throw new Exception("Disabled rule reported");
                    if (checkReport.AxisCount == 0) throw new Exception("No dimension lines");
                    foreach (string rule in new[] { "D02", "D03", "D05", "D07" })
                    {
                        var issue = checkReport.Issues.Find(x => x.Id == rule);
                        if (issue != null) { checker.Locate(checkReport, issue); Console.WriteLine("Located " + rule); }
                    }
                    return 0;
                }
                if (checkReport.ScannedAnnotations <= 0)
                    throw new InvalidOperationException("Check scanned no annotations.");

                var layout = new DimLayoutService(sw);
                var options = new LayoutOptions();
                options.GapMm = 4;
                options.TextHeightMm = 3.5;
                options.IncludeNonLinear = false;

                LayoutReport report = layout.Analyze(options);
                Console.WriteLine("Analyze: views=" + report.ViewCount +
                    " dims=" + report.DimensionCount +
                    " moved=" + report.MovedCount +
                    " skipped=" + report.SkippedCount);
                Console.WriteLine("Segments=" + report.SegmentCount + " missing=" + report.MissingGeometryViews);
                if (Array.IndexOf(args, "--verify-clean") >= 0)
                {
                    int remaining = layout.RemoveHiddenDimensions(message => false);
                    Console.WriteLine("Reopened: dims=" + report.DimensionCount + " cleanup=" + remaining);
                    if (remaining != 0) throw new Exception("Hidden reference dimensions remain");
                    return 0;
                }
                if (Array.IndexOf(args, "--probe-lines") >= 0)
                {
                    options.FixLineConflicts = true;
                    report = layout.Analyze(options);
                    Console.WriteLine("Line mode: moves=" + report.MovedCount + " skipped=" + report.SkippedCount);
                    foreach (var item in report.Items)
                        if (item.Moved && (Math.Abs(item.NewX - item.OldX) + Math.Abs(item.NewY - item.OldY) > options.MaxMoveMm))
                            throw new Exception("Travel exceeded");
                    if (report.SegmentCount == 0 || report.MovedCount == 0) throw new Exception("No line case");
                }
                if (report.DimensionCount == 0)
                    throw new InvalidOperationException("Analyze found no dimensions.");

                if (Array.IndexOf(args, "--probe-undo") >= 0)
                {
                    DimItem probe = report.Items.Find(x => !x.Hidden && !x.Skipped && x.Annotation != null && !x.OldOffsetText);
                    if (probe == null) throw new Exception("No eligible dimension");
                    foreach (DimItem item in report.Items) item.Moved = item == probe;
                    probe.NewX = probe.OldX + 2;
                    probe.NewY = probe.OldY + 2;
                    if (layout.Apply(report) != 1) throw new Exception("Move failed");
                    var annotation = probe.Annotation;
                    double[] pos = (double[])annotation.GetPosition();
                    double dx = pos[0] * 1000 - probe.OldX, dy = pos[1] * 1000 - probe.OldY;
                    Console.WriteLine("Move delta mm: " + dx + ", " + dy);
                    if (Math.Abs(dx) + Math.Abs(dy) < 0.1) throw new Exception("No physical movement");
                    probe.Annotation = null;
                    if (layout.Undo(report) != 0 || report.UndoItems.Count != 1)
                        throw new Exception("Failed undo lost");
                    probe.Annotation = annotation;
                    if (layout.Undo(report) != 1 || report.UndoItems.Count != 0)
                        throw new Exception("Retry failed");
                    pos = (double[])annotation.GetPosition();
                    dx = pos[0] * 1000 - probe.OldX;
                    dy = pos[1] * 1000 - probe.OldY;
                    Console.WriteLine("Undo delta mm: " + dx + ", " + dy);
                    if (Math.Abs(dx) + Math.Abs(dy) > 0.001) throw new Exception("Position mismatch");
                    Console.WriteLine("Undo retry OK");
                    return 0;
                }
                bool subset = Array.IndexOf(args, "--selective") >= 0;
                if (subset)
                {
                    options.FixLineConflicts = true;
                    report = layout.Analyze(options);
                    var proposals = report.Items.FindAll(x => x.Requested);
                    if (proposals.Count != 4) throw new Exception("Expected 4 slide proposals");
                    layout.SetLocked(report, proposals[0], true);
                    report = layout.Analyze(options);
                    proposals = report.Items.FindAll(x => x.Moved);
                    if (!proposals[0].Locked || report.RequestedCount != 3) throw new Exception("Lock lost");
                    proposals[1].Included = false;
                    if (report.RequestedCount != 2) throw new Exception("Selection lost");
                    layout.Locate(report, proposals[2]);
                    var sm = (SelectionMgr)doc.SelectionManager;
                    var picked = sm.GetSelectedObject6(1,-1) as IDisplayDimension;
                    if (picked == null || picked.GetNameForSelection() != proposals[2].DisplayDimension.GetNameForSelection())
                        throw new Exception("Wrong selection");
                    Console.WriteLine("Located " + picked.GetNameForSelection());
                    if (checkReport.Issues.Count > 0)
                    {
                        Console.WriteLine("Issue: " + checkReport.Issues[0].Id);
                        try { checker.Locate(checkReport, checkReport.Issues[0]); Console.WriteLine("Issue selection OK"); }
                        catch (InvalidOperationException ex) { Console.WriteLine("Issue: " + ex.Message); }
                    }
                    doc.ViewZoomtofit2();
                }
                int applied = layout.Apply(report);
                Console.WriteLine("Apply: " + applied);
                if (applied == 0)
                    Console.WriteLine("Apply: no overlapping dimensions; original layout preserved.");

                double maxDelta = 0;
                foreach (var dim in report.UndoItems)
                {
                    var position = (double[])dim.Annotation.GetPosition();
                    double dx = position[0] * 1000 - dim.OldX, dy = position[1] * 1000 - dim.OldY;
                    maxDelta = Math.Max(maxDelta, Math.Sqrt(dx*dx + dy*dy));
                    Console.WriteLine("Measured: " + dim.ViewName + " " + dim.Name + " dx=" + dx + " dy=" + dy);
                }
                if (subset)
                {
                    if (applied != 2 || report.UndoItems.Count != 2) throw new Exception("Subset failed");
                    foreach (var item in report.Items)
                    {
                        if (!item.Moved || item.Requested) continue;
                        var pos = (double[])item.Annotation.GetPosition();
                        if (Math.Abs(pos[0]*1000 - item.OldX) + Math.Abs(pos[1]*1000 - item.OldY) > .001)
                            throw new Exception("Unselected dimension moved");
                        Console.WriteLine("Preserved " + item.Name + " locked=" + item.Locked);
                    }
                }
                int undone = subset ? 0 : layout.Undo(report);
                Console.WriteLine("Undo: " + undone);
                if (!subset && (undone != applied || report.UndoItems.Count != 0))
                    throw new InvalidOperationException("Undo incomplete.");

                if (Array.IndexOf(args, "--probe-lines") >= 0)
                {
                    if (applied != report.MovedCount) throw new Exception("Line plan partially applied");
                    if (maxDelta <= 0 || maxDelta > options.MaxMoveMm + .001) throw new Exception("Measured travel outside limit");
                    double residual = 0;
                    foreach (var dim in report.Items)
                    {
                        if (!dim.Moved) continue;
                        var pos = (double[])dim.Annotation.GetPosition();
                        residual = Math.Max(residual, Math.Abs(pos[0]*1000 - dim.OldX) + Math.Abs(pos[1]*1000 - dim.OldY));
                    }
                    Console.WriteLine("Travel max mm=" + maxDelta + " undo error mm=" + residual);
                    if (residual > .001) throw new Exception("Undo drift");
                    Console.WriteLine("Line probe OK");
                    return 0;
                }
                if (Array.IndexOf(args, "--probe-cleanup") >= 0)
                {
                    doc.ClearSelection2(true);
                    for (int i = 0; i < targets.Count; i++)
                        if (!doc.Extension.SelectByID2(SafeName(targets[i]), "DRAWINGVIEW", 0, 0, 0, i > 0, 0, null, 0))
                            throw new Exception("Cannot reselect view");
                    if (layout.RemoveHiddenDimensions(message => false) != -1)
                        throw new Exception("Cancellation failed");
                    int count = layout.RemoveHiddenDimensions(message => { Console.WriteLine(message); return true; });
                    Console.WriteLine("Removed and verified: " + count);
                    if (count <= 0) throw new Exception("No removal");
                }
                bool saved = layout.Save();
                Console.WriteLine("Save: " + saved);
                if (!saved)
                    throw new InvalidOperationException("Save failed.");

                if (!File.Exists(profile))
                    throw new InvalidOperationException("Profile not found: " + profile);

                // Optional live check for the UI-driven font/映射 editor: build a temporary
                // profile in the same way Apply() does, then export through that profile.
                if (!string.IsNullOrEmpty(outputFont))
                {
                    object edited = DwgProfileService.LoadProfile(profile);
                    DwgProfileService.SetExportValue(edited, "output_font", outputFont);
                    string editorDir = Path.Combine(output, "ui-profile-test");
                    profile = Path.Combine(editorDir, "dwg-style-profile.json");
                    DwgProfileService.Apply(edited, profile, editorDir, Path.Combine(editorDir, "workspace"));
                    Console.WriteLine("UI-edited profile: " + profile);
                }

                var exporter = new DwgExportService(sw);
                ExportResult result = exporter.Export(profile, output);
                Console.WriteLine("Export: " + result.OutputPath);
                Console.WriteLine("Map: " + result.MapPath);
                Console.WriteLine("FontFragment: " + result.FontFragmentPath);
                Console.WriteLine("FontMap: " + result.FontMapMessage);
                foreach (string message in result.Messages)
                    Console.WriteLine("  " + message);
                if (!result.PolishComplete || result.RecoveryFailed || !result.SavedBeforeExport)
                    throw new InvalidOperationException(result.Summary);
                if (string.IsNullOrEmpty(result.OutputPath) || !File.Exists(result.OutputPath))
                    throw new InvalidOperationException("DWG output was not created.");
                Console.WriteLine("DWGSize=" + new FileInfo(result.OutputPath).Length);

                Console.WriteLine("LiveSmoke OK");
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

        private static string SafeName(IView view)
        {
            try { return view.Name; }
            catch (Exception) { return ""; }
        }
    }
}
