using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Diagnostics;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

class SwRestartProbe
{
    static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "info";
        try
        {
            SldWorks sw = (SldWorks)Marshal.GetActiveObject("SldWorks.Application");
            Console.WriteLine("SW revision: " + sw.RevisionNumber());
            ModelDoc2 d = (ModelDoc2)sw.GetFirstDocument();
            int n = 0;
            while (d != null && n < 50)
            {
                string path = "";
                bool saveFlag = false;
                try { path = d.GetPathName(); } catch { }
                try { saveFlag = d.GetSaveFlag(); } catch { }
                Console.WriteLine("DOC[" + n + "] path=" + path + " saveFlag=" + saveFlag + " title=" + d.GetTitle());
                d = (ModelDoc2)d.GetNext();
                n++;
            }
            Console.WriteLine("DOC_COUNT=" + n);

            try
            {
                object addin = sw.GetAddInObject("{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}");
                Console.WriteLine("ADDIN_OBJECT=" + (addin != null ? addin.GetType().FullName : "NULL"));
            }
            catch (Exception ex) { Console.WriteLine("ADDIN_OBJECT_ERR=" + ex.Message); }

            try
            {
                Console.WriteLine("PREF_MAPPING=" + sw.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDxfMapping));
                Console.WriteLine("PREF_DONTSHOWMAP=" + sw.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDXFDontShowMap));
                Console.WriteLine("PREF_USESWLAYERS=" + sw.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swDxfUseSolidworksLayers));
                Console.WriteLine("PREF_MAPINDEX=" + sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfMappingFileIndex));
                Console.WriteLine("PREF_MAPFILES=" + sw.GetUserPreferenceStringListValue((int)swUserPreferenceStringListValue_e.swDxfMappingFiles));
                Console.WriteLine("PREF_NOSCALE=" + sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputNoScale));
                Console.WriteLine("PREF_FONTS=" + sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputFonts));
                Console.WriteLine("PREF_LINESTYLES=" + sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfOutputLineStyles));
                Console.WriteLine("PREF_VERSION=" + sw.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swDxfVersion));
            }
            catch (Exception ex) { Console.WriteLine("PREFS_ERR=" + ex.Message); }

            if (mode == "setmap" && args.Length > 1)
            {
                try
                {
                    sw.SetUserPreferenceStringListValue((int)swUserPreferenceStringListValue_e.swDxfMappingFiles, args[1]);
                    Console.WriteLine("SET_MAPFILES=" + sw.GetUserPreferenceStringListValue((int)swUserPreferenceStringListValue_e.swDxfMappingFiles));
                }
                catch (Exception ex) { Console.WriteLine("SETMAP_ERR=" + ex.Message); return 5; }
            }

            if (mode == "exit")
            {
                // 若有未保存修改则先尝试保存（静默）；保存失败则中止退出
                d = (ModelDoc2)sw.GetFirstDocument();
                bool canExit = true;
                while (d != null)
                {
                    bool saveFlag = false;
                    try { saveFlag = d.GetSaveFlag(); } catch { }
                    if (saveFlag)
                    {
                        int err = 0, warn = 0;
                        bool saved = d.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref err, ref warn);
                        Console.WriteLine("SAVE " + d.GetPathName() + " ok=" + saved + " err=" + err);
                        if (!saved) canExit = false;
                    }
                    d = (ModelDoc2)d.GetNext();
                }
                if (!canExit) { Console.WriteLine("ABORT_EXIT unsaved doc"); return 10; }
                Console.WriteLine("CALLING_EXITAPP");
                sw.ExitApp();
                Console.WriteLine("EXITAPP_RETURNED");
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("ERROR: " + ex.Message);
            return 4;
        }
    }
}
