using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>P1-B 只读探针：输出 IDisplayData API 与实图文字/线段/圆弧数据。</summary>
    internal static class TextProbe
    {
        internal static int Main(string[] args)
        {
            if (args.Length >= 1 && args[0] == "--api") { DumpApi(); return 0; }
            if (args.Length < 1) { Console.Error.WriteLine("Usage: TextProbe.exe [--api] <SLDDRW>"); return 2; }
            return Scan(args[0]);
        }

        private static void DumpApi()
        {
            var types = new List<Type> {
                typeof(IDisplayDimension), typeof(IDisplayData), typeof(TextFormat),
                typeof(IAnnotation), typeof(IEdge), typeof(ICurve)
            };
            var all = new List<Type>(types);
            foreach (Type seed in new List<Type>(types))
                foreach (Type it in seed.GetInterfaces()) if (!all.Contains(it)) all.Add(it);
            foreach (Type t in all)
            {
                Console.WriteLine("=== " + t.FullName);
                foreach (MethodInfo m in t.GetMethods().OrderBy(x => x.Name))
                    if (m.Name.Contains("Text") || m.Name.Contains("Line") || m.Name.Contains("Arc") ||
                        m.Name.Contains("Point") || m.Name.Contains("Box") || m.Name.Contains("Angle") ||
                        m.Name.Contains("Height") || m.Name.Contains("Width") || m.Name.Contains("Display") ||
                        m.Name.Contains("Curve") || m.Name.Contains("Type"))
                        Console.WriteLine("  " + m);
            }
        }

        private static object Invoke(object target, string name, params object[] args)
        {
            try
            {
                MethodInfo m = target.GetType().GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
                if (m == null) return null;
                return m.Invoke(target, args);
            }
            catch (Exception e) { return "ERR:" + e.Message; }
        }

        private static string Show(object value)
        {
            if (value == null) return "null";
            if (value is string) return (string)value;
            if (value is double[]) return "[" + string.Join(",", ((double[])value).Select(x => x.ToString("F4", CultureInfo.InvariantCulture))) + "]";
            if (value is object[]) return "{" + string.Join(";", ((object[])value).Select(Show)) + "}";
            if (value.GetType().IsPrimitive) return Convert.ToString(value, CultureInfo.InvariantCulture);
            return value.GetType().Name;
        }

        private static int Scan(string path)
        {
            SldWorks sw = (SldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            int err = 0, warn = 0;
            ModelDoc2 doc = sw.OpenDoc6(path, (int)swDocumentTypes_e.swDocDRAWING, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
            if (doc == null) { Console.Error.WriteLine("OpenDoc failed " + err + "/" + warn); return 4; }
            DrawingDoc dd = doc as DrawingDoc;
            IView view = dd.IGetFirstView();
            int guard = 0, shown = 0;
            while (view != null && guard++ < 40 && shown < 8)
            {
                object dimsObj = null;
                try { dimsObj = view.GetDisplayDimensions(); } catch (Exception) { }
                foreach (object obj in dimsObj as object[] ?? new object[0])
                {
                    IDisplayDimension dim = obj as IDisplayDimension;
                    if (dim == null) continue;
                    IAnnotation ann = dim.GetAnnotation() as IAnnotation;
                    if (ann == null || ann.Visible != (int)swAnnotationVisibilityState_e.swAnnotationVisible) continue;
                    Console.WriteLine("DIM " + ann.GetName() + " TYPE=" + dim.Type2 + " POS=" + Show(ann.GetPosition()));
                    object data = Invoke(ann, "GetDisplayData");
                    if (data == null) data = Invoke(dim, "GetDisplayData");
                    if (data == null) data = dim.IGetDisplayData();
                    Console.WriteLine("  DISPLAY " + Show(data));
                    if (data != null)
                    {
                        int texts = Convert.ToInt32(Invoke(data, "GetTextCount") ?? 0);
                        int lines = Convert.ToInt32(Invoke(data, "GetLineCount") ?? 0);
                        int arcs = Convert.ToInt32(Invoke(data, "GetArcCount") ?? 0);
                        Console.WriteLine("  COUNT texts=" + texts + " lines=" + lines + " arcs=" + arcs);
                        for (int i = 0; i < Math.Min(texts, 5); i++)
                        {
                            Console.WriteLine("  TEXT[" + i + "] " + Show(Invoke(data, "GetTextAtIndex", i)) +
                                " ANG=" + Show(Invoke(data, "GetTextAngleAtIndex", i)) +
                                " H=" + Show(Invoke(data, "GetTextHeightAtIndex", i)) +
                                " POS=" + Show(Invoke(data, "GetTextPositionAtIndex", i)) +
                                " BOX=" + Show(Invoke(data, "GetTextInBoxWidthAtIndex", i)) + "x" +
                                Show(Invoke(data, "GetTextInBoxHeightAtIndex", i)));
                        }
                        for (int i = 0; i < Math.Min(lines, 3); i++)
                            Console.WriteLine("  LINE[" + i + "] " + Show(Invoke(data, "GetLineAtIndex3", i)));
                        for (int i = 0; i < Math.Min(arcs, 3); i++)
                            Console.WriteLine("  ARC[" + i + "] " + Show(Invoke(data, "GetArcAtIndex", i)));
                    }
                    if (++shown >= 8) break;
                }
                try { view = view.IGetNextView(); } catch (Exception) { view = null; }
            }
            sw.CloseDoc(path);
            return 0;
        }
    }
}
