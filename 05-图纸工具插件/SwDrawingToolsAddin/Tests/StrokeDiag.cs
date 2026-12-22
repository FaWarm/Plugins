using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SwDrawingToolsAddin;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>只读诊断：导出每视图每个尺寸的实际文字框/线段/投影线压线判定，供场景穷举。</summary>
    public static class StrokeDiag
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static MethodInfo _readGeometry, _readProjection;
        private static MethodInfo _hitsText, _hitsLine;

        private static string F(double v) { return v.ToString("0.###", Inv); }
        private static string Arr(double[] a)
        {
            if (a == null) return "null";
            var s = new string[a.Length];
            for (int i = 0; i < a.Length; i++) s[i] = F(a[i]);
            return "[" + string.Join(",", s) + "]";
        }

        private static object InvokeStatic(Type t, string name, params object[] args)
        {
            MethodInfo m = t.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) throw new MissingMethodException(t.FullName + "." + name);
            return m.Invoke(null, args);
        }

        private static string InvokeString(object target, Type t, string name, params object[] args)
        {
            MethodInfo m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) throw new MissingMethodException(t.FullName + "." + name);
            return m.Invoke(target, args) as string;
        }

        public static int Main(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("Usage: StrokeDiag.exe <copy.slddrw> <out.txt>"); return 2; }
            string path = Path.GetFullPath(args[0]);
            var log = new List<string>();
            var types = typeof(DimItem).Assembly;
            Type reader = types.GetType("SwDrawingToolsAddin.DrawingDimensionReader");
            Type geomReader = types.GetType("SwDrawingToolsAddin.TextGeometryReader");
            if (reader == null || geomReader == null) throw new Exception("types missing");
            _readGeometry = geomReader.GetMethod("Read", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Type service = typeof(DimLayoutService);
            _readProjection = service.GetMethod("ReadProjection", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Type spaceType = typeof(LayoutSpace);
            _hitsText = spaceType.GetMethod("HitsText", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _hitsLine = spaceType.GetMethod("HitsLine", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo outline = reader.GetMethod("OutlineMm", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo read = reader.GetMethod("Read", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

            ISldWorks sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            string before = "";
            try { before = ((ModelDoc2)sw.ActiveDoc).GetPathName(); } catch (Exception) { }
            int err = 0, warn = 0;
            ModelDoc2 doc = sw.OpenDoc6(path, (int)swDocumentTypes_e.swDocDRAWING,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
            if (doc == null) { Console.Error.WriteLine("Open failed " + err + "/" + warn); return 3; }
            try
            {
                var options = new LayoutOptions();
                options.GapMm = 4; options.TextHeightMm = 3.5; options.MaxMoveMm = 15;
                double textH = options.TextHeightMm;
                object dimsOut;
                IView view = ((DrawingDoc)doc).IGetFirstView();
                int guard = 0;
                while (view != null && guard++ < 80)
                {
                    string viewName = "";
                    try { viewName = view.Name; } catch (Exception) { viewName = "view" + guard; }
                    double[] outline = (double[])outline.Invoke(null, new object[] { view });
                    var space = new LayoutSpace();
                    try { _readProjection.Invoke(null, new object[] { view, space }); } catch (Exception) { }
                    view.GetDisplayDimensions();
                    object[] dims = null;
                    try { dims = view.GetDisplayDimensions() as object[]; } catch (Exception) { }
                    int count = dims == null ? 0 : dims.Length;
                    log.Add("=== VIEW " + viewName + " outline=" + Arr(outline) + " dims=" + count + " projSegments=" + space.SegmentCount);
                    if (count > 0)
                    {
                        var items = (List<DimItem>)read.Invoke(null, new object[] { dims, viewName, textH, true });
                        foreach (DimItem item in items)
                        {
                            if (item.Annotation == null) continue;
                            bool visible = false;
                            try { visible = item.Annotation.Visible == (int)swAnnotationVisibilityState_e.swAnnotationVisible; } catch (Exception) { }
                            item.Side = CheckRules.Side(item, outline);
                            TextGeometry g = (TextGeometry)_readGeometry.Invoke(null, new object[] { item.DisplayDimension, item, textH, item.Side });
                            var line = new System.Text.StringBuilder();
                            line.Append("DIM " + item.Name + " text=" + (item.Text ?? "").Replace("\n", "\\n").Replace("\r", "") +
                                " type=" + item.TypeName + " visible=" + visible + " hidden=" + item.Hidden + " offset=" + item.OldOffsetText +
                                " pos=" + F(item.OldX) + "," + F(item.OldY) + " wEstim=" + F(item.WidthM) + " side=" + item.Side);
                            log.Add(line.ToString());
                            for (int ti = 0; ti < g.Texts.Count; ti++)
                            {
                                TextRect r = g.Texts[ti];
                                double[] b = r.Bounds();
                                string hitProjActual = "", hitProjEst = "";
                                try
                                {
                                    bool hit = (bool)_hitsText.Invoke(space, new object[] { r });
                                    hitProjActual = hit ? "PROJ_HIT" : "";
                                }
                                catch (Exception ex) { hitProjActual = "ERR:" + ex.InnerException; }
                                double hw = item.Side == "左" || item.Side == "右" ? textH / 2 : Math.Max(item.WidthM, textH) / 2;
                                double hh = item.Side == "左" || item.Side == "右" ? Math.Max(item.WidthM, textH) / 2 : textH / 2;
                                try
                                {
                                    bool hit = (bool)_hitsLine.Invoke(space, new object[] { item.OldX, item.OldY, hw * .75, hh * .75 });
                                    hitProjEst = hit ? "PROJ_EST_HIT" : "";
                                }
                                catch (Exception ex) { hitProjEst = "ERR:" + ex.InnerException; }
                                log.Add("  TEXT[" + ti + "] center=" + F(r.CenterX) + "," + F(r.CenterY) + " ang=" + F(r.Angle * 180 / Math.PI) +
                                    " w=" + F(r.Width) + " h=" + F(r.Height) + " bounds=" + Arr(b) + " exact=" + r.Exact + " " + hitProjActual + " " + hitProjEst);
                            }
                            for (int li = 0; li < g.Lines.Count; li++)
                            {
                                Segment2D s = g.Lines[li];
                                bool textHits = g.TextHits(s);
                                log.Add("  LINE[" + li + "] (" + F(s.X1) + "," + F(s.Y1) + ")-(" + F(s.X2) + "," + F(s.Y2) + ") len=" + F(s.Length) + (textHits ? " TEXT_HITS" : ""));
                            }
                            for (int ai = 0; ai < g.Arcs.Count; ai++)
                            {
                                Arc2D a = g.Arcs[ai];
                                log.Add("  ARC[" + ai + "] c=" + F(a.Cx) + "," + F(a.Cy) + " r=" + F(a.R) + " s=" + F(a.Start) + " e=" + F(a.End) + (g.TextHits(a) ? " TEXT_HITS" : ""));
                            }
                        }
                    }
                    try { view = view.IGetNextView(); } catch (Exception) { view = null; }
                }
            }
            finally
            {
                try { sw.CloseDoc(path); } catch (Exception) { }
                if (!string.IsNullOrEmpty(before) && File.Exists(before))
                {
                    try { sw.ActivateDoc3(before, true, 0, ref err); } catch (Exception) { }
                }
            }
            File.WriteAllLines(args[1], log.ToArray(), System.Text.Encoding.UTF8);
            Console.WriteLine("written " + args[1] + " lines=" + log.Count);
            return 0;
        }
    }
}
