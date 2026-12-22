using System;
using System.Collections.Generic;
using System.Globalization;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

internal static class StyleDumpDiag
{
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.WriteLine("usage: StyleDumpDiag <dwg>"); return 2; }
        CadDocument doc;
        using (DwgReader reader = new DwgReader(args[0])) doc = reader.Read();
        object h = doc.Header;
        Console.WriteLine("=== HEADER ===");
        foreach (System.Reflection.PropertyInfo p in h.GetType().GetProperties())
        {
            string n = p.Name;
            if (n.IndexOf("TextStyle", StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("DimStyle", StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("Dimension", StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("TextHeight", StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("Arrow", StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("Txt", StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("Dim", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
            object v = null;
            try { v = p.GetValue(h, null); } catch { }
            string s = v == null ? "null" : Convert.ToString(v, CultureInfo.InvariantCulture);
            Console.WriteLine("  " + n + " = " + s);
        }
        Console.WriteLine("=== TEXT STYLES (" + doc.TextStyles.Count + ") ===");
        foreach (TextStyle ts in doc.TextStyles)
        {
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "  [{0}] file='{1}' big='{2}' h={3} last={4} w={5} obl={6} flags={7}",
                ts.Name, ts.Filename ?? "", ts.BigFontFilename ?? "", ts.Height, ts.LastHeight, ts.Width, ts.ObliqueAngle, ts.Flags));
        }
        Console.WriteLine("=== DIM STYLES (" + doc.DimensionStyles.Count + ") ===");
        foreach (DimensionStyle ds in doc.DimensionStyles)
        {
            string txtStyle = "?";
            try { txtStyle = ds.Style == null ? "null" : ds.Style.Name + "/" + (ds.Style.Filename ?? ""); } catch { }
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "  [{0}] txtsty={1} dimtxt={2} dimscale={3} dec={4} clrd={5} clre={6} clrt={7} post='{8}' dsep={9} zinh={10} lfac={11}",
                ds.Name, txtStyle, ds.TextHeight, ds.ScaleFactor, ds.DecimalPlaces,
                ds.DimensionLineColor.Index, ds.ExtensionLineColor.Index, ds.TextColor.Index,
                ds.PostFix ?? "", (int)ds.DecimalSeparator, (int)ds.ZeroHandling, ds.LinearScaleFactor));
        }
        Console.WriteLine("=== DIMENSION ENTITIES (first 40 with decimals) ===");
        int dimShown = 0;
        foreach (BlockRecord br in doc.BlockRecords)
        {
            foreach (Entity e in br.Entities)
            {
                Dimension dim = e as Dimension;
                if (dim == null) continue;
                if (br.Name != "*Model_Space" && br.Name != "*Paper_Space") continue;
                double m = 0; try { m = dim.Measurement; } catch { }
                string txt = ""; try { txt = dim.Text ?? ""; } catch { }
                if (Math.Abs(m - Math.Round(m)) < 1e-9 && string.IsNullOrEmpty(txt)) continue;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "  DIM block={0} style={1} layer={2} type={3} meas={4} override='{5}' textMid={6} insert={7} def={8}",
                    br.Name, dim.Style == null ? "?" : dim.Style.Name, e.Layer == null ? "?" : e.Layer.Name,
                    dim.GetType().Name, m, txt, dim.TextMiddlePoint, dim.InsertionPoint, dim.DefinitionPoint));
                if (++dimShown >= 40) break;
            }
            if (dimShown >= 40) break;
        }
        Console.WriteLine("=== LAYERS (" + doc.Layers.Count + ") ===");
        foreach (Layer l in doc.Layers)
        {
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "  [{0}] color={1} lt={2} lw={3} plot={4}", l.Name, l.Color.Index, l.LineType == null ? "null" : l.LineType.Name, l.LineWeight, l.PlotFlag));
        }
        Console.WriteLine("=== TEXT/MTEXT STYLE USAGE ===");
        Dictionary<string, int> tsUse = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> dimUse = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> layerTextUse = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> layerDimUse = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (BlockRecord br in doc.BlockRecords)
        {
            foreach (Entity e in br.Entities)
            {
                TextEntity te = e as TextEntity;
                MText mt = e as MText;
                if (te != null || mt != null)
                {
                    string sname = "null";
                    if (te != null && te.Style != null) sname = te.Style.Name;
                    if (mt != null && mt.Style != null) sname = mt.Style.Name;
                    string key = "block=" + br.Name + "|style=" + sname;
                    int c; tsUse.TryGetValue(key, out c); tsUse[key] = c + 1;
                    string lk = (e.Layer == null ? "null" : e.Layer.Name) + "|" + sname;
                    int c2; layerTextUse.TryGetValue(lk, out c2); layerTextUse[lk] = c2 + 1;
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "  TEXT block={0} type={1} layer={2} style={3} h={4} txt='{5}'",
                        br.Name, te != null ? "TEXT" : "MTEXT", e.Layer == null ? "null" : e.Layer.Name, sname,
                        te != null ? te.Height : mt.Height, (te != null ? te.Value : mt.Value) ?? ""));
                }
                Dimension dim = e as Dimension;
                if (dim != null)
                {
                    string dname = dim.Style == null ? "null" : dim.Style.Name;
                    int c; dimUse.TryGetValue(dname, out c); dimUse[dname] = c + 1;
                    string lk = (e.Layer == null ? "null" : e.Layer.Name) + "|" + dname;
                    int c2; layerDimUse.TryGetValue(lk, out c2); layerDimUse[lk] = c2 + 1;
                }
            }
        }
        Console.WriteLine("--- style counts ---");
        foreach (var kv in tsUse) Console.WriteLine("  " + kv.Key + " = " + kv.Value);
        foreach (var kv in layerTextUse) Console.WriteLine("  LAYER " + kv.Key + " = " + kv.Value);
        foreach (var kv in layerDimUse) Console.WriteLine("  DIM " + kv.Key + " = " + kv.Value);
        return 0;
    }
}
