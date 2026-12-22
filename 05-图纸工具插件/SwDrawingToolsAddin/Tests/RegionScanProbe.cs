using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>Read-only P1-A region scan probe. Usage: RegionScanProbe.exe &lt;SLDDRW&gt; [report.txt]</summary>
    public static class RegionScanProbe
    {
        public static int Main(string[] args)
        {
            if (args.Length < 1) { Console.Error.WriteLine("Usage: RegionScanProbe.exe <SLDDRW> [report]"); return 2; }
            ISldWorks sw = null;
            ModelDoc2 doc = null;
            try
            {
                sw = Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application")) as ISldWorks;
                if (sw == null) throw new InvalidOperationException("Cannot attach to SOLIDWORKS.");
                int errors = 0, warnings = 0;
                doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
                if (doc == null) throw new InvalidOperationException("OpenDoc6 failed " + errors + "/" + warnings);
                var report = new DrawingRegionService(sw).Scan(new RegionOptions());
                var lines = new System.Collections.Generic.List<string>();
                lines.Add("REGION " + report.Summary());
                lines.Add("FRAME " + report.FrameFrom + " " + Rect(report.Frame) + " " + report.FrameNote);
                if (report.Paper.Valid) lines.Add("PAPER " + Rect(report.Paper));
                foreach (string w in report.Warnings) lines.Add("WARN " + w);
                foreach (string t in report.TableNotes) lines.Add("TABLE " + t);
                foreach (ViewRegion v in report.Views)
                {
                    lines.Add("VIEW " + v.Name + " type=" + v.ViewTypeName + " " + v.Classification +
                              " body=" + Rect(v.Body) + " markups=" + Rect(v.Markups) +
                              " dims=" + v.DimensionCount + " outside=" + v.OutsideCount +
                              " d07=" + v.D07Count + " projectionMissing=" + v.ProjectionMissing);
                    lines.Add("  BASIS " + v.Basis);
                    if (v.OutsideObjects.Count > 0)
                        lines.Add("  OUTSIDE " + string.Join(",", v.OutsideObjects.ToArray()));
                }
                string text = string.Join(System.Environment.NewLine, lines.ToArray());
                Console.WriteLine(text);
                if (args.Length > 1) File.WriteAllText(args[1], text, System.Text.Encoding.UTF8);
                return 0;
            }
            catch (Exception exc) { Console.Error.WriteLine(exc.ToString()); return 1; }
            finally { if (doc != null && sw != null) { try { sw.CloseDoc(doc.GetPathName()); } catch (Exception) { } } }
        }

        private static string Rect(RegionRect r)
        {
            if (!r.Valid) return "n/a";
            return "(" + r.Left.ToString("0.0", CultureInfo.InvariantCulture) + "," +
                   r.Bottom.ToString("0.0", CultureInfo.InvariantCulture) + ")-(" +
                   r.Right.ToString("0.0", CultureInfo.InvariantCulture) + "," +
                   r.Top.ToString("0.0", CultureInfo.InvariantCulture) + ")";
        }
    }
}
