using System;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

/// <summary>诊断：不经过插件映射/标注分层，直接把 SLDDRW 副本 SaveAs4 为 DWG，用于定位 SW 原始导出是否包含局部视图几何。</summary>
internal static class RawExportProbe
{
    private static int Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("usage: RawExportProbe <slddrw> <out.dwg>"); return 2; }
        string src = Path.GetFullPath(args[0]);
        string dst = Path.GetFullPath(args[1]);
        ISldWorks sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
        int err = 0, warn = 0;
        ModelDoc2 doc = sw.OpenDoc6(src, (int)swDocumentTypes_e.swDocDRAWING,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
        if (doc == null) { Console.Error.WriteLine("open failed " + err + "/" + warn); return 1; }
        try
        {
            if (File.Exists(dst)) File.Delete(dst);
            int errors = 0, warnings = 0;
            bool ok = doc.SaveAs4(dst, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref errors, ref warnings);
            Console.WriteLine("SAVE ok=" + ok + " errors=" + errors + " warnings=" + warnings + " exists=" + File.Exists(dst));
            return ok ? 0 : 1;
        }
        finally
        {
            try { sw.CloseDoc(doc.GetPathName()); } catch { }
        }
    }
}
