using System;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 标注检查的纯计算规则，不依赖 SolidWorks COM，可离线冒烟。
    /// 与 DimLayoutEngine 共用文字框估算与方位判定逻辑。
    /// </summary>
    public static class CheckRules
    {
        public struct Axis
        {
            public bool Vertical;
            public double Fixed, Start, End;
            public Axis(bool vertical, double position, double a, double b)
            {
                Vertical = vertical;
                Fixed = position;
                Start = Math.Min(a,b);
                End = Math.Max(a,b);
            }
            public bool Crosses(Axis b)
            {
                return Vertical != b.Vertical && b.Fixed > Start+.05 && b.Fixed < End-.05
                    && Fixed > b.Start+.05 && Fixed < b.End-.05;
            }
            public bool TooClose(Axis b, double limit)
            {
                double gap = Math.Abs(Fixed-b.Fixed);
                return Vertical == b.Vertical && gap > .05 && gap+.001 < limit &&
                    Math.Min(End,b.End)-Math.Max(Start,b.Start) > .05;
            }
        }

        /// <summary>按视图外框判断尺寸方位，规则与 DimLayoutEngine.Classify 一致。</summary>
        public static string Side(DimItem item, double[] outlineMm)
        {
            if (outlineMm == null || outlineMm.Length < 4)
                return "上";
            double left = outlineMm[0], bottom = outlineMm[1], right = outlineMm[2], top = outlineMm[3];
            double dx = item.OldX - (left + right) / 2;
            double dy = item.OldY - (bottom + top) / 2;
            double nearX = Math.Min(Math.Abs(item.OldX - left), Math.Abs(right - item.OldX));
            double nearY = Math.Min(Math.Abs(item.OldY - bottom), Math.Abs(top - item.OldY));
            bool vertical = nearX <= nearY || Math.Abs(dx) > Math.Abs(dy) * 1.25;
            return vertical
                ? (item.OldX >= (left + right) / 2 ? "右" : "左")
                : (item.OldY >= (bottom + top) / 2 ? "上" : "下");
        }

        internal static double HalfW(DimItem item, string side, double textH)
        {
            return side == "左" || side == "右" ? textH / 2 : Math.Max(item.WidthM, textH) / 2;
        }

        internal static double HalfH(DimItem item, string side, double textH)
        {
            return side == "左" || side == "右" ? Math.Max(item.WidthM, textH) / 2 : textH / 2;
        }

        /// <summary>
        /// 返回文字框在 X/Y 两方向的重叠比例中较小者（0 表示不重叠）。
        /// 比例相对较小文字框计算，与规则文档 D01 判定口径一致。
        /// </summary>
        public static double OverlapRatio(DimItem a, DimItem b, double textH)
        {
            string sa = string.IsNullOrEmpty(a.Side) ? "上" : a.Side;
            string sb = string.IsNullOrEmpty(b.Side) ? "上" : b.Side;
            double aw = HalfW(a, sa, textH), bw = HalfW(b, sb, textH);
            double ah = HalfH(a, sa, textH), bh = HalfH(b, sb, textH);
            double overlapX = Math.Min(a.OldX + aw, b.OldX + bw) - Math.Max(a.OldX - aw, b.OldX - bw);
            double overlapY = Math.Min(a.OldY + ah, b.OldY + bh) - Math.Max(a.OldY - ah, b.OldY - bh);
            if (overlapX <= 0 || overlapY <= 0)
                return 0;
            double minW = 2 * Math.Min(aw, bw);
            double minH = 2 * Math.Min(ah, bh);
            if (minW <= 0 || minH <= 0)
                return 0;
            return Math.Min(overlapX / minW, overlapY / minH);
        }

        public static bool IsOverlap(DimItem a, DimItem b, double textH, double ratio)
        {
            return OverlapRatio(a, b, textH) >= ratio;
        }

        /// <summary>C01 重复标注：文本相同且位置几乎一致（默认 2mm 内）。</summary>
        public static bool IsDuplicate(DimItem a, DimItem b, double toleranceMm)
        {
            if (string.IsNullOrEmpty(a.Text) || a.Text != b.Text)
                return false;
            double dx = Math.Abs(a.OldX - b.OldX);
            double dy = Math.Abs(a.OldY - b.OldY);
            return dx <= toleranceMm && dy <= toleranceMm;
        }

        /// <summary>A05 单位检查：mm 不需标注；出现显式长度单位则给出问题说明。</summary>
        public static string UnitIssue(string text)
        {
            string s = (text ?? "").Trim();
            if (s.Length == 0)
                return null;
            string lower = s.ToLowerInvariant();
            if (lower.Contains("mm") || lower.Contains("厘米") || lower.Contains("inch") ||
                lower.Contains("英寸") || lower.Contains("cm"))
                return "尺寸数字显式带有长度单位，图样以 mm 为单位时不应标注计量单位。";
            return null;
        }
    }
}
