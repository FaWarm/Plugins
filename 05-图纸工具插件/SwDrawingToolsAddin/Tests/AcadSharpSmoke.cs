using System;
using System.IO;
using SwDrawingToolsAddin;

internal static class AcadSharpSmoke
{
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("usage: AcadSharpSmoke <dwg> <spec.json>");
            return 2;
        }
        string source = args[0];
        string spec = File.ReadAllText(args[1]);
        string work = Path.Combine(Path.GetTempPath(), "acadsharp-smoke-" + Guid.NewGuid().ToString("N") + ".dwg");
        File.Copy(source, work, true);

        AcadSharpDwgProcessor.Result p = AcadSharpDwgProcessor.Process(work, spec);
        Console.WriteLine("PROCESS_OK=" + p.Ok);
        Console.WriteLine("PROCESS_MSG=" + p.Message);
        Console.WriteLine("PROCESS_STATS=" + p.Stats);

        AcadSharpDwgVerifier.Result v = AcadSharpDwgVerifier.Verify(work, spec);
        Console.WriteLine("VERIFY_OK=" + v.Ok);
        Console.WriteLine("VERIFY_DETAIL=" + v.Detail);
        Console.WriteLine("VERIFY_EVIDENCE=" + v.EvidencePath);
        Console.WriteLine("WORK_DWG=" + work);
        return p.Ok && v.Ok ? 0 : 1;
    }
}
