using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>Read-only probe for template frame sketch and table annotation geometry.</summary>
    public static class TemplateProbe
    {
        public static int Main(string[] args)
        {
            if (args.Length < 1) { Console.Error.WriteLine("Usage: TemplateProbe.exe <SLDDRW>"); return 2; }
            ISldWorks sw = null;
            ModelDoc2 doc = null;
            try
            {
                sw = Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application")) as ISldWorks;
                int e = 0, w = 0;
                doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING, 1, "", ref e, ref w);
                if (doc == null) throw new Exception("open failed " + e + "/" + w);
                DrawingDoc dd = doc as DrawingDoc;
                Sheet sheet = dd.GetCurrentSheet() as Sheet;
                Sketch sk = sheet.GetTemplateSketch() as Sketch;
                Console.WriteLine("TEMPLATE_SKETCH " + (sk == null ? "null" : "ok"));
                if (sk != null)
                {
                    object segsObj = sk.GetSketchSegments();
                    object[] segs = segsObj as object[];
                    Console.WriteLine("SEGMENTS " + (segs == null ? "null" : segs.Length.ToString()));
                    if (segs != null)
                    {
                        for (int i = 0; i < Math.Min(6, segs.Length); i++)
                        {
                            object seg = segs[i];
                            Console.WriteLine("  SEG " + i + " " + (seg == null ? "null" : seg.GetType().FullName));
                            try { Console.WriteLine("    SEGTYPE=" + ((ISketchSegment)seg).GetType()); }
                            catch (Exception ex) { Console.WriteLine("    SEGTYPE_ERR " + ex.Message); }
                            try
                            {
                                SketchLine line = seg as SketchLine;
                                if (line != null)
                                {
                                    object p1 = line.GetStartPoint();
                                    object p2 = line.GetEndPoint();
                                    Console.WriteLine("    LINE " + Str(p1) + " -> " + Str(p2));
                                }
                                else Console.WriteLine("    NOT_LINE");
                            }
                            catch (Exception ex) { Console.WriteLine("    LINE_ERR " + ex.Message); }
                        }
                    }
                }
                IView view = dd.GetFirstView() as IView;
                while (view != null)
                {
                    object tablesObj = null;
                    try { tablesObj = view.GetTableAnnotations(); } catch (Exception) { }
                    object[] tables = tablesObj as object[];
                    if (tables != null && tables.Length > 0)
                    {
                        Console.WriteLine("TABLES " + view.Name + " count=" + tables.Length);
                        foreach (object t in tables)
                        {
                            IAnnotation a = t as IAnnotation;
                            if (a == null) continue;
                            try
                            {
                                double[] p = a.GetPosition() as double[];
                                Console.WriteLine("  TABLE at " + (p == null ? "null" : "[" + string.Join(",", Array.ConvertAll(p, F)) + "]"));
                            }
                            catch (Exception ex) { Console.WriteLine("  TABLE_POS_ERR " + ex.Message); }
                        }
                    }
                    view = view.GetNextView() as IView;
                }
                return 0;
            }
            catch (Exception exc) { Console.Error.WriteLine(exc.ToString()); return 1; }
            finally { if (doc != null && sw != null) { try { sw.CloseDoc(doc.GetPathName()); } catch (Exception) { } } }
        }

        private static string Str(object o)
        {
            if (o == null) return "null";
            double[] a = o as double[];
            if (a != null) return "[" + string.Join(",", Array.ConvertAll(a, F)) + "]";
            return Convert.ToString(o);
        }

        private static string F(double v) { return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }
    }
}
