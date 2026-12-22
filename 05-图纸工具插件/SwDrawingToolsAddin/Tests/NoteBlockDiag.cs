using System;
using System.Globalization;
using System.IO;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

/// <summary>只读诊断：dump 说明类 DIMENSION 的块内实体组成，用于设计 freeze 合并逻辑。</summary>
internal static class NoteBlockDiag
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: NoteBlockDiag <dwg> [outFile]"); return 2; }
        string path = Path.GetFullPath(args[0]);
        CadDocument doc;
        try
        {
            using (DwgReader reader = new DwgReader(path)) doc = reader.Read();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("READ_ERR=" + ex.GetType().FullName + " msg=" + ex.Message);
            return 3;
        }
        var sb = new StringBuilder();
        sb.AppendLine("FILE=" + path);
        int shown = 0;
        foreach (Entity e in doc.Entities)
        {
            Dimension dim = e as Dimension;
            if (dim == null) continue;
            string txt = dim.Text ?? "";
            if (txt.IndexOf("锥销", StringComparison.Ordinal) < 0 &&
                txt.IndexOf("配作", StringComparison.Ordinal) < 0 &&
                txt.IndexOf("M6", StringComparison.Ordinal) < 0 &&
                txt.IndexOf("M8", StringComparison.Ordinal) < 0 &&
                txt.IndexOf("×", StringComparison.Ordinal) < 0) continue;
            shown++;
            sb.AppendLine("=== DIM " + shown + " type=" + dim.GetType().Name + " text='" + txt + "' meas=" + dim.Measurement.ToString("0.###", Inv) + " ===");
            sb.AppendLine("  textMid=" + Pt(dim.TextMiddlePoint) + " insert=" + Pt(dim.InsertionPoint) + " def=" + Pt(dim.DefinitionPoint));
            if (dim.Block == null) { sb.AppendLine("  NO BLOCK"); continue; }
            sb.AppendLine("  BLOCK=" + dim.Block.Name + " children=" + dim.Block.Entities.Count);
            int i = 0;
            foreach (Entity child in dim.Block.Entities)
            {
                i++;
                string bbox = "?";
                string extra = "";
                MText mt = child as MText;
                if (mt != null) extra = "text='" + (mt.Value ?? "").Replace("\r", "\\r").Replace("\n", "\\n") + "' h=" + mt.Height.ToString("0.###", Inv) + " ins=" + Pt(mt.InsertPoint) + " rot=" + (mt.Rotation * 180 / Math.PI).ToString("0.###", Inv) + " attach=" + mt.AttachmentPoint + " style=" + (mt.Style == null ? "?" : mt.Style.Name);
                TextEntity te = child as TextEntity;
                if (te != null) extra = "text='" + (te.Value ?? "").Replace("\r", "\\r").Replace("\n", "\\n") + "' h=" + te.Height.ToString("0.###", Inv) + " ins=" + Pt(te.InsertPoint) + " rot=" + (te.Rotation * 180 / Math.PI).ToString("0.###", Inv);
                Line ln = child as Line;
                if (ln != null) extra = "s=" + Pt(ln.StartPoint) + " e=" + Pt(ln.EndPoint);
                Solid sd = child as Solid;
                if (sd != null) extra = "solid";
                sb.AppendLine("    B" + i + "|" + child.GetType().Name + "|layer=" + (child.Layer == null ? "?" : child.Layer.Name) + "|bbox=" + bbox + "|" + extra);
            }
            if (shown >= 6) break;
        }
        string text = sb.ToString();
        if (args.Length > 1) File.WriteAllText(args[1], text, new UTF8Encoding(false));
        else Console.Write(text);
        return 0;
    }

    private static string Pt(CSMath.XYZ p)
    {
        if (p == null) return "?";
        return p.X.ToString("0.##", Inv) + "," + p.Y.ToString("0.##", Inv);
    }
}
