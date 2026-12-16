using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

class AnnoHeightProbe
{
    static string F(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

    static void Main(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("usage: AnnoHeightProbe <slddrw> <out.txt>"); return; }
        SldWorks sw = (SldWorks)Marshal.GetActiveObject("SldWorks.Application");
        int err = 0, warn = 0;
        ModelDoc2 doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent | (int)swOpenDocOptions_e.swOpenDocOptions_ReadOnly,
            "", ref err, ref warn);
        if (doc == null) { Console.WriteLine("OPEN FAILED err=" + err + " warn=" + warn); return; }
        var lines = new List<string>();
        IView view = ((DrawingDoc)doc).IGetFirstView();
        int guard = 0;
        while (view != null && guard < 500)
        {
            object annsObj = null;
            try { annsObj = view.GetAnnotations(); } catch { }
            object[] anns = annsObj as object[];
            if (anns != null)
            {
                foreach (object o in anns)
                {
                    IAnnotation a = o as IAnnotation;
                    if (a == null) continue;
                    int type = -1;
                    try { type = a.GetType(); } catch { }
                    if (type != 5 && type != 6) continue;
                    string text = "";
                    double h = 0, wf = 0;
                    string font = "";
                    string pt = "";
                    try
                    {
                        ITextFormat tf = a.GetTextFormat(0) as ITextFormat;
                        if (tf != null) { h = tf.CharHeight; wf = tf.WidthFactor; font = tf.TypeFaceName; }
                    }
                    catch { }
                    try
                    {
                        double[] p = a.GetPosition() as double[];
                        if (p != null && p.Length >= 2) pt = F(p[0]) + "," + F(p[1]);
                    }
                    catch { }
                    if (type == 6)
                    {
                        INote n = a.GetSpecificAnnotation() as INote;
                        if (n != null)
                        {
                            text = n.GetText() ?? "";
                            int cnt = 0;
                            try { cnt = n.GetTextCount(); } catch { }
                            var parts = new List<string>();
                            for (int i = 1; i <= cnt; i++)
                            {
                                try
                                {
                                    string part = n.GetTextAtIndex(i);
                                    double ph = n.GetTextHeightAtIndex(i);
                                    parts.Add(F(ph) + ":" + (part ?? "").Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n"));
                                }
                                catch { }
                            }
                            lines.Add("6PART\t" + string.Join("\t", parts.ToArray()));
                        }
                    }
                    else
                    {
                        Gtol g = a.GetSpecificAnnotation() as Gtol;
                        if (g != null)
                        {
                            double[] tp = g.GetTextPoint() as double[];
                            if (tp != null && tp.Length >= 2) pt = F(tp[0]) + "," + F(tp[1]);
                            int cnt = g.GetTextCount();
                            var parts = new List<string>();
                            for (int i = 0; i < cnt; i++)
                            {
                                try { parts.Add(g.GetTextAtIndex(i) ?? ""); } catch { }
                                try { double hh = g.GetTextHeightAtIndex(i); if (hh > h) h = hh; } catch { }
                            }
                            text = string.Join("|", parts.ToArray());
                        }
                    }
                    text = text.Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");
                    lines.Add(type + "\t" + F(h) + "\t" + F(wf) + "\t" + font + "\t" + pt + "\t" + text);
                }
            }
            try { view = view.IGetNextView(); } catch { view = null; }
            guard++;
        }
        File.WriteAllLines(args[1], lines.ToArray());
        Console.WriteLine("ANNOTATIONS=" + lines.Count);
        sw.CloseDoc(doc.GetPathName());
    }
}
