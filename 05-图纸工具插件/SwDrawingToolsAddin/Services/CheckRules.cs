using System;
using System.Collections.Generic;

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

        internal static bool HasMatchingDimensionGeometry(DimItem a, DimItem b)
        {
            if (string.IsNullOrWhiteSpace(a.Text) || a.Text != b.Text ||
                a.Geometry == null || b.Geometry == null) return false;

            foreach (Arc2D first in a.Geometry.Arcs)
                foreach (Arc2D second in b.Geometry.Arcs)
                    if (first.Valid && second.Valid && Math.Abs(first.R - second.R) <= .15 &&
                        SamePoint(first.Cx, first.Cy, second.Cx, second.Cy))
                        return true;

            if (IsThreadCallout(a.Text))
            {
                double[] first = LeaderEnd(a), second = LeaderEnd(b);
                return (first != null && second != null && SamePoint(first[0], first[1], second[0], second[1])) ||
                    MatchesThreadDiameter(a, b) || MatchesThreadDiameter(b, a);
            }

            // 两条尺寸界线可以有不同长度，但应连接同一对测量端点。
            return MatchingExtensionEnds(a, b, true) || MatchingExtensionEnds(a, b, false);
        }

        internal static bool IsSuspectedDuplicate(DimItem a, DimItem b)
        {
            if (IsConfirmedDuplicate(a, b)) return true;
            if (HasMatchingDimensionGeometry(a, b) || IsDuplicate(a, b, 2.0)) return true;
            if (a.TypeCode != 2 || b.TypeCode != 2 || a.Text != b.Text || a.Geometry == null || b.Geometry == null)
                return false;
            double span;
            if (!double.TryParse(a.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out span) || !(span > 0)) return false;
            return MatchingExtensionEnds(a, b, true, span) || MatchingExtensionEnds(a, b, false, span);
        }

        internal static bool IsConfirmedDuplicate(DimItem a, DimItem b)
        {
            if (string.IsNullOrWhiteSpace(a.Text) || a.Text != b.Text || a.TypeCode != b.TypeCode ||
                a.Geometry == null || b.Geometry == null ||
                string.IsNullOrEmpty(a.Geometry.DisplaySignature) ||
                a.Geometry.DisplaySignature != b.Geometry.DisplaySignature) return false;
            return (!string.IsNullOrEmpty(a.MeasurementKey) && a.MeasurementKey == b.MeasurementKey) ||
                (IsThreadCallout(a.Text) && !string.IsNullOrEmpty(a.AttachmentKey) && a.AttachmentKey == b.AttachmentKey);
        }

        internal static bool IsThreadCallout(string text)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(text ?? "", @"(?:^|\s|×)M\d",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        private static double[] LeaderEnd(DimItem item)
        {
            foreach (Segment2D line in item.Geometry.Lines)
            {
                if (!line.Valid || line.Length < 3) continue;
                if (SamePoint(line.X1, line.Y1, item.OldX, item.OldY)) return new[] { line.X2, line.Y2 };
                if (SamePoint(line.X2, line.Y2, item.OldX, item.OldY)) return new[] { line.X1, line.Y1 };
            }
            return null;
        }

        private static bool MatchesThreadDiameter(DimItem leader, DimItem diameter)
        {
            // 倾斜孔径线的中点是孔心；另一种显示方式从两条平行尺寸界线引出。
            foreach (Segment2D across in leader.Geometry.Lines)
            {
                if (!across.Valid || across.Length < 1 || Math.Abs(across.X2 - across.X1) < .1 ||
                    Math.Abs(across.Y2 - across.Y1) < .1) continue;
                double cx = (across.X1 + across.X2) / 2, cy = (across.Y1 + across.Y2) / 2;
                foreach (bool horizontal in new[] { true, false })
                {
                    var ends = ExtensionEnds(diameter, horizontal);
                    double along = horizontal ? cx : cy, normal = horizontal ? cy : cx;
                    foreach (double[] p in ends)
                        foreach (double[] q in ends)
                        {
                            double first = p[horizontal ? 0 : 1], second = q[horizontal ? 0 : 1];
                            if (Math.Abs(Math.Abs(first - second) - across.Length) > .15 ||
                                Math.Abs((first + second) / 2 - along) > .15) continue;
                            double n1 = p[horizontal ? 1 : 0], n2 = q[horizontal ? 1 : 0];
                            if (Math.Abs(n1 - n2) <= .15 && Math.Abs((n1 + n2) / 2 - normal) <= across.Length * 1.5)
                                return true;
                        }
                }
            }
            return false;
        }

        private static bool MatchingExtensionEnds(DimItem a, DimItem b, bool horizontal, double projectedSpan = 0)
        {
            var first = ExtensionEnds(a, horizontal);
            var second = ExtensionEnds(b, horizontal);
            double? firstMatch = null;
            foreach (double[] p in first)
                foreach (double[] q in second)
                {
                    int i = horizontal ? 0 : 1, j = 1 - i;
                    if (Math.Abs(p[i] - q[i]) > .15 ||
                        Math.Abs(p[j] - q[j]) > (projectedSpan > 0 ? projectedSpan * 1.5 : .15)) continue;
                    double along = horizontal ? p[0] : p[1];
                    if (firstMatch.HasValue &&
                        (projectedSpan > 0 ? Math.Abs(Math.Abs(firstMatch.Value - along) - projectedSpan) <= .15 :
                            Math.Abs(firstMatch.Value - along) > .3)) return true;
                    firstMatch = along;
                }
            return false;
        }

        private static List<double[]> ExtensionEnds(DimItem item, bool horizontal)
        {
            var ends = new List<double[]>();
            foreach (Segment2D line in item.Geometry.Lines)
            {
                double axis1 = horizontal ? line.Y1 : line.X1;
                double axis2 = horizontal ? line.Y2 : line.X2;
                double along = horizontal ? line.X2 - line.X1 : line.Y2 - line.Y1;
                double anchor = horizontal ? item.OldY : item.OldX;
                if (!line.Valid || Math.Abs(along) > .05 || Math.Abs(axis2 - axis1) < 1 ||
                    anchor < Math.Min(axis1, axis2) - 4 || anchor > Math.Max(axis1, axis2) + 4) continue;
                bool firstIsFixed = Math.Abs(axis1 - anchor) > Math.Abs(axis2 - anchor);
                ends.Add(firstIsFixed ? new[] { line.X1, line.Y1 } : new[] { line.X2, line.Y2 });
            }
            return ends;
        }

        private static bool SamePoint(double ax, double ay, double bx, double by)
        {
            return Math.Abs(ax - bx) <= .15 && Math.Abs(ay - by) <= .15;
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
