using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>P1-B 实图检查探针：只读扫描并输出统计与问题明细。</summary>
    internal static class CheckProbe
    {
        internal static int Main(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("Usage: CheckProbe.exe <SLDDRW> <OUT.txt>"); return 2; }
            SldWorks sw = (SldWorks)Marshal.GetActiveObject("SldWorks.Application");
            int err = 0, warn = 0;
            ModelDoc2 doc = sw.OpenDoc6(args[0], (int)swDocumentTypes_e.swDocDRAWING,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref err, ref warn);
            if (doc == null) { Console.Error.WriteLine("OpenDoc failed: " + err + " " + warn); return 3; }
            try
            {
                var options = new CheckOptions {
                    Bounds = true, Projection = true, Crossings = true, Spacing = true,
                    CheckLayers = true, CheckDuplicates = true,
                    Inset = 5, MinLineGapMm = 5, OverlapRatio = .8, TextHeightMm = 3.5
                };
                var service = new DrawingCheckService(sw);
                CheckReport report = service.Scan(options);
                var lines = new List<string> {
                    "P1-B 实图检查",
                    "文档: " + report.Document,
                    "视图 " + report.ScannedViews + " 标注 " + report.ScannedAnnotations + " 隐藏 " + report.HiddenCount,
                    "实际文字块 " + report.ActualTextCount + " 回退估算 " + report.EstimatedTextCount +
                        " 实际线段 " + report.ActualLineCount + " 实际圆弧 " + report.ActualArcCount +
                        " 精确配对 " + report.PrecisePairCount,
                    "E " + report.ErrorCount + " W " + report.WarningCount + " I " + report.InfoCount
                };
                var counts = new Dictionary<string, int>();
                foreach (CheckIssue issue in report.Issues)
                    counts[issue.Id] = counts.ContainsKey(issue.Id) ? counts[issue.Id] + 1 : 1;
                foreach (string id in new[] { "D01", "D02", "D03", "D05", "D07", "E01" })
                    lines.Add(id + " = " + (counts.ContainsKey(id) ? counts[id].ToString(CultureInfo.InvariantCulture) : "0"));
                lines.Add("");
                lines.Add("== 明细 ==");
                foreach (CheckIssue issue in report.Issues)
                    lines.Add("[" + issue.Level + "] " + issue.Id + " " + issue.ViewName + " | " +
                              issue.ObjectName + " | " + issue.Detail);
                File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                Console.WriteLine(string.Join(System.Environment.NewLine, lines.GetRange(0, 11).ToArray()));
                return 0;
            }
            finally
            {
                sw.CloseDoc(doc.GetPathName());
            }
        }
    }
}
