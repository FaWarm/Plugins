using System;
using System.Collections.Generic;
using System.IO;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

/// <summary>只读诊断：统计 DWG 中 Tolerance 实体数、块名分布（识别 GTOL/粗糙度/包装块）。</summary>
internal static class BlockStatDiag
{
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: BlockStatDiag <dwg>"); return 2; }
        string path = Path.GetFullPath(args[0]);
        CadDocument doc;
        using (DwgReader reader = new DwgReader(path)) doc = reader.Read();

        int tol = 0, mtext = 0, insert = 0, leader = 0, mleader = 0;
        foreach (Entity e in doc.Entities)
        {
            if (e is Tolerance) tol++;
            else if (e is MText) mtext++;
            else if (e is Insert) insert++;
            else if (e is Leader) leader++;
            else if (e is MultiLeader) mleader++;
        }
        Console.WriteLine("ENTITIES tolerance=" + tol + " mtext=" + mtext + " insert=" + insert + " leader=" + leader + " mleader=" + mleader);

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (BlockRecord br in doc.BlockRecords)
        {
            string n = br.Name ?? "";
            if (n.StartsWith("SW_", StringComparison.OrdinalIgnoreCase) ||
                n.IndexOf("GTOL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("ROUGH", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("SURFACE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.StartsWith("_D", StringComparison.Ordinal))
            {
                string key = n.StartsWith("_D") ? "_D*" : n;
                if (!counts.ContainsKey(key)) counts[key] = 0;
                counts[key]++;
            }
        }
        Console.WriteLine("=== BLOCK NAMES ===");
        foreach (var kv in counts) Console.WriteLine("  " + kv.Key + " = " + kv.Value);
        return 0;
    }
}
