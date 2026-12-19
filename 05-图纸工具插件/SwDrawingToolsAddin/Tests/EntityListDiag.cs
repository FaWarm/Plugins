using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;

/// <summary>只读诊断：列出顶层实体类型/图层/包围盒，用于比较原始导出与后处理结果差异（例如局部视图轮廓丢失排查）。</summary>
internal static class EntityListDiag
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length < 1) { Console.Error.WriteLine("usage: EntityListDiag <dwg> [outFile]"); return 2; }
        string path = Path.GetFullPath(args[0]);
        CadDocument doc;
        using (DwgReader reader = new DwgReader(path)) doc = reader.Read();

        var sb = new StringBuilder();
        sb.AppendLine("FILE=" + path);
        sb.AppendLine("ENTITIES=" + doc.Entities.Count + " BLOCKS=" + doc.BlockRecords.Count);
        int idx = 0;
        foreach (Entity e in doc.Entities)
        {
            idx++;
            string ln = e.Layer == null ? "" : (e.Layer.Name ?? "");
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
            Circle c = e as Circle;
            if (c != null) extra = "r=" + F(c.Radius) + " c=" + F(c.Center.X) + "," + F(c.Center.Y);
            Arc a = e as Arc;
            if (a != null) extra = "r=" + F(a.Radius) + " c=" + F(a.Center.X) + "," + F(a.Center.Y);
            Line l = e as Line;
            if (l != null) extra = "s=" + F(l.StartPoint.X) + "," + F(l.StartPoint.Y) + " e=" + F(l.EndPoint.X) + "," + F(l.EndPoint.Y);
            MText mt = e as MText;
            if (mt != null) extra = "text=" + (mt.Value ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
            TextEntity te = e as TextEntity;
            if (te != null) extra = "text=" + (te.Value ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
            Dimension dim = e as Dimension;
            if (dim != null) extra = "dim=" + (dim.Text ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", "/") + " m=" + F(dim.Measurement);
            sb.Append("E|").Append(idx).Append("|").Append(e.GetType().Name).Append("|").Append(ln)
              .Append("|").Append(bbox).Append("|").Append(extra).Append("|lw=").Append(e.LineWeight)
              .Append("|color=").Append(e.Color.Index).AppendLine();
        }
        string text = sb.ToString();
        if (args.Length > 1) File.WriteAllText(args[1], text, new UTF8Encoding(false));
        else Console.Write(text);
        return 0;
    }

    private static string F(double v) { return v.ToString("0.###", Inv); }
}
