using System;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

/// <summary>诊断：对已打开的图纸执行单类只读查询后保存，定位哪类 COM 查询导致保存后的图纸丢失视图几何。</summary>
internal static class ApiProbe
{
    private static int Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("usage: ApiProbe <file> <mode>"); return 2; }
        string file = Path.GetFullPath(args[0]);
        string mode = args[1];
        if (mode == "methods")
        {
            foreach (System.Reflection.MethodInfo mi in typeof(IView).GetMethods())
                if (                    mi.Name.IndexOf("PolyLinesAndCurves", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mi.Name.IndexOf("GetPolylines7", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mi.Name.IndexOf("DisplayData", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var ps = mi.GetParameters();
                    string sig = "";
                    foreach (var p in ps) sig += p.ParameterType.Name + " " + p.Name + (p.IsOut ? "(out)" : "") + ", ";
                    Console.WriteLine("  IView." + mi.Name + "(" + sig + ") -> " + mi.ReturnType.Name);
                }
            return 0;
        }
        ISldWorks sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
        ModelDoc2 doc = sw.ActiveDoc as ModelDoc2;
        if (doc == null) { Console.Error.WriteLine("no active doc"); return 1; }
        DrawingDoc dd = doc as DrawingDoc;
        long before = new FileInfo(file).Length;
        int views = 0, anns = 0, polys = 0, disp = 0;
        try
        {
            if (mode == "scratchtest" && args.Length >= 3)
            {
                string scratch = Path.GetFullPath(args[2]);
                int oe = 0, ow = 0;
                string livePath = doc.GetPathName();
                ModelDoc2 sdoc = sw.OpenDoc6(scratch, (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref oe, ref ow);
                Console.WriteLine("SCRATCH_OPEN=" + (sdoc != null) + " err=" + oe + " active=" + ((ModelDoc2)sw.ActiveDoc).GetPathName());
                DrawingDoc sd = sdoc as DrawingDoc;
                long total = 0;
                IView sv = sd.IGetFirstView();
                int n = 0;
                while (sv != null)
                {
                    try { object d; sv.GetPolylines7((short)swCrossHatchFilter_e.swCrossHatchExclude, out d); double[] p = d as double[]; if (p != null) total += p.Length; } catch { }
                    n++;
                    sv = sv.IGetNextView();
                }
                bool dirty = false;
                try { dirty = sdoc.GetSaveFlag(); } catch { }
                Console.WriteLine("SCRATCH views=" + n + " total=" + total + " dirty=" + dirty);
                if (dirty)
                {
                    int se = 0, sw2 = 0;
                    bool sok = sdoc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref se, ref sw2);
                    Console.WriteLine("SCRATCH_SAVE ok=" + sok + " err=" + se + " size=" + new FileInfo(scratch).Length);
                }
                sw.CloseDoc(scratch);
                int ae = 0;
                object act = sw.ActivateDoc3(livePath, false, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, ref ae);
                ModelDoc2 live = sw.ActiveDoc as ModelDoc2;
                Console.WriteLine("REACTIVATE ok=" + (act != null) + " err=" + ae + " active=" + (live == null ? "none" : live.GetPathName()));
                if (live != null)
                {
                    int e2 = 0, w2 = 0;
                    bool ok2 = live.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e2, ref w2);
                    Console.WriteLine("LIVE_SAVE ok=" + ok2 + " err=" + e2 + " size=" + new FileInfo(livePath).Length);
                }
                return 0;
            }
            if (mode == "compare")
            {
                IView v = dd.IGetFirstView();
                int viewsCmp = 0, eq = 0, diff = 0;
                long len7 = 0, lenPc = 0;
                while (v != null)
                {
                    object d7; v.GetPolylines7((short)swCrossHatchFilter_e.swCrossHatchExclude, out d7);
                    object dpc = v.GetPolyLinesAndCurves((short)swCrossHatchFilter_e.swCrossHatchExclude);
                    double[] a = d7 as double[];
                    double[] b = dpc as double[];
                    viewsCmp++;
                    if (a != null) len7 += a.Length;
                    if (b != null) lenPc += b.Length;
                    if (a != null && b != null && a.Length == b.Length)
                    {
                        bool same = true;
                        for (int i = 0; i < a.Length; i++)
                            if (Math.Abs(a[i] - b[i]) > 1e-9) { same = false; break; }
                        if (same) eq++; else diff++;
                        Console.WriteLine("  " + v.GetName2() + " len=" + a.Length + " same=" + same +
                            (same ? "" : " a0=" + a[0] + " b0=" + b[0]));
                    }
                    else
                    {
                        diff++;
                        Console.WriteLine("  " + v.GetName2() + " TYPES d7=" + (d7 == null ? "null" : d7.GetType().FullName) +
                            " dpc=" + (dpc == null ? "null" : dpc.GetType().FullName) +
                            " len7=" + (a == null ? -1 : a.Length) + " lenpc=" + (b == null ? -1 : b.Length));
                    }
                    v = v.IGetNextView();
                }
                Console.WriteLine("COMPARE views=" + viewsCmp + " eq=" + eq + " diff=" + diff + " len7=" + len7 + " lenPc=" + lenPc);
                return 0;
            }
            if (mode == "sheets")
            {
                object[] names = dd.GetSheetNames() as object[];
                string cur = ((ISheet)dd.GetCurrentSheet()).GetName();
                if (names != null)
                    foreach (object o in names)
                    {
                        string n = Convert.ToString(o);
                        dd.ActivateSheet(n);
                    }
                dd.ActivateSheet(cur);
                Console.WriteLine("sheets=" + (names == null ? 0 : names.Length) + " restored=" + cur);
            }
            else if (mode == "views")
            {
                IView v = dd.IGetFirstView();
                while (v != null)
                {
                    views++;
                    try { double[] o = v.GetOutline() as double[]; } catch { }
                    try { double[] x = v.GetXform() as double[]; } catch { }
                    v = v.IGetNextView();
                }
            }
            else if (mode == "polylines" || mode.StartsWith("polylines_"))
            {
                IView v = dd.IGetFirstView();
                while (v != null)
                {
                    try
                    {
                        object data;
                        v.GetPolylines7((short)swCrossHatchFilter_e.swCrossHatchExclude, out data);
                        double[] p = data as double[];
                        if (p != null) polys += p.Length;
                    }
                    catch (Exception) { }
                    v = v.IGetNextView();
                }
            }
            else if (mode == "anns")
            {
                IView v = dd.IGetFirstView();
                while (v != null)
                {
                    object[] arr = v.GetAnnotations() as object[];
                    if (arr != null)
                        foreach (object o in arr)
                        {
                            IAnnotation a = o as IAnnotation;
                            if (a != null) anns++;
                        }
                    v = v.IGetNextView();
                }
            }
            else if (mode == "displaydata")
            {
                IView v = dd.IGetFirstView();
                while (v != null)
                {
                    object[] arr = v.GetAnnotations() as object[];
                    if (arr != null)
                        foreach (object o in arr)
                        {
                            IAnnotation a = o as IAnnotation;
                            if (a == null) continue;
                            try
                            {
                                DisplayData d = a.IGetDisplayData();
                                if (d != null) disp++;
                            }
                            catch (Exception) { }
                        }
                    v = v.IGetNextView();
                }
            }
            else if (mode == "polycurves" || mode == "polycurves_save")
            {
                IView v = dd.IGetFirstView();
                while (v != null)
                {
                    try
                    {
                        object data = v.GetPolyLinesAndCurves((short)swCrossHatchFilter_e.swCrossHatchExclude);
                        Array arr = data as Array;
                        if (arr != null) polys += arr.Length;
                    }
                    catch (Exception ex) { Console.WriteLine("PC_ERR " + v.GetName2() + " " + ex.Message); }
                    v = v.IGetNextView();
                }
                Console.WriteLine("polycurves total=" + polys);
                int e9 = 0, w9 = 0;
                bool ok9 = doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e9, ref w9);
                Console.WriteLine("SAVE ok=" + ok9 + " err=" + e9 + " after=" + new FileInfo(file).Length);
                return 0;
            }
            else if (mode == "polylines_inc" || mode == "polylines_all")
            {
                short filter = mode == "polylines_inc"
                    ? (short)swCrossHatchFilter_e.swCrossHatchInclude
                    : (short)swCrossHatchFilter_e.swCrossHatchExclude;
                Console.WriteLine("FILTER=" + filter);
                IView v = dd.IGetFirstView();
                while (v != null)
                {
                    try
                    {
                        object data;
                        v.GetPolylines7(filter, out data);
                        double[] p = data as double[];
                        if (p != null) polys += p.Length;
                    }
                    catch (Exception) { }
                    v = v.IGetNextView();
                }
                Console.WriteLine("polys=" + polys);
                int e8 = 0, w8 = 0;
                bool ok8 = doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e8, ref w8);
                Console.WriteLine("SAVE ok=" + ok8 + " err=" + e8 + " after=" + new FileInfo(file).Length);
                return 0;
            }
            else if (mode == "annpos")
            {
                IView v = dd.IGetFirstView();
                while (v != null)
                {
                    object[] arr = v.GetAnnotations() as object[];
                    if (arr != null)
                        foreach (object o in arr)
                        {
                            IAnnotation a = o as IAnnotation;
                            if (a == null) continue;
                            try { double[] p = a.GetPosition() as double[]; } catch { }
                        }
                    v = v.IGetNextView();
                }
            }
            Console.WriteLine("MODE=" + mode + " views=" + views + " anns=" + anns + " polys=" + polys + " disp=" + disp);
            if (mode.StartsWith("polylines_"))
            {
                string act = mode.Substring("polylines_".Length);
                if (act == "redraw") doc.GraphicsRedraw2();
                else if (act == "rebuild") doc.EditRebuild3();
                else if (act == "force") doc.ForceRebuild3(false);
                else if (act == "zoomfit") doc.ViewZoomtofit2();
                else if (act == "rebuild-redraw") { doc.EditRebuild3(); doc.GraphicsRedraw2(); }
                Console.WriteLine("ACTION=" + act);
            }
            if (mode == "methods")
            {
                foreach (System.Reflection.MethodInfo mi in typeof(IView).GetMethods())
                    if (mi.Name.IndexOf("Polyline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mi.Name.IndexOf("Display", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mi.Name.IndexOf("Hatch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mi.Name.IndexOf("Visible", StringComparison.OrdinalIgnoreCase) >= 0)
                        Console.WriteLine("  IView." + mi.Name);
                return 0;
            }
            int e = 0, w = 0;
            bool ok = doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e, ref w);
            Console.WriteLine("SAVE ok=" + ok + " err=" + e + " before=" + before + " after=" + new FileInfo(file).Length);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("ERR " + ex); return 1; }
    }
}
