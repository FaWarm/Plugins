using System;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

/// <summary>诊断：列出/关闭 SolidWorks 已打开文档；打开并保存(可选)指定图纸以复现视图几何状态变化。</summary>
internal static class DocCtl
{
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: DocCtl <list|closeall|openclose|save|saveas|rebuild> [file] [dst]"); return 2; }
        ISldWorks sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
        string mode = args[0].ToLowerInvariant();
        if (mode == "list")
        {
            object docs = sw.GetDocuments();
            object[] arr = docs as object[];
            Console.WriteLine("OPEN_DOCS=" + (arr == null ? 0 : arr.Length));
            if (arr != null)
                foreach (object d in arr)
                {
                    ModelDoc2 m = d as ModelDoc2;
                    if (m != null)
                    {
                        int dirty = 0;
                        try { dirty = m.GetSaveFlag() ? 1 : 0; } catch { }
                        Console.WriteLine("DOC " + m.GetPathName() + " dirty=" + dirty + " type=" + m.GetType());
                    }
                }
            try { Console.WriteLine("ACTIVE=" + ((ModelDoc2)sw.ActiveDoc).GetPathName()); } catch { Console.WriteLine("ACTIVE=NONE"); }
            return 0;
        }
        if (mode == "closeall")
        {
            ModelDoc2 active = sw.ActiveDoc as ModelDoc2;
            object docs = sw.GetDocuments();
            object[] arr = docs as object[];
            if (arr != null)
                foreach (object d in arr)
                {
                    ModelDoc2 m = d as ModelDoc2;
                    if (m == null) continue;
                    string p = m.GetPathName();
                    bool dirty = false;
                    try { dirty = m.GetSaveFlag(); } catch { }
                    if (dirty) { Console.WriteLine("SKIP_DIRTY " + p); continue; }
                    bool ok = false;
                    try { sw.CloseDoc(p); ok = true; } catch (Exception ex) { Console.WriteLine("CLOSE_ERR " + p + " " + ex.Message); }
                    Console.WriteLine("CLOSED " + ok + " " + p);
                }
            return 0;
        }
        if (args.Length < 2) { Console.Error.WriteLine("missing file"); return 2; }
        string file = Path.GetFullPath(args[1]);
        int err = 0, warn = 0;
        ModelDoc2 doc = sw.OpenDoc6(file, (int)swDocumentTypes_e.swDocDRAWING,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
        if (doc == null) { Console.Error.WriteLine("open failed " + err + "/" + warn); return 1; }
        string openedPath = doc.GetPathName();
        Console.WriteLine("OPENED " + openedPath);
        if (mode == "openclose") { sw.CloseDoc(openedPath); Console.WriteLine("CLOSED"); return 0; }
        if (mode == "rebuild")
        {
            try { doc.ForceRebuild3(false); Console.WriteLine("REBUILD ok"); } catch (Exception ex) { Console.WriteLine("REBUILD err " + ex.Message); }
        }
        if (mode == "save" || mode == "rebuild")
        {
            int e2 = 0;
            try { doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e2, ref e2); } catch (Exception ex) { Console.WriteLine("SAVE err " + ex.Message); }
            Console.WriteLine("SAVED err=" + e2 + " size=" + new FileInfo(file).Length);
            sw.CloseDoc(openedPath);
            return 0;
        }
        if (mode == "saveas" && args.Length >= 3)
        {
            string dst = Path.GetFullPath(args[2]);
            if (File.Exists(dst)) File.Delete(dst);
            int errors = 0, warnings = 0;
            bool ok = doc.SaveAs4(dst, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref errors, ref warnings);
            Console.WriteLine("SAVEAS ok=" + ok + " errors=" + errors + " size=" + (File.Exists(dst) ? new FileInfo(dst).Length : -1));
            sw.CloseDoc(openedPath);
            return ok ? 0 : 1;
        }
        sw.CloseDoc(openedPath);
        return 0;
    }
}
