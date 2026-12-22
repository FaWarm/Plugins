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

        public LayoutOptions()
        {
            GapMm = 4;
            MaxMoveMm = 15;
            MarginMm = 5;
            TextHeightMm = 3.5;
            IncludeNonLinear = false;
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
        public bool Locked { get; internal set; }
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
        internal string SheetName;
        internal bool Applied;
        public string Document { get; set; }
        public int SegmentCount { get; set; }
        public int MissingGeometryViews { get; set; }
        public int ViewCount { get; set; }
        public int DimensionCount { get; set; }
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
        public string Summary
        {
            get
            {
                if (string.IsNullOrEmpty(OutputPath)) return "导出失败：无输出文件。";
                if (RecoveryFailed) return "部分成功：请检查环境恢复日志。" + OutputPath;
                return (PolishComplete ? "导出完成：" : "部分成功：样式处理未完成。") + OutputPath;
            }
        }
        public bool SavedBeforeExport { get; set; }
        public List<string> Messages { get; set; }

        public ExportResult()
        {
            Messages = new List<string>();
            FontMapMessage = "";
        }
    }
}
