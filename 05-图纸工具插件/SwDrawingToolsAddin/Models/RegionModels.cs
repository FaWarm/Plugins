using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>P1-A：视图范围识别选项。只影响识别/展示，不改变图纸或导出。</summary>
    public class RegionOptions
    {
        /// <summary>模板无闭合外框时，纸张留边（mm）。</summary>
        public double Inset = 5;
        /// <summary>判断视图本体是否算入框内的重叠比例下限。</summary>
        public double InsideRatio = 0.98;
        /// <summary>框外距离小于该值时标为待复核，不自动归类辅助视图。</summary>
        public double UncertainMm = 10;
    }

    /// <summary>矩形：left, bottom, right, top，纸面 mm。</summary>
    public sealed class RegionRect
    {
        public double Left, Bottom, Right, Top;
        public RegionRect(double l, double b, double r, double t)
        { Left = l; Bottom = b; Right = r; Top = t; }
        public bool Valid { get { return Right > Left && Top > Bottom; } }
        public double Width { get { return Right - Left; } }
        public double Height { get { return Top - Bottom; } }
        public double Area { get { return Valid ? Width * Height : 0; } }
        public RegionRect Clone() { return new RegionRect(Left, Bottom, Right, Top); }
        public void Union(RegionRect other)
        {
            if (other == null || !other.Valid) return;
            if (!Valid) { Left = other.Left; Bottom = other.Bottom; Right = other.Right; Top = other.Top; return; }
            Left = Math.Min(Left, other.Left); Bottom = Math.Min(Bottom, other.Bottom);
            Right = Math.Max(Right, other.Right); Top = Math.Max(Top, other.Top);
        }
    }

    /// <summary>单视图识别结果。Classification: 框内 / 跨框 / 框外 / 无法判定。</summary>
    public sealed class ViewRegion
    {
        public string Name;
        public int ViewType;
        public string ViewTypeName;
        public RegionRect Body = new RegionRect(0, 0, 0, 0);
        public RegionRect Markups = new RegionRect(0, 0, 0, 0);
        public RegionRect Combined = new RegionRect(0, 0, 0, 0);
        public string Classification = "无法判定";
        public string Basis = "";
        public int DimensionCount;
        public int OutsideCount;
        public int D07Count;
        public bool ProjectionMissing;
        public bool IsAuxiliary;
        public bool IncludeInCheck = true;
        public List<string> OutsideObjects = new List<string>();
    }

    /// <summary>P1-A 范围选择的纯逻辑，供离线测试；不修改图纸。</summary>
    public static class RegionSelection
    {
        /// <summary>标记/取消辅助视图，并同步参与检查状态：辅助视图默认不参与检查汇总。</summary>
        public static void ToggleAuxiliary(ViewRegion view)
        {
            if (view == null) return;
            view.IsAuxiliary = !view.IsAuxiliary;
            view.IncludeInCheck = !view.IsAuxiliary;
        }

        /// <summary>恢复全部视图参与检查，清除辅助标记。</summary>
        public static void SelectAll(RegionReport report)
        {
            if (report == null) return;
            foreach (ViewRegion v in report.Views)
            {
                v.IsAuxiliary = false;
                v.IncludeInCheck = true;
            }
        }

        /// <summary>收起辅助视图明细后应可见的视图数量。</summary>
        public static int VisibleCount(RegionReport report, bool collapsed)
        {
            if (report == null) return 0;
            if (!collapsed) return report.Views.Count;
            int n = 0;
            foreach (ViewRegion v in report.Views) if (!v.IsAuxiliary) n++;
            return n;
        }
    }

    /// <summary>P1-A 报告。FrameFrom 为模板/估算；TableZones 无法定位时保留待复核标记。</summary>
    public sealed class RegionReport
    {
        public string Document;
        public string SheetName;
        public double SheetWidth, SheetHeight;
        public RegionRect Paper = new RegionRect(0, 0, 0, 0);
        public RegionRect Frame = new RegionRect(0, 0, 0, 0);
        public string FrameFrom = "估算";
        public string FrameNote = "";
        public readonly List<double[][]> TemplateCellPolygons = new List<double[][]>();
        public List<RegionRect> TableZones = new List<RegionRect>();
        public List<string> TableNotes = new List<string>();
        public List<ViewRegion> Views = new List<ViewRegion>();
        public List<string> Warnings = new List<string>();
        public int TotalDimensions;
        public int TotalOutside;
        public int TotalD07;

        public string Summary()
        {
            int inside = 0, cross = 0, outside = 0, unknown = 0;
            foreach (ViewRegion v in Views)
            {
                if (v.Classification == "框内") inside++;
                else if (v.Classification == "跨框") cross++;
                else if (v.Classification == "框外") outside++;
                else unknown++;
            }
            return "视图 " + Views.Count + "（框内 " + inside + " / 跨框 " + cross +
                   " / 框外 " + outside + " / 无法判定 " + unknown + "），尺寸 " + TotalDimensions +
                   "，越界 " + TotalOutside + "（D07 " + TotalD07 + "），图框 " + FrameFrom;
        }
    }
}
