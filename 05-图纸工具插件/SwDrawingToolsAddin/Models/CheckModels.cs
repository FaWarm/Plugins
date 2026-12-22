using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>标注检查选项。阈值与"尺寸标注规则与检查规范.md"保持一致。</summary>
    public class CheckOptions
    {
        /// <summary>字高，用于估算文字框宽度，mm。</summary>
        public double TextHeightMm { get; set; }
        /// <summary>D01 文字框重叠判定比例（两方向均超过较小框的该比例）。</summary>
        public double OverlapRatio { get; set; }
        /// <summary>D03 同侧平行尺寸间距推荐下限，mm（教材推荐值，非国标强制）。</summary>
        public double MinLineGapMm { get; set; }
        public bool Crossings = true, Spacing = true, Projection = true, Bounds = true;
        /// <summary>实际文字框（墨迹框口径）重叠比例阈值；用于 D01 精确判定。</summary>
        public double PreciseOverlapRatio { get; set; }
        public double Inset = 5;
        public bool CheckLayers { get; set; }
        public bool CheckDuplicates { get; set; }

        public CheckOptions()
        {
            TextHeightMm = 3.5;
            OverlapRatio = 0.8;
            PreciseOverlapRatio = TextLineRules.PreciseOverlapRatio;
            MinLineGapMm = 5.0;
            CheckLayers = true;
            CheckDuplicates = true;
        }
    }

    /// <summary>单条检查结果，E/W/I 三级，与规则文档检查项 ID 对应。</summary>
    public class CheckIssue
    {
        internal SolidWorks.Interop.sldworks.IAnnotation[] Targets;
        /// <summary>定位视图框 [left,bottom,right,top]（mm）：实际文字框与冲突图线的并集，定位时只聚焦这里。</summary>
        public double[] FocusBox { get; set; }
        public string Id { get; set; }
        public string Level { get; set; }
        public string Category { get; set; }
        public string Title { get; set; }
        public string ViewName { get; set; }
        public string ObjectName { get; set; }
        public string Detail { get; set; }
        public string Suggestion { get; set; }

        public CheckIssue()
        {
            Id = "";
            Level = "I";
            Category = "";
            Title = "";
            ViewName = "";
            ObjectName = "";
            Detail = "";
            Suggestion = "";
        }
    }

    /// <summary>一次检查的完整结果，含自动检查项与需人工复核的检查项清单。</summary>
    public class CheckReport
    {
        internal SolidWorks.Interop.sldworks.ModelDoc2 Source;
        internal string SheetName;
        public string Document { get; set; }
        public string CreatedAt { get; set; }
        public int HiddenCount, AxisCount, MissingViews;
        /// <summary>P1-B 精度统计：实际文字块数/回退估算次数/实际线段与圆弧数/精确配对数。</summary>
        public int ActualTextCount, EstimatedTextCount, ActualLineCount, ActualArcCount, PrecisePairCount;
        public int ScannedViews { get; set; }
        public int ScannedAnnotations { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
        public int InfoCount { get; set; }
        public List<CheckIssue> Issues { get; set; }
        public List<string> ManualReview { get; set; }

        public CheckReport()
        {
            Issues = new List<CheckIssue>();
            ManualReview = new List<string>();
            CreatedAt = DateTime.Now.ToString("s");
        }

        public void Recount()
        {
            ErrorCount = 0;
            WarningCount = 0;
            InfoCount = 0;
            foreach (CheckIssue issue in Issues)
            {
                if (issue.Level == "E") ErrorCount++;
                else if (issue.Level == "W") WarningCount++;
                else InfoCount++;
            }
        }
    }
}
