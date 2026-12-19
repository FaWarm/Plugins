using System;
using System.Globalization;
using System.IO;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

/// <summary>只读诊断：按名称子串 dump 块记录内容（类型/图层/包围盒/文字），用于排查局部视图等块内轮廓丢失。</summary>
internal static class BlockDumpDiag
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length < 2) { Console.Error.WriteLine("usage: BlockDumpDiag <dwg> <blockNameSubstring> [outFile]"); return 2; }
        string path = Path.GetFullPath(args[0]);
        string filter = args[1];
        CadDocument doc;
        using (DwgReader reader = new DwgReader(path)) doc = reader.Read();
        var sb = new StringBuilder();
        sb.AppendLine("FILE=" + path + " BLOCKS=" + doc.BlockRecords.Count);
        int blocks = 0;
        foreach (BlockRecord br in doc.BlockRecords)
        {
            string name = br.Name ?? "";
            if (name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            blocks++;
            int count = 0;
            foreach (Entity e in br.Entities) count++;
            sb.AppendLine("BLOCK " + name + " entities=" + count);
            int i = 0;
            foreach (Entity e in br.Entities)
            {
                i++;
                string bbox = "?";
                try
                {
                    CSMath.BoundingBox b = e.GetBoundingBox();
                    bbox = F(b.Min.X) + "," + F(b.Min.Y) + "," + F(b.Max.X) + "," + F(b.Max.Y);
                }
                catch (Exception) { }
                string extra = "";
                Insert ins = e as Insert;
                if (ins != null) extra = "block=" + (ins.Block == null ? "?" : ins.Block.Name);
                Line l = e as Line;
                if (l != null) extra = "s=" + F(l.StartPoint.X) + "," + F(l.StartPoint.Y) + " e=" + F(l.EndPoint.X) + "," + F(l.EndPoint.Y);
                Circle c = e as Circle;
                if (c != null) extra = "r=" + F(c.Radius) + " c=" + F(c.Center.X) + "," + F(c.Center.Y);
                Arc a = e as Arc;
                if (a != null) extra = "r=" + F(a.Radius) + " c=" + F(a.Center.X) + "," + F(a.Center.Y);
                LwPolyline pl = e as LwPolyline;
                if (pl != null) extra = "verts=" + pl.Vertices.Count;
                Spline sp = e as Spline;
                if (sp != null) extra = "spline";
                MText mt = e as MText;
                if (mt != null) extra = "text=" + (mt.Value ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
                TextEntity te = e as TextEntity;
                if (te != null) extra = "text=" + (te.Value ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
                string ln = e.Layer == null ? "" : (e.Layer.Name ?? "");
                sb.Append("  B").Append(i).Append("|").Append(e.GetType().Name).Append("|").Append(ln)
                  .Append("|").Append(bbox).Append("|").Append(extra).Append("|color=").Append(e.Color.Index)
                  .Append("|lw=").Append(e.LineWeight).AppendLine();
            }
        }
        sb.AppendLine("MATCHED_BLOCKS=" + blocks);
        string text = sb.ToString();
        if (args.Length > 2) File.WriteAllText(args[2], text, new UTF8Encoding(false));
        else Console.Write(text);
        return 0;
    }

    private static string F(double v) { return v.ToString("0.###", Inv); }
}
