using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>P1-D 页范围：当前页 / 指定页 / 全部页。</summary>
    public sealed class PageScopeSpec
    {
        public string Scope = "当前页";
        public string SheetName = "";

        public bool Includes(string sheet, string active, ICollection<string> all = null)
        {
            if (string.IsNullOrEmpty(sheet)) return false;
            if (Scope == "全部页") return true;
            if (Scope == "指定页") return string.Equals(SheetName, sheet, StringComparison.Ordinal);
            return string.Equals(sheet, active, StringComparison.Ordinal);
        }
    }

    public sealed class DetailViewInfo
    {
        public string Name;
        public int Type;
        public double Scale;
        public string Reason;
    }

    /// <summary>单页比例与视图统计。</summary>
    public sealed class SheetPageInfo
    {
        public string Name;
        public double WidthMm, HeightMm;
        public double SheetScale;
        public int ViewCount;
        public List<DetailViewInfo> DetailViews = new List<DetailViewInfo>();
        public string Note = "";
    }

    /// <summary>P1-D 多页扫描报告。</summary>
    public sealed class PageReport
    {
        public string Document;
        public string ActiveSheet;
        public string Scope;
        public string RestoredSheet;
        public List<SheetPageInfo> Sheets = new List<SheetPageInfo>();
        public List<string> Warnings = new List<string>();
        public bool Restored { get { return string.Equals(ActiveSheet, RestoredSheet, StringComparison.Ordinal); } }

        public string Summary()
        {
            int views = 0, details = 0;
            foreach (SheetPageInfo s in Sheets) { views += s.ViewCount; details += s.DetailViews.Count; }
            return "页 " + Sheets.Count + "，视图 " + views + "，局部放大 " + details +
                   "，恢复活动页 " + (Restored ? "成功" : "失败");
        }
    }

    /// <summary>P1-D 比例判定纯逻辑，供离线测试。</summary>
    public static class PageRules
    {
        /// <summary>SolidWorks 局部视图类型为 3；名称含 局部/Detail 也纳入候选。</summary>
        public static bool IsDetail(int type, string name, double scale, double sheetScale)
        {
            string n = name ?? "";
            bool byType = type == 3;
            bool byName = n.IndexOf("局部", StringComparison.Ordinal) >= 0 ||
                          n.IndexOf("detail", StringComparison.OrdinalIgnoreCase) >= 0;
            bool different = sheetScale <= 0 || Math.Abs(scale - sheetScale) > 1e-6;
            return (byType || byName) && different;
        }

        /// <summary>取出现次数最多的比例为页比例；无可用比例时返回 -1。</summary>
        public static double SheetScaleOf(List<double> scales)
        {
            if (scales == null || scales.Count == 0) return -1;
            double best = -1; int bestCount = 0;
            foreach (double s in scales)
            {
                if (!(s > 0)) continue;
                int count = 0;
                foreach (double t in scales) if (Math.Abs(s - t) < 1e-6) count++;
                if (count > bestCount || (count == bestCount && s > best)) { best = s; bestCount = count; }
            }
            return best;
        }

        public static double ModeScale(List<double> scales)
        {
            return SheetScaleOf(scales);
        }

        public static string ScaleText(double scale)
        {
            if (!(scale > 0)) return "未知";
            double denom = 1 / scale;
            if (Math.Abs(denom - Math.Round(denom)) < 1e-3) return "1:" + Math.Round(denom).ToString("0");
            return scale.ToString("0.###");
        }
    }
}
