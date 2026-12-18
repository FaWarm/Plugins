using System;
using System.Collections.Generic;
using System.Globalization;

namespace SwDrawingToolsAddin
{
    /// <summary>国标自动布局的统计结果（纯数据，可离线冒烟）。</summary>
    public sealed class AutoLayoutStats
    {
        public bool Enabled;
        public int CandidateCount;
        public int MovedCount;
        public int KeptCount;
        public int LimitedCount;
        public readonly List<string> Notes = new List<string>();
        internal readonly HashSet<DimItem> Blocked = new HashSet<DimItem>();

        public void Add(AutoLayoutStats other)
        {
            if (other == null) return;
            Enabled |= other.Enabled;
            CandidateCount += other.CandidateCount;
            MovedCount += other.MovedCount;
            KeptCount += other.KeptCount;
            LimitedCount += other.LimitedCount;
            Notes.AddRange(other.Notes);
        }
    }

    internal sealed class AutoDimPlan
    {
        public DimItem Item;
        public string Side;
        public bool Horizontal;
        public double Ux, Uy;
        public double Nx, Ny;
        public double Off;
        public double Span;
        public double SpanMin, SpanMax;
        public double From, To;
        public int Layer;
        public double TargetOff;
        public double Delta;
        public double Dx, Dy;
        public bool Accepted;
        public bool Settled;
        public bool LimitedInwardMove;
        public double InnerExtent;
        public double OuterExtent;
    }

    /// <summary>
    /// 国标自动布局（第二层：图面排布）：对视图外部水平/竖直线性尺寸按层位重新排布。
    /// 依据：GB/T 4458.4—2003 4.2.2（平行尺寸线大尺寸在外、小尺寸在内，避免与尺寸界线相交）；
    /// 教材推荐（尺寸线与轮廓、尺寸线与尺寸线间距 5～10 mm，默认 7 mm，可配置）；
    /// “外部优先”与“尺寸线相互平行、整齐排列”的制图通则。
    /// 约束：只处理尺寸线在视图本体包围框之外、文字朝向为水平/竖直、可读取实际几何的线性尺寸；
    /// 半径/直径/角度/孔标注/引线、内部尺寸、斜向尺寸、锁定/隐藏/偏移文字、非线性项保持原位，
    /// 由既有冲突整理处理；目标位置受纸张留边/邻视图/避让区/其他标注图线与文字约束，
    /// 不满足时保留原位并记录“待复核”。
    /// </summary>
    public static class AutoLayoutPlanner
    {
        internal const double ParallelTol = 0.03;      // 约 1.7°
        internal const double AnchorTolMm = 0.25;      // 标注点须落在尺寸线上
        internal const double OffsetToleranceMm = 0.25; // 已在目标层位容差内不移动
        internal const double IntervalOverlapMm = 0.20; // 投影区间重叠超过该值须分层
        internal const double DefaultFirstMm = 7.0;
        internal const double DefaultSpacingMm = 7.0;
        internal const double DefaultMaxMoveMm = 60.0;

        public static AutoLayoutStats Plan(List<DimItem> items, LayoutSpace space, LayoutOptions options, double textH)
        {
            var stats = new AutoLayoutStats { Enabled = true };
            if (items == null || items.Count == 0 || space == null || options == null) return stats;
            double[] body = space.BodyBounds;
            if (body == null || body.Length < 4) return stats;

            double first = Sanitize(options.AutoFirstMm, DefaultFirstMm, 0.5);
            double spacing = Sanitize(options.AutoSpacingMm, DefaultSpacingMm, 1.0);
            double maxMove = Sanitize(options.AutoMaxMoveMm, DefaultMaxMoveMm, 0.0);

            var groups = new Dictionary<string, List<AutoDimPlan>>();
            foreach (string side in new[] { "上", "下", "左", "右" })
                groups[side] = new List<AutoDimPlan>();

            foreach (DimItem item in items)
            {
                if (item == null) continue;
                if (item.Hidden || item.Locked || item.Skipped || item.OldOffsetText) continue;
                if (item.TypeCode != 0 && item.TypeCode != 2) continue; // 仅线性尺寸（2）；未知类型留给既有流程
                AutoDimPlan plan = TryMeasure(item, body);
                if (plan == null) continue;
                stats.CandidateCount++;
                groups[plan.Side].Add(plan);
            }

            foreach (string side in new[] { "上", "下", "左", "右" })
            {
                List<AutoDimPlan> arr = groups[side];
                arr.Sort(delegate(AutoDimPlan a, AutoDimPlan b)
                {
                    int c = a.Span.CompareTo(b.Span);
                    if (c != 0) return c;
                    c = a.Off.CompareTo(b.Off);
                    if (c != 0) return c;
                    c = string.CompareOrdinal(a.Item.Name, b.Item.Name);
                    if (c != 0) return c;
                    return string.CompareOrdinal(a.Item.OldX.ToString("0.###", CultureInfo.InvariantCulture) + "," +
                        a.Item.OldY.ToString("0.###", CultureInfo.InvariantCulture),
                        b.Item.OldX.ToString("0.###", CultureInfo.InvariantCulture) + "," +
                        b.Item.OldY.ToString("0.###", CultureInfo.InvariantCulture));
                });
                for (int i = 0; i < arr.Count; i++)
                {
                    AutoDimPlan p = arr[i];
                    int layer = 0;
                    double minimum = first;
                    for (int j = 0; j < i; j++)
                        if (Overlaps(arr[j], p))
                        {
                            layer = Math.Max(layer, arr[j].Layer + 1);
                            minimum = Math.Max(minimum, arr[j].TargetOff +
                                Math.Max(spacing, arr[j].OuterExtent + p.InnerExtent + options.AvoidPadMm));
                        }
                    p.Layer = layer;
                    p.TargetOff = Math.Max(first + layer * spacing, minimum);
                    double capacity = Capacity(p, body, space);
                    double last = Math.Min(capacity, p.Off + maxMove);
                    if (p.TargetOff <= last)
                    {
                        for (double offset = p.TargetOff; offset <= last + 1e-9; offset += spacing)
                        {
                            if (!FitsArea(p, offset, space)) continue;
                            p.TargetOff = offset;
                            break;
                        }
                    }
                    p.Delta = p.TargetOff - p.Off;
                }
            }

            // 按层号从小到大、跨度从小到大处理，使内层先就位；逐轮接受直到没有新项可放入。
            var order = new List<AutoDimPlan>();
            foreach (string side in new[] { "上", "下", "左", "右" })
                order.AddRange(groups[side]);
            order.Sort(delegate(AutoDimPlan a, AutoDimPlan b)
            {
                int c = a.Layer.CompareTo(b.Layer);
                if (c != 0) return c;
                c = a.Span.CompareTo(b.Span);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Item.Name, b.Item.Name);
            });

            // 分两类：已在目标层位容差内保持不动；可尝试移动的在 [1, AutoMaxMoveMm] 之间。
            var moving = new List<AutoDimPlan>();
            foreach (AutoDimPlan p in order)
            {
                DimItem item = p.Item;
                if (Math.Abs(p.Delta) <= OffsetToleranceMm)
                {
                    item.NewX = item.OldX;
                    item.NewY = item.OldY;
                    p.Settled = true;
                    stats.KeptCount++;
                    continue;
                }
                if (Math.Abs(p.Delta) > maxMove + 1e-9)
                {
                    // 轮廓外过远时先在位移限额内收拢，仍需通过后续联合避让。
                    if (p.Delta < 0 && maxMove > OffsetToleranceMm)
                    {
                        p.Delta = -maxMove;
                        p.TargetOff = p.Off + p.Delta;
                        p.LimitedInwardMove = true;
                    }
                    else
                    {
                        item.Skipped = true;
                        if (string.IsNullOrEmpty(item.Reason) || item.Reason == "保持原位置")
                            item.Reason = "按国标分层需移动 " + F(Math.Abs(p.Delta)) + " mm，超过上限 " + F(maxMove) + " mm，保留原位待复核";
                        p.Settled = true;
                        stats.LimitedCount++;
                        continue;
                    }
                }
                p.Dx = p.Delta * p.Nx;
                p.Dy = p.Delta * p.Ny;
                item.NewX = item.OldX;
                item.NewY = item.OldY;
                moving.Add(p);
            }

            // 同一组内多条尺寸需同时就位（如小尺寸内移时其尺寸界线缩短，才不再穿过相邻大尺寸文字），
            // 逐条贪心会互相等待；这里对所有可移动项先按目标位置做联合可行性判定，剔除冲突项后复验，
            // 直至剩余项在最终位置上两两/对外约束全部满足。
            var accepted = new HashSet<AutoDimPlan>(moving);
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (AutoDimPlan p in moving)
                {
                    if (!accepted.Contains(p)) continue;
                    foreach (AutoDimPlan q in moving)
                    {
                        DimItem qi = q.Item;
                        bool atTarget = !ReferenceEquals(q, p) && accepted.Contains(q);
                        qi.NewX = qi.OldX + (atTarget ? q.Dx : 0);
                        qi.NewY = qi.OldY + (atTarget ? q.Dy : 0);
                    }
                    string obstacle;
                    if (DimLayoutEngine.CanPlace(p.Item, p.Dx, p.Dy, items, space, textH, out obstacle)) continue;
                    accepted.Remove(p);
                    p.Item.NewX = p.Item.OldX;
                    p.Item.NewY = p.Item.OldY;
                    p.Item.Skipped = true;
                    stats.Blocked.Add(p.Item);
                    if (string.IsNullOrEmpty(p.Item.Reason) || p.Item.Reason == "保持原位置")
                        p.Item.Reason = "按国标分层目标位置受" + obstacle + "限制，保留原位待复核";
                    stats.LimitedCount++;
                    changed = true;
                }
            }
            foreach (AutoDimPlan p in moving)
            {
                DimItem item = p.Item;
                if (accepted.Contains(p))
                {
                    item.NewX = item.OldX + p.Dx;
                    item.NewY = item.OldY + p.Dy;
                    item.Moved = true;
                    item.Skipped = false;
                    item.Reason = (p.LimitedInwardMove ? "在移动上限内收拢，向" : "按国标自动分层，向") +
                                  (p.Delta > 0 ? "外" : "内") + "移动 " +
                                  F(Math.Abs(p.Delta)) + " mm（距轮廓 " + F(p.TargetOff) + " mm）";
                    p.Accepted = true;
                    stats.MovedCount++;
                }
                else
                {
                    item.NewX = item.OldX;
                    item.NewY = item.OldY;
                    item.Skipped = true;
                    if (string.IsNullOrEmpty(item.Reason) || item.Reason == "保持原位置")
                        item.Reason = "按国标分层目标位置受限，保留原位待复核";
                }
            }
            space.AutoStats = stats;
            return stats;
        }

        private static double Capacity(AutoDimPlan plan, double[] body, LayoutSpace space)
        {
            if (space.Bounds == null) return double.PositiveInfinity;
            double depth;
            switch (plan.Side)
            {
                case "上": depth = space.Bounds[3] - body[3]; break;
                case "下": depth = body[1] - space.Bounds[1]; break;
                case "左": depth = body[0] - space.Bounds[0]; break;
                default: depth = space.Bounds[2] - body[2]; break;
            }
            return depth - plan.OuterExtent;
        }

        private static bool FitsArea(AutoDimPlan plan, double offset, LayoutSpace space)
        {
            double dx = (offset - plan.Off) * plan.Nx, dy = (offset - plan.Off) * plan.Ny;
            foreach (TextRect rect in plan.Item.TextRects ?? plan.Item.Geometry.Texts)
            {
                double[] box = new TextRect(rect.CenterX + dx, rect.CenterY + dy, rect.Angle,
                    rect.Width, rect.Height, rect.Exact).Bounds();
                if (space.Bounds != null && (box[0] < space.Bounds[0] || box[1] < space.Bounds[1] ||
                    box[2] > space.Bounds[2] || box[3] > space.Bounds[3])) return false;
                foreach (double[] neighbor in space.Neighbors)
                    if (box[2] > neighbor[0] && box[3] > neighbor[1] &&
                        box[0] < neighbor[2] && box[1] < neighbor[3]) return false;
                if (AvoidanceRules.FirstHit(space.AvoidZones, box, space.AvoidPadMm) != null) return false;
            }
            return true;
        }

        private static double Sanitize(double value, double fallback, double min)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < min) return fallback;
            return value;
        }

        private static string F(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static bool Overlaps(AutoDimPlan a, AutoDimPlan b)
        {
            return Math.Min(a.To, b.To) - Math.Max(a.From, b.From) > IntervalOverlapMm;
        }

        /// <summary>
        /// 读取一个线性尺寸的尺寸线与跨度。返回 null 表示不参与自动分层：
        /// 非水平/竖直、标注点不在尺寸线上（引线/孔标注等）、无实际几何、或尺寸线位于视图本体内部。
        /// </summary>
        internal static AutoDimPlan TryMeasure(DimItem item, double[] body)
        {
            if (item == null || item.Geometry == null || body == null || body.Length < 4) return null;
            if (item.Geometry.Lines.Count == 0) return null;
            TextRect text = FirstText(item);
            if (text.Width <= 0 || text.Height <= 0) return null;
            double angle = text.Angle;
            double q = Math.Round(angle / (Math.PI / 2));
            double residual = angle - q * (Math.PI / 2);
            if (Math.Abs(Math.Sin(residual)) > 0.035 || Math.Cos(residual) < 0.998) return null;
            bool horizontal = Math.Abs(q) % 2 < 0.5;
            double ax = item.OldX, ay = item.OldY;
            double normal = horizontal ? ay : ax;
            double along = horizontal ? ax : ay;
            double nearest = Math.Max(AnchorTolMm, text.Height);
            foreach (Segment2D segment in item.Geometry.Lines)
            {
                if (!segment.Valid || segment.Length < .2) continue;
                double u1 = horizontal ? segment.X1 : segment.Y1;
                double u2 = horizontal ? segment.X2 : segment.Y2;
                double v1 = horizontal ? segment.Y1 : segment.X1;
                double v2 = horizontal ? segment.Y2 : segment.X2;
                if (Math.Abs(v2 - v1) > segment.Length * ParallelTol ||
                    along < Math.Min(u1, u2) - AnchorTolMm || along > Math.Max(u1, u2) + AnchorTolMm) continue;
                double baseline = (v1 + v2) / 2;
                double distance = Math.Abs(baseline - normal);
                if (distance >= nearest) continue;
                nearest = distance;
                if (horizontal) ay = baseline;
                else ax = baseline;
            }

            double minAlong = double.PositiveInfinity, maxAlong = double.NegativeInfinity;
            int dimLines = 0;
            foreach (Segment2D seg in item.Geometry.Lines)
            {
                double len = seg.Length;
                if (!seg.Valid || len < 0.2) continue;
                if (horizontal)
                {
                    if (Math.Abs((seg.Y2 - seg.Y1) / len) > ParallelTol) continue;
                    if (Math.Abs((seg.Y1 + seg.Y2) / 2 - ay) > AnchorTolMm) continue;
                    double a = Math.Min(seg.X1, seg.X2), b = Math.Max(seg.X1, seg.X2);
                    if (a < minAlong) minAlong = a;
                    if (b > maxAlong) maxAlong = b;
                    dimLines++;
                }
                else
                {
                    if (Math.Abs((seg.X2 - seg.X1) / len) > ParallelTol) continue;
                    if (Math.Abs((seg.X1 + seg.X2) / 2 - ax) > AnchorTolMm) continue;
                    double a = Math.Min(seg.Y1, seg.Y2), b = Math.Max(seg.Y1, seg.Y2);
                    if (a < minAlong) minAlong = a;
                    if (b > maxAlong) maxAlong = b;
                    dimLines++;
                }
            }
            if (dimLines == 0 || maxAlong - minAlong < 0.05) return null;

            // 从垂直于尺寸线的尺寸界线交点取真实跨度（小尺寸箭头在外时尺寸线两端会伸出，不能直接当跨度）。
            var ext = new List<double>();
            foreach (Segment2D seg in item.Geometry.Lines)
            {
                double len = seg.Length;
                if (!seg.Valid || len < 1.0) continue;
                if (horizontal)
                {
                    if (Math.Abs((seg.X2 - seg.X1) / len) > 0.05) continue; // 竖直的尺寸界线
                    double x = (seg.X1 + seg.X2) / 2;
                    double lo = Math.Min(seg.Y1, seg.Y2), hi = Math.Max(seg.Y1, seg.Y2);
                    if (ay < lo - 0.5 || ay > hi + 0.5 || x < minAlong - 1.0 || x > maxAlong + 1.0) continue;
                    ext.Add(x);
                }
                else
                {
                    if (Math.Abs((seg.Y2 - seg.Y1) / len) > 0.05) continue; // 水平的尺寸界线
                    double y = (seg.Y1 + seg.Y2) / 2;
                    double lo = Math.Min(seg.X1, seg.X2), hi = Math.Max(seg.X1, seg.X2);
                    if (ax < lo - 0.5 || ax > hi + 0.5 || y < minAlong - 1.0 || y > maxAlong + 1.0) continue;
                    ext.Add(y);
                }
            }
            List<double> unique = Cluster(ext, 0.3);
            double spanMin = minAlong, spanMax = maxAlong;
            if (unique.Count >= 2)
            {
                spanMin = unique[0];
                spanMax = unique[unique.Count - 1];
            }
            if (spanMax - spanMin < 0.05) { spanMin = minAlong; spanMax = maxAlong; }
            double span = spanMax - spanMin;

            // 投影区间：尺寸跨度与文字墨迹沿尺寸方向的并集，防止同层文字相碰。
            double from = spanMin, to = spanMax;
            foreach (TextRect rect in item.TextRects ?? item.Geometry.Texts)
            {
                double[] b = rect.Bounds();
                if (horizontal) { from = Math.Min(from, b[0]); to = Math.Max(to, b[2]); }
                else { from = Math.Min(from, b[1]); to = Math.Max(to, b[3]); }
            }

            string side;
            double off, nx, ny;
            if (horizontal)
            {
                if (ay > body[3] + 0.05) { side = "上"; off = ay - body[3]; nx = 0; ny = 1; }
                else if (ay < body[1] - 0.05) { side = "下"; off = body[1] - ay; nx = 0; ny = -1; }
                else return null;
            }
            else
            {
                if (ax > body[2] + 0.05) { side = "右"; off = ax - body[2]; nx = 1; ny = 0; }
                else if (ax < body[0] - 0.05) { side = "左"; off = body[0] - ax; nx = -1; ny = 0; }
                else return null;
            }
            if (!(off >= 0) || double.IsInfinity(off)) return null;
            double inner = 0, outer = 0;
            double lineNormal = ax * nx + ay * ny;
            foreach (TextRect rect in item.TextRects ?? item.Geometry.Texts)
            {
                double[] b = rect.Bounds();
                double low = nx >= 0 ? b[0] * nx : b[2] * nx;
                low += ny >= 0 ? b[1] * ny : b[3] * ny;
                double high = nx >= 0 ? b[2] * nx : b[0] * nx;
                high += ny >= 0 ? b[3] * ny : b[1] * ny;
                inner = Math.Max(inner, lineNormal - low);
                outer = Math.Max(outer, high - lineNormal);
            }
            return new AutoDimPlan
            {
                Item = item, Side = side, Horizontal = horizontal,
                Ux = horizontal ? 1 : 0, Uy = horizontal ? 0 : 1, Nx = nx, Ny = ny,
                Off = off, Span = span, SpanMin = spanMin, SpanMax = spanMax, From = from, To = to,
                InnerExtent = inner, OuterExtent = outer
            };
        }

        private static TextRect FirstText(DimItem item)
        {
            if (item.TextRects != null && item.TextRects.Count > 0) return item.TextRects[0];
            if (item.Geometry != null && item.Geometry.Texts.Count > 0) return item.Geometry.Texts[0];
            return new TextRect();
        }

        private static List<double> Cluster(List<double> values, double tol)
        {
            var result = new List<double>();
            if (values == null || values.Count == 0) return result;
            values.Sort();
            double sum = values[0]; int n = 1;
            for (int i = 1; i < values.Count; i++)
            {
                if (values[i] - values[i - 1] <= tol) { sum += values[i]; n++; }
                else { result.Add(sum / n); sum = values[i]; n = 1; }
            }
            result.Add(sum / n);
            return result;
        }
    }
}
