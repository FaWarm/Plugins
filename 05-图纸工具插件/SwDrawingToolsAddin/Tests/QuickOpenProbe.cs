using System;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin.Smoke
{
    internal static class QuickOpenProbe
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length < 3)
            {
                Console.Error.WriteLine("Usage: QuickOpenProbe.exe <a.slddrw> <b.slddrw> <log.txt>");
                return 2;
            }
            var lines = new System.Collections.Generic.List<string>();
            ISldWorks sw = (ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            for (int i = 0; i < 3; i++)
            {
                string path = i == 0 ? args[0] : (i == 1 ? args[1] : args[0]);
                int e = 0, w = 0;
                ModelDoc2 doc = sw.OpenDoc6(path, (int)swDocumentTypes_e.swDocDRAWING,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref e, ref w);
                lines.Add("OPEN " + path + " -> " + (doc == null ? "null" : doc.GetPathName()) +
                          " e=" + e + " w=" + w + " count=" + sw.GetDocumentCount());
                if (doc != null)
                {
                    string docPath = doc.GetPathName();
                    sw.CloseDoc(docPath);
                    lines.Add("CLOSE count=" + sw.GetDocumentCount() + " path=" + docPath);
                    if (sw.GetDocumentCount() > 0)
                    {
                        object remaining = sw.GetOpenDocumentByName(docPath);
                        ModelDoc2 rd = remaining as ModelDoc2;
                        lines.Add("REMAIN " + (rd == null ? "null" : rd.GetPathName()));
                    }
                }
            }
            File.WriteAllLines(args[2], lines.ToArray(), new System.Text.UTF8Encoding(false));
            Console.WriteLine(string.Join("\n", lines.ToArray()));
            return 0;
        }
    }
}
