using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    // 为 P1-D 构造两页测试副本，并验证逐页扫描恢复活动页。只写测试副本，不动原件。
    internal static class MultiSheetProbe
    {
        private static object Invoke(object obj, string name, params object[] args)
        {
            MethodInfo mi = null;
            var types = new List<Type> { obj.GetType() };
            types.AddRange(obj.GetType().GetInterfaces());
            foreach (Type t in types)
                foreach (MethodInfo m in t.GetMethods())
                    if (m.Name == name && m.GetParameters().Length == args.Length) { mi = m; break; }
            if (mi == null) throw new MissingMethodException(obj.GetType().FullName, name);
            return mi.Invoke(obj, args);
        }

        private static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.Error.WriteLine("Usage: MultiSheetProbe.exe <src.SLDDRW> <dst.SLDDRW> <report.txt>");
                return 2;
            }
            var lines = new List<string>();
            ModelDoc2 doc = null;
            SolidWorks.Interop.sldworks.ISldWorks sw = null;
            try
            {
                sw = (SolidWorks.Interop.sldworks.ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
                int err = 0, warn = 0;
                doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
                if (doc == null) throw new InvalidOperationException("OpenDoc failed " + err + "/" + warn);
                var dd = (DrawingDoc)doc;
                string before = DimLayoutService.CurrentSheet(doc);
                dd.NewSheet("P1D-Sheet2", (short)8, (short)0, 0.2, 0.2);
                lines.Add("ADD_SHEET ok");
                dd.ActivateSheet(before);
                int e2 = 0, w2 = 0;
                bool saved = false;
                for (int n = 2; n <= 10 && !saved; n++)
                {
                    object[] a = new object[n];
                    a[0] = args[1];
                    try { saved = Convert.ToBoolean(Invoke(doc, "SaveAs3", a)); }
                    catch (Exception) { }
                }
                lines.Add("SAVE_AS " + saved);
                sw.CloseDoc(doc.GetPathName());
                doc = null;

                doc = sw.OpenDoc6(args[1], (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref e2, ref w2);
                if (doc == null) throw new InvalidOperationException("Reopen failed " + e2 + "/" + w2);
                var pages = new PageScopeService(sw, new DimLayoutService(sw));
                PageReport scan = pages.Scan(new PageScopeSpec { Scope = "全部页" });
                lines.Add("SCAN " + scan.Summary());
                foreach (SheetPageInfo s in scan.Sheets)
                    lines.Add("SHEET " + s.Name + " " + s.WidthMm + "x" + s.HeightMm +
                              " scale=" + PageRules.ScaleText(s.SheetScale) +
                              " views=" + s.ViewCount + " detail=" + s.DetailViews.Count);
                lines.Add("DONE");
            }
            catch (Exception ex) { lines.Add("FATAL " + ex); }
            finally
            {
                if (doc != null) try { sw.CloseDoc(doc.GetPathName()); } catch { }
            }
            File.WriteAllLines(args[2], lines.ToArray());
            Console.WriteLine(string.Join("\n", lines));
            return lines.Exists(l => l.StartsWith("FATAL")) ? 1 : 0;
        }
    }
}
