using System;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

class RawExportProbe
{
    static int Main(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: RawExportProbe <slddrw> <out.dwg>"); return 1; }
        string src = args[0], outPath = args[1];
        try
        {
            // 复制到 ASCII 临时副本，避免 SaveAs4 改用户原文档路径
            string tmp = Path.Combine(Path.GetDirectoryName(outPath), "rawexport_src.slddrw");
            File.Copy(src, tmp, true);
            SldWorks sw = (SldWorks)Marshal.GetActiveObject("SldWorks.Application");
            int err = 0, warn = 0;
            ModelDoc2 doc = sw.OpenDoc6(tmp, (int)swDocumentTypes_e.swDocDRAWING,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
            if (doc == null) { Console.WriteLine("OPEN FAILED err=" + err + " warn=" + warn); return 2; }
            Console.WriteLine("Opened: " + doc.GetTitle() + " sheets=" + ((DrawingDoc)doc).GetSheetCount());

            if (File.Exists(outPath)) File.Delete(outPath);
            bool ok = doc.SaveAs4(outPath,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                ref err, ref warn);
            Console.WriteLine("SaveAs4 ok=" + ok + " err=" + err + " warn=" + warn +
                              " exists=" + File.Exists(outPath));
            if (File.Exists(outPath)) Console.WriteLine("Size=" + new FileInfo(outPath).Length);
            try { sw.CloseDoc(outPath); } catch { }
            try { sw.CloseDoc(tmp); } catch { }
            return ok && File.Exists(outPath) ? 0 : 3;
        }
        catch (Exception ex) { Console.WriteLine("ERROR: " + ex.Message); return 4; }
    }
}
