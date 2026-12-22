using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SwDrawingToolsAddin;

internal static class TableProbe
{
    [STAThread]
    static void Main(string[] args)
    {
        string path = Path.GetFullPath(args[1]);
        File.Copy(args[0], path);
        var sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
        int errors = 0, warnings = 0;
        var doc = sw.OpenDoc6(path, 3, 1, "", ref errors, ref warnings);
        if (doc == null) throw new IOException("OpenDoc6 " + errors);
        try
        {
            var corners = new[] {
                swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_TopLeft,
                swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_TopRight,
                swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_BottomLeft,
                swBOMConfigurationAnchorType_e.swBOMConfigurationAnchor_BottomRight
            };
            var expected = new[] {
                new RegionRect(100,140,160,160), new RegionRect(240,140,300,160),
                new RegionRect(500,160,560,180), new RegionRect(640,160,700,180)
            };
            for (int i = 0; i < corners.Length; i++)
            {
                ITableAnnotation table = doc.Extension.InsertGeneralTableAnnotation(false,
                    .1 + .2 * i, .16, (int)corners[i], "", 3, 3);
                if (table == null) throw new Exception("Insert table failed");
                table.AnchorType = (int)corners[i];
                table.TitleVisible = false;
                for (int col = 0; col < 3; col++) table.SetColumnWidth(col, .030, 0);
                for (int row = 0; row < 3; row++) table.SetRowHeight(row, .010, 0);
                table.set_RowHidden(2, true);
                table.set_ColumnHidden(2, true);
                table.GetAnnotation().SetPosition(.1 + .2 * i, .16, 0);
            }
            if (!doc.Save3(1, ref errors, ref warnings)) throw new IOException("Save3 " + errors);
            var report = new DrawingRegionService(sw).Scan(new RegionOptions());
            Console.WriteLine(string.Join(System.Environment.NewLine, report.TableNotes));
            foreach (RegionRect zone in expected)
                if (!report.TableZones.Any(found =>
                    Math.Abs(zone.Left - found.Left) < .001 && Math.Abs(zone.Right - found.Right) < .001 &&
                    Math.Abs(zone.Bottom - found.Bottom) < .001 && Math.Abs(zone.Top - found.Top) < .001))
                    throw new Exception("Missing expected rectangle at " + zone.Left + "," + zone.Bottom);
            Console.WriteLine("PASS: 4 anchors, hidden row/column, 0.001 mm");
        }
        finally { sw.CloseDoc(path); }
    }
}


