using System;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace ExportHarness
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            string output = null;
            string docPath = null;
            string profile = SwDrawingToolsAddin.ToolConfig.ProfilePath;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--output" && i + 1 < args.Length) output = args[++i];
                if (args[i] == "--profile" && i + 1 < args.Length) profile = args[++i];
                if (args[i] == "--doc" && i + 1 < args.Length) docPath = args[++i];
            }
            if (string.IsNullOrEmpty(output))
            {
                Console.Error.WriteLine("Usage: ExportHarness.exe --output <folder> [--profile <json>]");
                return 2;
            }
            Directory.CreateDirectory(output);
            try
            {
                ISldWorks sw = Marshal.GetActiveObject("SldWorks.Application") as ISldWorks;
                if (sw == null) throw new InvalidOperationException("Cannot attach to running SOLIDWORKS.");
                ModelDoc2 doc = null;
                if (!string.IsNullOrEmpty(docPath))
                {
                    int oe = 0, ow = 0;
                    doc = sw.OpenDoc6(docPath, (int)swDocumentTypes_e.swDocDRAWING,
                        (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref oe, ref ow) as ModelDoc2;
                    if (doc == null) throw new InvalidOperationException("OpenDoc6 failed err=" + oe + " warn=" + ow);
                }
                else
                {
                    doc = sw.ActiveDoc as ModelDoc2;
                }
                if (doc == null) throw new InvalidOperationException("No active document.");
                Console.WriteLine("ActiveDoc: " + doc.GetPathName());
                if (!File.Exists(profile)) throw new InvalidOperationException("Profile not found: " + profile);
                Console.WriteLine("Profile: " + profile);
                var exporter = new SwDrawingToolsAddin.DwgExportService(sw);
                SwDrawingToolsAddin.ExportResult result = exporter.Export(profile, output);
                Console.WriteLine("OutputPath=" + result.OutputPath);
                Console.WriteLine("MapPath=" + result.MapPath);
                Console.WriteLine("FontMap=" + result.FontMapMessage);
                Console.WriteLine("SavedBeforeExport=" + result.SavedBeforeExport);
                foreach (string m in result.Messages) Console.WriteLine("  " + m);
                if (string.IsNullOrEmpty(result.OutputPath) || !File.Exists(result.OutputPath))
                    throw new InvalidOperationException("DWG output was not created.");
                Console.WriteLine("DWGSize=" + new FileInfo(result.OutputPath).Length);
                Console.WriteLine("EXPORT OK");
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine(exc.ToString());
                return 1;
            }
        }
    }
}
