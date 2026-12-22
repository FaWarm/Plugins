using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    // P1-C/D 只读探针：列出页/视图/注释 API，并逐页采集比例与避让区候选。
    internal static class PageProbe
    {
        private static readonly string[] Keys = {
            "sheet", "view", "scale", "annot", "bound", "box", "text", "position",
            "activate", "outline", "visible", "table", "title", "type", "size", "saveas"
        };

        private static bool Match(string name)
        {
            foreach (string k in Keys)
                if (name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static void Dump(Type t)
        {
            Console.WriteLine("=== " + t.FullName);
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (MemberInfo m in t.GetMembers(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!Match(m.Name)) continue;
                string sig = m.Name;
                var mi = m as MethodInfo;
                if (mi != null)
                {
                    var ps = new List<string>();
                    foreach (var p in mi.GetParameters()) ps.Add(p.ParameterType.Name + " " + p.Name);
                    sig += "(" + string.Join(", ", ps.ToArray()) + ")";
                }
                names.Add(sig);
            }
            foreach (string n in names) Console.WriteLine("  " + n);
        }

        private static object SafeInvoke(object obj, string name, params object[] args)
        {
            if (obj == null) return null;
            try { return Invoke(obj, name, args); } catch (Exception) { return null; }
        }

        private static object Invoke(object obj, string name, params object[] args)
        {
            MethodInfo mi = null;
            foreach (MethodInfo m in obj.GetType().GetMethods())
                if (m.Name == name && m.GetParameters().Length == args.Length) { mi = m; break; }
            if (mi == null) throw new MissingMethodException(obj.GetType().FullName, name);
            return mi.Invoke(obj, args);
        }

        private static string Str(object v)
        {
            if (v == null) return "null";
            var arr = v as Array;
            if (arr == null) return Convert.ToString(v);
            var s = new List<string>();
            foreach (object x in arr) s.Add(x == null ? "null" : Convert.ToString(x));
            return "[" + string.Join(",", s.ToArray()) + "]";
        }

        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--api")
            {
                Dump(typeof(ISheet));
                Dump(typeof(IView));
                Dump(typeof(IDrawingDoc));
                Dump(typeof(ModelDoc2));
                Dump(typeof(IAnnotation));
                Dump(typeof(ITableAnnotation));
                return 0;
            }
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Usage: PageProbe.exe [--api] <SLDDRW> <out.txt>");
                return 2;
            }
            var lines = new List<string>();
            SolidWorks.Interop.sldworks.ISldWorks sw = null;
            ModelDoc2 doc = null;
            try
            {
                sw = (SolidWorks.Interop.sldworks.ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
                sw.Visible = false;
                int err = 0, warn = 0;
                doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
                if (doc == null) throw new InvalidOperationException("OpenDoc failed " + err + "/" + warn);
                var dd = (DrawingDoc)doc;
                lines.Add("CURRENT " + ((ISheet)dd.GetCurrentSheet()).GetName());
                object[] sheetNames = dd.GetSheetNames() as object[];
                lines.Add("SHEETS " + (sheetNames == null ? "null" : string.Join(",", Array.ConvertAll(sheetNames, x => Convert.ToString(x)))));
                if (sheetNames != null)
                {
                    foreach (string name in sheetNames)
                    {
                        lines.Add("=== SHEET " + name);
                        try
                        {
                            try { dd.ActivateSheet(name); } catch (Exception ex) { lines.Add("  ACTIVATE_ERR " + ex.Message); }
                            ISheet sh = dd.GetCurrentSheet() as ISheet;
                            if (sh == null) { lines.Add("  SHEET_NULL"); continue; }
                            double w = 0, h = 0;
                            sh.GetSize(ref w, ref h);
                            lines.Add("  SIZE " + (w * 1000) + "x" + (h * 1000));
                            object[] views = sh.GetViews() as object[];
                            lines.Add("  VIEWS " + (views == null ? 0 : views.Length));
                            if (views != null)
                            {
                                foreach (object o in views)
                                {
                                    var v = o as IView;
                                    if (v == null) continue;
                                    string txt = "";
                                    try { txt = v.Name; } catch { }
                                    double scale = -1;
                                    try { scale = Convert.ToDouble(v.ScaleDecimal); } catch { }
                                    object ratio = SafeInvoke(v, "get_ScaleRatio");
                                    int useSheet = -1;
                                    try { useSheet = Convert.ToInt32(v.UseSheetScale); } catch { }
                                    int type = -1;
                                    try { type = v.Type; } catch { }
                                    double[] outline = v.GetOutline() as double[];
                                    int annCount = 0;
                                    try { annCount = Convert.ToInt32(Invoke(v, "GetAnnotationCount")); } catch { }
                                    int tableCount = 0;
                                    try { tableCount = v.GetTableAnnotationCount(); } catch { }
                                    lines.Add("  VIEW " + txt + " type=" + type + " scale=" + scale +
                                              " ratio=" + Str(ratio) + " useSheet=" + useSheet +
                                              " ann=" + annCount + " tables=" + tableCount +
                                              " outline=" + Str(outline));
                                    object[] viewAnns = SafeInvoke(v, "GetAnnotations") as object[];
                                    if (viewAnns != null)
                                    {
                                        int shown = 0;
                                        foreach (object ao in viewAnns)
                                        {
                                            var a = ao as IAnnotation;
                                            if (a == null || shown++ >= 3) continue;
                                            string at = "";
                                            try { at = Convert.ToString(SafeInvoke(a, "GetText")); } catch { }
                                            double ah = -1;
                                            try
                                            {
                                                object fmt = a.GetTextFormat(0);
                                                ah = Convert.ToDouble(fmt.GetType().GetProperty("Height").GetValue(fmt, null));
                                            }
                                            catch { }
                                            lines.Add("    VANN " + SafeInvoke(a, "GetName") + " type=" + SafeInvoke(a, "GetType") +
                                                      " pos=" + Str(a.GetPosition()) + " h=" + ah + " text=" + (at ?? "").Replace("\n", " "));
                                        }
                                    }
                                }
                            }
                        object tb = SafeInvoke(sh, "get_TitleBlock");
                        if (tb != null)
                        {
                            lines.Add("  TITLEBLOCK " + tb.GetType().FullName);
                            foreach (MethodInfo m in tb.GetType().GetMethods())
                                if (m.Name.StartsWith("Get") || m.Name.StartsWith("get_"))
                                    lines.Add("    TBAPI " + m.Name);
                        }
                        }
                        catch (Exception ex) { lines.Add("  ERR " + ex.Message); }
                    }
                }
                // 非尺寸注释（符号/文字说明）位置与文本。
                object annsObj = SafeInvoke(dd, "GetAnnotations");
                object[] anns = annsObj as object[];
                lines.Add("DRAWING_ANNOTATIONS " + (anns == null ? 0 : anns.Length));
                if (anns != null)
                {
                    int shown = 0;
                    foreach (object o in anns)
                    {
                        var a = o as IAnnotation;
                        if (a == null || shown++ >= 30) continue;
                        string txt = "";
                        try { txt = Convert.ToString(SafeInvoke(a, "GetText")); } catch { }
                        lines.Add("  ANN " + a.GetName() + " type=" + a.GetType() +
                                  " pos=" + Str(a.GetPosition()) + " text=" + txt.Replace("\n", " "));
                    }
                }
            }
            catch (Exception ex)
            {
                lines.Add("FATAL " + ex);
            }
            finally
            {
                if (doc != null) try { sw.CloseDoc(doc.GetPathName()); } catch { }
            }
            File.WriteAllLines(args[1], lines.ToArray());
            Console.WriteLine(string.Join("\n", lines.GetRange(0, Math.Min(20, lines.Count))));
            return 0;
        }
    }
}
