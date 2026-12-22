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
        // 国标自动布局：对视图外部线性尺寸按层位重新排布（小尺寸在内、大尺寸在外，层间距统一）。
        // 默认关闭，只有显式开启或点击“自动布局（国标）”时参与分析；仍先预览、勾选后再应用。
        public bool AutoArrange { get; set; }
        public double AutoFirstMm { get; set; }
        public double AutoSpacingMm { get; set; }
        public double AutoMaxMoveMm { get; set; }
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
            AutoArrange = false;
            AutoFirstMm = 7;
            AutoSpacingMm = 7;
            AutoMaxMoveMm = 60;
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
        public string DuplicateReview { get; set; }
        public bool NeedsReview { get { return !string.IsNullOrEmpty(DuplicateReview); } }
        internal string MeasurementKey;
        internal string AttachmentKey;

        [ScriptIgnore]
        public IAnnotation Annotation { get; set; }

        [ScriptIgnore]
        public IDisplayDimension DisplayDimension { get; set; }

        [ScriptIgnore]
        public bool Hidden { get; set; }

        [ScriptIgnore]
        public bool OldOffsetText { get; set; }

        /// <summary>实际文字框（图纸 mm，已按锚点换算）；布局判定与检查共用同一口径。</summary>
        [ScriptIgnore]
        public List<TextRect> TextRects { get; set; }

        /// <summary>该标注实际显示几何（文字框、尺寸线/尺寸界线/引线、圆弧）；国标自动布局据此识别尺寸线走向与跨度。</summary>
        [ScriptIgnore]
        public TextGeometry Geometry { get; set; }

        /// <summary>布局“文字压线/文字重叠”定位时的聚焦范围 [left,bottom,right,top]（mm）。</summary>
        [ScriptIgnore]
        public double[] ConflictBox { get; set; }

        /// <summary>冲突线/重叠文字的所属标注，定位时与自身标注一并只选中这些对象。</summary>
        [ScriptIgnore]
        public List<IAnnotation> ConflictAnnotations { get; set; }

        internal void AddConflictAnnotation(IAnnotation annotation)
        {
            if (annotation == null || ReferenceEquals(annotation, Annotation)) return;
            if (ConflictAnnotations == null) ConflictAnnotations = new List<IAnnotation>();
            foreach (IAnnotation existing in ConflictAnnotations)
                if (ReferenceEquals(existing, annotation)) return;
            ConflictAnnotations.Add(annotation);
        }

        internal void MergeConflictBox(double[] box)
        {
            if (box == null || box.Length < 4) return;
            if (ConflictBox == null || ConflictBox.Length < 4) { ConflictBox = (double[])box.Clone(); return; }
            ConflictBox[0] = Math.Min(ConflictBox[0], box[0]);
            ConflictBox[1] = Math.Min(ConflictBox[1], box[1]);
            ConflictBox[2] = Math.Max(ConflictBox[2], box[2]);
            ConflictBox[3] = Math.Max(ConflictBox[3], box[3]);
        }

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
        public bool AutoLayoutEnabled { get; set; }
        public int AutoCandidateCount { get; set; }
        public int AutoMovedCount { get; set; }
        public int AutoKeptCount { get; set; }
        public int AutoLimitedCount { get; set; }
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
        // 导出阶段耗时（毫秒）：key=阶段名，value=耗时文本，供进度窗口与日志展示。
        public System.Collections.Generic.List<string> Stages { get; set; }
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
        // 导出阶段耗时（毫秒），供进度窗口与日志显示；不参与成功/失败判定。
        public string TimingText { get; set; }
        public List<string> Messages { get; set; }

        public ExportResult()
        {
            Messages = new List<string>();
            FontMapMessage = "";
            VerificationStatus = "NotRun";
            VerificationEvidence = "";
            VerificationDetail = "";
            Stages = new System.Collections.Generic.List<string>();
        }
    }
}
