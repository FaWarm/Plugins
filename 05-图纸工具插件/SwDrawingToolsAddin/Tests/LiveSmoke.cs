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
                sw = Marshal.GetActiveObject("SldWorks.Application") as ISldWorks;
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
                if (report.DimensionCount == 0)
                    throw new InvalidOperationException("Analyze found no dimensions.");

                int applied = layout.Apply(report);
                Console.WriteLine("Apply: " + applied);
                if (applied == 0)
                    Console.WriteLine("Apply: no overlapping dimensions; original layout preserved.");

                int undone = layout.Undo(report);
                Console.WriteLine("Undo: " + undone);
                if (applied > 0 && undone <= 0)
                    throw new InvalidOperationException("Undo restored no dimensions.");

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
