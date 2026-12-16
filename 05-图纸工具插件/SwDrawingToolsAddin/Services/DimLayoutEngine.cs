using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 工程图尺寸布局算法（纯计算，不依赖 SolidWorks COM，可离线冒烟）。
    /// 坐标单位为 mm。策略：保留工程图中已经合理的尺寸定位，仅当文字框真正重叠时，
    /// 沿垂直于尺寸文字方向、朝远离视图中心的方向做最小位移。
    /// </summary>
    public static class DimLayoutEngine
    {
        private const double Eps = 0.2;

        public static void Plan(List<DimItem> items, double[] outlineMm, LayoutOptions options)
        {
            if (items == null || items.Count == 0 || outlineMm == null || outlineMm.Length < 4 || options == null)
                return;

            double left = outlineMm[0];
            double bottom = outlineMm[1];
            double right = outlineMm[2];
            double top = outlineMm[3];
            double midX = (left + right) / 2;
            double midY = (bottom + top) / 2;
            double gap = Math.Max(0, options.GapMm);
            double textH = Math.Max(1, options.TextHeightMm);

            foreach (DimItem item in items)
            {
                item.NewX = item.OldX;
                item.NewY = item.OldY;
                item.Moved = false;
                item.Skipped = false;
                item.Reason = "";
                Classify(item, left, bottom, right, top);

                if (IsNonLinear(item) && !options.IncludeNonLinear)
                {
                    item.Skipped = true;
                    item.Reason = "非线性尺寸（半径/直径/角度）保持原位";
                    continue;
                }
                if (item.WidthM <= 0)
                    item.WidthM = EstimateWidth(item.Text, textH);
            }

            ResolveCollisions(items, midX, midY, gap, textH);

            foreach (DimItem item in items)
            {
                if (item.Skipped)
                    continue;
                double dx = Math.Abs(item.NewX - item.OldX);
                double dy = Math.Abs(item.NewY - item.OldY);
                item.Moved = dx > Eps || dy > Eps;
                if (item.Moved)
                {
                    double shift = IsVertical(item) ? dx : dy;
                    item.Reason = "为避免文字重叠，向外移动 " + shift.ToString("0.0") + " mm";
                }
                else
                {
                    item.Reason = "保持原位置（无重叠）";
                }
            }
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

        /// <summary>
        /// 找到第一对几乎完全重合的尺寸，把更靠外的那个沿远离视图中心的方向推到刚好分离。
        /// 更靠外者先动，可以保持“总尺寸在最外、分段尺寸在内”的工程图习惯。
        /// </summary>
        private static void ResolveCollisions(List<DimItem> items,
            double midX, double midY, double gap, double textH)
        {
            int maxPasses = Math.Max(50, items.Count * 12);
            double step = textH + gap;

            for (int pass = 0; pass < maxPasses; pass++)
            {
                bool changed = false;
                for (int i = 0; i < items.Count && !changed; i++)
                {
                    DimItem a = items[i];
                    if (a.Skipped)
                        continue;
                    for (int j = i + 1; j < items.Count; j++)
                    {
                        DimItem b = items[j];
                        if (b.Skipped)
                            continue;
                        if (!BoxesOverlap(a, b, textH))
                            continue;

                        DimItem mover = ChooseMover(a, b, midX, midY);
                        PushApart(mover, a == mover ? b : a, gap, textH, step);
                        changed = true;
                        break;
                    }
                }
                if (!changed)
                    return;
            }
        }

        private static DimItem ChooseMover(DimItem a, DimItem b, double midX, double midY)
        {
            double oa = IsVertical(a) ? Math.Abs(a.NewX - midX) : Math.Abs(a.NewY - midY);
            double ob = IsVertical(b) ? Math.Abs(b.NewX - midX) : Math.Abs(b.NewY - midY);
            if (Math.Abs(oa - ob) > Eps)
                return oa > ob ? a : b;
            return string.Compare(a.Name, b.Name, StringComparison.Ordinal) > 0 ? a : b;
        }

        private static void PushApart(DimItem mover, DimItem other,
            double gap, double textH, double step)
        {
            double limit = (textH + gap) * 2;

            if (IsVertical(mover))
            {
                double start = mover.NewX;
                double sign = mover.Side == "右" ? 1 : -1;
                double need = HalfW(mover, textH) + HalfW(other, textH) + gap -
                              Math.Abs(mover.NewX - other.NewX) + 0.1;
                if (need > 0)
                    mover.NewX += sign * Math.Max(need, step * 0.25);
                if (Math.Abs(mover.NewX - start) > limit)
                    mover.NewX = start + sign * limit;
            }
            else
            {
                double start = mover.NewY;
                double sign = mover.Side == "上" ? 1 : -1;
                double need = HalfH(mover, textH) + HalfH(other, textH) + gap -
                              Math.Abs(mover.NewY - other.NewY) + 0.1;
                if (need > 0)
                    mover.NewY += sign * Math.Max(need, step * 0.25);
                if (Math.Abs(mover.NewY - start) > limit)
                    mover.NewY = start + sign * limit;
            }
        }
    }
}
