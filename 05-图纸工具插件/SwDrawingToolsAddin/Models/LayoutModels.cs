using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;

namespace SwDrawingToolsAddin
{
    public class LayoutOptions
    {
        /// <summary>分离几乎重合尺寸时保留的最小间隙，单位 mm。</summary>
        public double GapMm { get; set; }
        public double TextHeightMm { get; set; }
        public double MaxMoveMm { get; set; }
        public double MarginMm { get; set; }
        public bool FixLineConflicts { get; set; }
        public bool IncludeNonLinear { get; set; }
        // P1-C：避让区开关。默认关闭表区/符号（边界常需人工复核），开启邻视图实际文字框。
        public bool AvoidTables { get; set; }
        public bool AvoidSymbols { get; set; }
        public bool AvoidNeighborText { get; set; }
        public double AvoidPadMm { get; set; }

        public LayoutOptions()
        {
            GapMm = 4;
            MaxMoveMm = 15;
            MarginMm = 5;
            TextHeightMm = 3.5;
            IncludeNonLinear = false;
            AvoidTables = false;
            AvoidSymbols = false;
            AvoidNeighborText = true;
            AvoidPadMm = 1;
        }
    }

    public class DimItem
    {
        public string ViewName { get; set; }
        public string Name { get; set; }
        public string Text { get; set; }
        public string TypeName { get; set; }
        public int TypeCode { get; set; }
        public double OldX { get; set; }
        public double OldY { get; set; }
        public double OldZ { get; set; }
        public double NewX { get; set; }
        public double NewY { get; set; }
        public string Side { get; set; }
        public double WidthM { get; set; }
        public bool Moved { get; set; }
        public bool Locked { get; set; }
        public bool Included { get; set; }
        internal bool Closed;
        public bool CanInclude { get { return !Closed && Moved && !Skipped && !Hidden && !Locked; } }
        public bool Requested { get { return CanInclude && Included; } }
        public bool Skipped { get; set; }
        public string Reason { get; set; }

        [ScriptIgnore]
        public IAnnotation Annotation { get; set; }

        [ScriptIgnore]
        public IDisplayDimension DisplayDimension { get; set; }

        [ScriptIgnore]
        public bool Hidden { get; set; }

        [ScriptIgnore]
        public bool OldOffsetText { get; set; }

        public DimItem()
        {
            Included = true;
            Side = "";
            Reason = "";
        }
    }

    public class LayoutReport
    {
        internal ModelDoc2 Source;
        public string SheetName;
        internal bool Applied;
        public string Document { get; set; }
        public int SegmentCount { get; set; }
        public int MissingGeometryViews { get; set; }
        public int ViewCount { get; set; }
        public int DimensionCount { get; set; }
        // P1-C：参与避让的区域与备注（只读证据）。
        public List<AvoidZone> AvoidZones { get; set; }
        public List<string> AvoidanceNotes { get; set; }
        // P1-D：逐页比例信息。
        public double SheetScale { get; set; }
        public int DetailViewCount { get; set; }
        public int RequestedCount { get { return Items.FindAll(i => i.Requested).Count; } }
        public int MovedCount { get; set; }
        public int SkippedCount { get; set; }
        public string CreatedAt { get; set; }
        public List<DimItem> Items { get; set; }

        [ScriptIgnore]
        public List<DimItem> UndoItems { get; set; }

        public LayoutReport()
        {
            Items = new List<DimItem>();
            UndoItems = new List<DimItem>();
            AvoidZones = new List<AvoidZone>();
            AvoidanceNotes = new List<string>();
            CreatedAt = DateTime.Now.ToString("s");
        }
    }

    public class ExportResult
    {
        public string OutputPath { get; set; }
        public string MapPath { get; set; }
        public string FontFragmentPath { get; set; }
        public string FontMapMessage { get; set; }
        public bool PolishComplete { get; set; }
        public bool RecoveryFailed { get; set; }
        // P0-B：NotRun / Passed / Failed / Skipped；Failed 不静默通过，保留 DWG 与证据路径。
        public string VerificationStatus { get; set; }
        public string VerificationEvidence { get; set; }
        public string VerificationDetail { get; set; }
        public string Summary
        {
            get
            {
                if (string.IsNullOrEmpty(OutputPath)) return "导出失败：无输出文件。";
                if (RecoveryFailed) return "部分成功：请检查环境恢复日志。" + OutputPath;
                if (string.Equals(VerificationStatus, "Failed", StringComparison.Ordinal))
                    return "验证失败：DWG 已保留请人工复核。" +
                        (string.IsNullOrEmpty(VerificationEvidence) ? VerificationDetail : VerificationEvidence);
                if (string.Equals(VerificationStatus, "Passed", StringComparison.Ordinal))
                    return "验证通过：" + OutputPath;
                return (PolishComplete ? "导出完成：" : "部分成功：样式处理未完成。") + OutputPath;
            }
        }
        public bool SavedBeforeExport { get; set; }
        public List<string> Messages { get; set; }

        public ExportResult()
        {
            Messages = new List<string>();
            FontMapMessage = "";
            VerificationStatus = "NotRun";
            VerificationEvidence = "";
            VerificationDetail = "";
        }
    }
}
