using System;
using System.Collections.Generic;
using System.IO;
using SolidWorks.Interop.sldworks;
using SwDrawingToolsAddin;

/// <summary>诊断：直接调用分析服务并保存活动图纸，验证分析后保存不再丢失视图几何。</summary>
internal static class SvcProbe
{
    private static int Main(string[] args)
    {
        string file = Path.GetFullPath(args[0]);
        string mode = args[1];
        ISldWorks sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
        ModelDoc2 doc = sw.ActiveDoc as ModelDoc2;
        if (doc == null || !string.Equals(doc.GetPathName(), file, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("active doc mismatch: " + file);
            return 1;
        }
        try
        {
            if (mode == "analyze")
            {
                var layout = new DimLayoutService(sw);
                var list = new List<IView>();
                ISheet sheet = ((DrawingDoc)doc).GetCurrentSheet() as ISheet;
                object[] objs = sheet.GetViews() as object[];
                if (objs != null)
                    foreach (object o in objs)
                    {
                        IView v = o as IView;
                        if (v != null) list.Add(v);
                    }
                LayoutReport r = layout.Analyze(new LayoutOptions(), list);
                Console.WriteLine("ANALYZE views=" + r.ViewCount + " dims=" + r.DimensionCount +
                    " missingGeo=" + r.MissingGeometryViews + " moved=" + r.MovedCount + " skipped=" + r.SkippedCount);
            }
            else if (mode == "pages")
            {
                var layout = new DimLayoutService(sw);
                var pages = new PageScopeService(sw, layout);
                var spec = new PageScopeSpec();
                List<LayoutReport> rs = pages.Analyze(spec, new LayoutOptions());
                int total = 0;
                foreach (LayoutReport r in rs) total += r.DimensionCount;
                Console.WriteLine("PAGES=" + rs.Count + " dims=" + total);
            }
            else if (mode == "check")
            {
                CheckReport r = new DrawingCheckService(sw).Scan(new CheckOptions());
                Console.WriteLine("CHECK issues=" + r.Issues.Count + " errors=" + r.ErrorCount + " warnings=" + r.WarningCount);
            }
            else if (mode == "region")
            {
                RegionReport r = new DrawingRegionService(sw).Scan(new RegionOptions());
                Console.WriteLine("REGION views=" + r.Views.Count + " missingProj=" +
                    r.Views.FindAll(v => v.ProjectionMissing).Count);
            }
            ModelDoc2 active = sw.ActiveDoc as ModelDoc2;
            Console.WriteLine("ACTIVE=" + (active == null ? "none" : active.GetPathName()));
            int e = 0, w = 0;
            bool ok = doc.Save3((int)SolidWorks.Interop.swconst.swSaveAsOptions_e.swSaveAsOptions_Silent, ref e, ref w);
            Console.WriteLine("SAVE ok=" + ok + " err=" + e + " size=" + new FileInfo(file).Length);
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERR " + ex.GetType().Name + ": " + ex.Message);
            return 2;
        }
    }
}
