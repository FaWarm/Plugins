using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 工程图尺寸布局算法（纯计算，不依赖 SolidWorks COM，可离线冒烟）。
    /// 坐标单位为 mm。策略：保留工程图中已经合理的尺寸定位，默认仅处理文字框严重重叠，
    /// 沿垂直于尺寸文字方向、朝远离视图中心的方向做最小位移。
    /// </summary>
    public static class DimLayoutEngine
    {
        private const double Eps = 0.2;

        public static void Plan(List<DimItem> items, double[] outlineMm, LayoutOptions options)
        {
            Plan(items, outlineMm, options, new LayoutSpace());
        }

        public static void Plan(List<DimItem> items, double[] outlineMm, LayoutOptions options, LayoutSpace space)
        {
            if (items == null || items.Count == 0 || outlineMm == null || outlineMm.Length < 4 || options == null)
                return;

            if (!(options.MaxMoveMm >= 0) || double.IsInfinity(options.MaxMoveMm))
                throw new ArgumentOutOfRangeException("MaxMoveMm");
            double left = outlineMm[0];
            double bottom = outlineMm[1];
            double right = outlineMm[2];
            double top = outlineMm[3];
            double midX = (left + right) / 2;
            double midY = (bottom + top) / 2;
            double gap = Math.Max(0, options.GapMm);
            double textH = Math.Max(1, options.TextHeightMm);
            space.AvoidPadMm = options.AvoidPadMm;

            foreach (DimItem item in items)
            {
                item.NewX = item.OldX;
                item.NewY = item.OldY;
                item.Moved = false;
                item.Skipped = false;
                item.Reason = "";
                Classify(item, left, bottom, right, top);

                if (item.Hidden)
                {
                    item.Skipped = true;
                    item.Reason = "不可见或可见性未知，保持原位";
                    continue;
                }
                if (item.Locked)
                {
                    item.Skipped = true;
                    item.Reason = "已锁定，保持原位";
                    continue;
                }
                if (item.WidthM <= 0) item.WidthM = EstimateWidth(item.Text, textH);
                if (IsNonLinear(item) && !options.IncludeNonLinear)
                {
                    item.Skipped = true;
                    item.Reason = "非线性尺寸（半径/直径/角度）保持原位";
                    continue;
                }

            }

            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i];
                for (int j = i + 1; j < items.Count; j++)
                {
                    var b = items[j];
                    if (a.Hidden || b.Hidden || (a.Skipped && b.Skipped) || !BoxesOverlap(a, b, textH)) continue;
                    var mover = a.Skipped ? b : b.Skipped ? a : ChooseMover(a, b, midX, midY);
                    var other = mover == a ? b : a;
                    bool vertical = IsVertical(mover);
                    double sign = Direction(mover);
                    double start = vertical
                        ? sign * (other.NewX - mover.OldX) + HalfW(mover, textH) + HalfW(other, textH)
                        : sign * (other.NewY - mover.OldY) + HalfH(mover, textH) + HalfH(other, textH);
                    Place(mover, items, space, options.MaxMoveMm, textH, start + gap + .1, "文字重叠");
                }
            }
            foreach (var item in items)
            {
                if (item.Skipped || item.Moved) continue;
                if (options.FixLineConflicts && space.HitsLine(item.OldX, item.OldY,
                    HalfW(item, textH) * .75, HalfH(item, textH) * .75))
                    Place(item, items, space, options.MaxMoveMm, textH, .5, "文字压线");
                else item.Reason = "保持原位置";
            }
        }

        private static int Direction(DimItem item)
        {
            return item.Side == "右" || item.Side == "上" ? 1 : -1;
        }

        private static void Place(DimItem item, List<DimItem> items, LayoutSpace space,
            double limit, double height, double start, string reason)
        {
            if (item.OldOffsetText)
            {
                item.Skipped = true;
                item.Reason = reason + "，偏移文字保留原位待复核";
                return;
            }
            double w = HalfW(item, height), h = HalfH(item, height);
            string obstacle = "移动上限";
            bool vertical = IsVertical(item);
            for (double shift = start; shift <= limit; shift += .5)
            {
                double x = item.OldX + (vertical ? Direction(item) * shift : 0);
                double y = item.OldY + (vertical ? 0 : Direction(item) * shift);
                obstacle = space.Obstacle(x, y, w, h);
                if (obstacle == "图纸留边" || obstacle == "相邻视图") break;
                if (obstacle != null) continue;
                foreach (var other in items)
                {
                    if (other == item || other.Hidden) continue;
                    // Any proposal may be unchecked, locked or fail to move.
                    double width = w + HalfW(other, height), tall = h + HalfH(other, height);
                    if ((Math.Abs(x - other.NewX) < width && Math.Abs(y - other.NewY) < tall) ||
                        (Math.Abs(x - other.OldX) < width && Math.Abs(y - other.OldY) < tall))
                    {
                        obstacle = "其他标注";
                        break;
                    }
                }
                if (obstacle != null) continue;
                item.NewX = x;
                item.NewY = y;
                item.Moved = true;
                item.Reason = reason + "，向外移动 " + shift.ToString("0.0") + " mm";
                return;
            }
            item.Skipped = true;
            item.Reason = reason + "，受" + obstacle + "限制，保留原位待复核";
        }

        /// <summary>
        /// 判断文字沿哪个方向排布：上/下尺寸文字水平，左/右尺寸文字竖直。
        /// 先按与视图四条边的距离判断，再退回到相对视图中心的方位判断。
        /// 这样既能识别视图外侧尺寸，也能保留视图内部已有的链尺寸。
        /// </summary>
        private static void Classify(DimItem item, double left, double bottom, double right, double top)
        {
            double dx = item.OldX - (left + right) / 2;
            double dy = item.OldY - (bottom + top) / 2;
            double nearX = Math.Min(Math.Abs(item.OldX - left), Math.Abs(right - item.OldX));
            double nearY = Math.Min(Math.Abs(item.OldY - bottom), Math.Abs(top - item.OldY));

            bool vertical = nearX <= nearY || Math.Abs(dx) > Math.Abs(dy) * 1.25;
            if (vertical)
                item.Side = item.OldX >= (left + right) / 2 ? "右" : "左";
            else
                item.Side = item.OldY >= (bottom + top) / 2 ? "上" : "下";
        }

        private static bool IsVertical(DimItem item)
        {
            return item.Side == "左" || item.Side == "右";
        }

        private static bool IsNonLinear(DimItem item)
        {
            if (item.TypeCode > 0 && item.TypeName != null)
            {
                string t = item.TypeName.ToLowerInvariant();
                if (t.Contains("diam") || t.Contains("radi") || t.Contains("angular") || t.Contains("hole"))
                    return true;
            }
            string text = item.Text ?? "";
            return text.IndexOf("%%c", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.StartsWith("R", StringComparison.OrdinalIgnoreCase);
        }

        public static double EstimateWidth(string text, double textHeightMm)
        {
            string s = (text ?? "").Trim();
            double h = Math.Max(1, textHeightMm);
            if (s.Length == 0)
                return h * 3;
            double w = s.Length * h * 0.62;
            return Math.Max(h * 2, w);
        }

        private static double HalfW(DimItem item, double textH)
        {
            return IsVertical(item) ? textH / 2 : Math.Max(item.WidthM, textH) / 2;
        }

        private static double HalfH(DimItem item, double textH)
        {
            return IsVertical(item) ? Math.Max(item.WidthM, textH) / 2 : textH / 2;
        }

        private static bool BoxesOverlap(DimItem a, DimItem b, double textH)
        {
            double aw = HalfW(a, textH);
            double bw = HalfW(b, textH);
            double ah = HalfH(a, textH);
            double bh = HalfH(b, textH);

            // 只有文字框在 X/Y 两个方向都几乎完全重合时才处理。
            // 普通相邻尺寸即使有少量交叠也保持原样，避免连锁推动破坏工程图布局。
            double overlapX = Math.Min(a.NewX + aw, b.NewX + bw) - Math.Max(a.NewX - aw, b.NewX - bw);
            double overlapY = Math.Min(a.NewY + ah, b.NewY + bh) - Math.Max(a.NewY - ah, b.NewY - bh);
            double minW = 2 * Math.Min(aw, bw);
            double minH = 2 * Math.Min(ah, bh);
            return overlapX > minW * 0.8 && overlapY > minH * 0.8;
        }

        private static DimItem ChooseMover(DimItem a, DimItem b, double midX, double midY)
        {
            double oa = IsVertical(a) ? Math.Abs(a.NewX - midX) : Math.Abs(a.NewY - midY);
            double ob = IsVertical(b) ? Math.Abs(b.NewX - midX) : Math.Abs(b.NewY - midY);
            if (Math.Abs(oa - ob) > Eps)
                return oa > ob ? a : b;
            return string.Compare(a.Name, b.Name, StringComparison.Ordinal) > 0 ? a : b;
        }
    }
}
