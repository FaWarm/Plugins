using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

/// <summary>只读诊断：列出图纸视图名称/类型/比例/位置/轮廓尺寸，以及图纸幅面与图框外视图。</summary>
internal static class ViewInfoProbe
{
    private static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length < 1) { Console.Error.WriteLine("Usage: ViewInfoProbe <SLDDRW> [outFile]"); return 2; }
        var lines = new List<string>();
        SolidWorks.Interop.sldworks.ISldWorks sw = null;
        ModelDoc2 doc = null;
        try
        {
            sw = (SolidWorks.Interop.sldworks.ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            int err = 0, warn = 0;
            doc = sw.OpenDoc6(Path.GetFullPath(args[0]), (int)swDocumentTypes_e.swDocDRAWING,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent | (int)swOpenDocOptions_e.swOpenDocOptions_ReadOnly,
                "", ref err, ref warn);
            if (doc == null) throw new InvalidOperationException("OpenDoc failed " + err + "/" + warn);
            DrawingDoc dd = doc as DrawingDoc;
            if (dd == null) throw new InvalidOperationException("not drawing");
            object[] sheets = dd.GetSheetNames() as object[];
            if (sheets != null)
            {
                foreach (string name in sheets)
                {
                    string sheetName = name as string;
                    dd.ActivateSheet(sheetName);
                    ISheet sheet = dd.GetCurrentSheet() as ISheet;
                    double w = 0, h = 0;
                    try { sheet.GetSize(ref w, ref h); } catch { }
                    lines.Add("SHEET " + sheetName + " " + F(w * 1000) + "x" + F(h * 1000) + "mm");
                    object[] views = null;
                    try { views = sheet.GetViews() as object[]; } catch { }
                    if (views == null) continue;
                    foreach (object obj in views)
                    {
                        IView view = obj as IView;
                        if (view == null) continue;
                        string vn = ""; int vt = -1; double scale = -1; int useSheet = 0; bool vis = false;
                        double[] outline = null;
                        try { vn = view.Name; } catch { }
                        try { vt = view.Type; } catch { }
                        try { scale = view.ScaleDecimal; } catch { }
                        try { useSheet = view.UseSheetScale; } catch { }
                        try { vis = view.GetVisible(); } catch { }
                        try { outline = ToDoubles(view.GetOutline()); } catch { }
                        string o = outline != null && outline.Length >= 4
                            ? F(outline[0] * 1000) + "," + F(outline[1] * 1000) + "," + F(outline[2] * 1000) + "," + F(outline[3] * 1000)
                            : "?";
                        lines.Add("  VIEW name=" + vn + " type=" + vt + " scale=" + F(scale) +
                                  " useSheet=" + useSheet + " visible=" + vis + " outline(mm)=" + o);
                    }
                }
            }
            lines.Add("DONE");
        }
        catch (Exception ex) { lines.Add("FATAL " + ex); }
        finally { if (doc != null) try { sw.CloseDoc(doc.GetPathName()); } catch { } }
        string text = string.Join("\n", lines);
        if (args.Length > 1) File.WriteAllText(args[1], text, new UTF8Encoding(false));
        Console.WriteLine(text);
        return 0;
    }

    private static double[] ToDoubles(object value)
    {
        if (value == null) return null;
        double[] arr = value as double[];
        if (arr != null) return arr;
        Array a = value as Array;
        if (a == null) return null;
        var list = new List<double>();
        foreach (object o in a) list.Add(Convert.ToDouble(o, CultureInfo.InvariantCulture));
        return list.ToArray();
    }
}
