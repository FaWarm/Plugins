using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>
    /// Read-only region probe: sheet size, view outlines and out-of-sheet annotation
    /// positions. Usage: RegionProbe.exe [--api] &lt;SLDDRW&gt;. Never saves documents.
    /// </summary>
    public static class RegionProbe
    {
        public static int Main(string[] args)
        {
            if (args.Length >= 1 && args[0] == "--api") { DumpApi(); return 0; }
            if (args.Length < 1)
            {
                Console.Error.WriteLine("Usage: RegionProbe.exe [--api] <SLDDRW>");
                return 2;
            }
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
                DrawingDoc dd = doc as DrawingDoc;
                Sheet sheet = dd.GetCurrentSheet() as Sheet;
                double w = 0, h = 0;
                sheet.GetSize(ref w, ref h);
                w *= 1000; h *= 1000;
                Console.WriteLine("SHEET " + F(w) + " " + F(h));
                Console.WriteLine("SHEETFORMAT " + sheet.SheetFormatVisible);
                try { Console.WriteLine("FORMATNAME " + sheet.GetSheetFormatName()); }
                catch (Exception ex) { Console.WriteLine("FORMATNAME_ERR " + ex.Message); }
                IView view = dd.GetFirstView() as IView;
                int idx = 0;
                while (view != null && idx < 100)
                {
                    string name = "";
                    try { name = view.Name; } catch (Exception) { }
                    double[] outline = Outline(view);
                    int type = -1;
                    try { type = view.Type; } catch (Exception) { }
                    string os = outline == null ? "null" :
                        F(outline[0]) + " " + F(outline[1]) + " " + F(outline[2]) + " " + F(outline[3]);
                    Console.WriteLine("VIEW " + idx + " " + name + " type=" + type + " outline=" + os);
                    if (idx < 5)
                    {
                        double[] rawAll = view.GetOutline() as double[];
                        Console.WriteLine("  RAW " + (rawAll == null ? "null" : "[" + string.Join(",", Array.ConvertAll(rawAll, F)) + "]"));
                        try
                        {
                            double[] pos = ((View)view).Position as double[];
                            Console.WriteLine("  POS " + (pos == null ? "null" : "[" + string.Join(",", Array.ConvertAll(pos, F)) + "]"));
                        }
                        catch (Exception ex) { Console.WriteLine("  POS_ERR " + ex.Message); }
                    }
                    object dimsObj = null;
                    try { dimsObj = view.GetDisplayDimensions(); } catch (Exception) { }
                    object[] dims = dimsObj as object[];
                    if (dims != null)
                    {
                        foreach (object obj in dims)
                        {
                            IDisplayDimension dd2 = obj as IDisplayDimension;
                            if (dd2 == null) continue;
                            IAnnotation ann = dd2.GetAnnotation() as IAnnotation;
                            if (ann == null) continue;
                            double[] p = ann.GetPosition() as double[];
                            if (p == null || p.Length < 2) continue;
                            double x = p[0] * 1000, y = p[1] * 1000;
                            if (x >= 5 && y >= 5 && x <= w - 5 && y <= h - 5) continue;
                            string nm = "";
                            try { nm = ann.GetName(); } catch (Exception) { }
                            string text = "";
                            try { text = (string)dd2.GetTextFormat(); } catch (Exception) { }
                            Console.WriteLine("  OUT " + nm + " '" + text + "' at " + F(x) + " " + F(y));
                        }
                    }
                    idx++;
                    view = view.GetNextView() as IView;
                }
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
                    try { sw.CloseDoc(doc.GetPathName()); } catch (Exception) { }
                }
            }
        }

        private static void DumpApi()
        {
            var types = new List<Type> { typeof(Sheet), typeof(View), typeof(DrawingDoc), typeof(Sketch), typeof(SketchSegment), typeof(TableAnnotation), typeof(SketchLine), typeof(IAnnotation) };
            foreach (Type seed in new List<Type>(types))
                foreach (Type it in seed.GetInterfaces()) if (!types.Contains(it)) types.Add(it);
            foreach (Type t in types)
            {
                Console.WriteLine("=== " + t.FullName);
                var names = new List<string>();
                foreach (MethodInfo m in t.GetMethods())
                {
                    string n = m.Name;
                    if (n.StartsWith("get_") || n.StartsWith("set_")) continue;
                    if (n.IndexOf("Outline") < 0 && n.IndexOf("Position") < 0 &&
                        n.IndexOf("Size") < 0 && n.IndexOf("Format") < 0 &&
                        n.IndexOf("Title") < 0 && n.IndexOf("Table") < 0 &&
                        n.IndexOf("Sketch") < 0 && n.IndexOf("Visible") < 0 &&
                        n.IndexOf("Scale") < 0 && n.IndexOf("Type") < 0) continue;
                    var ps = new List<string>();
                    foreach (ParameterInfo p in m.GetParameters())
                        ps.Add(p.ParameterType.Name + " " + p.Name + (p.IsOut ? " out" : ""));
                    names.Add("  " + n + "(" + string.Join(", ", ps.ToArray()) + ")");
                }
                names.Sort();
                foreach (string s in names) Console.WriteLine(s);
            }
        }

        private static double[] Outline(IView view)
        {
            double[] raw = view.GetOutline() as double[];
            if (raw == null || raw.Length < 2) return null;
            if (raw.Length < 4) return new[] { raw[0] * 1000, raw[1] * 1000, 0, 0 };
            if (raw.Length < 6) return new[] { raw[0] * 1000, raw[1] * 1000, raw[2] * 1000, raw[3] * 1000 };
            return new[] { raw[0] * 1000, raw[1] * 1000, raw[3] * 1000, raw[4] * 1000 };
        }

        private static string F(double v)
        {
            return v.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
