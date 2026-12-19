using System;
using System.IO;
using SwDrawingToolsAddin;

/// <summary>诊断：直接对已有 DWG 运行 AcadSharpDwgProcessor.Process（指定 spec），用于快速验证后处理样式结果。</summary>
internal static class PolishSpecDiag
{
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: PolishSpecDiag <dwg> <spec.json>");
            return 2;
        }
        string spec = File.ReadAllText(args[1]);
        AcadSharpDwgProcessor.Result r = AcadSharpDwgProcessor.Process(Path.GetFullPath(args[0]), spec);
        Console.WriteLine("OK=" + r.Ok);
        Console.WriteLine("MSG=" + r.Message);
        Console.WriteLine("STATS=" + r.Stats);
        return r.Ok ? 0 : 1;
    }
}
