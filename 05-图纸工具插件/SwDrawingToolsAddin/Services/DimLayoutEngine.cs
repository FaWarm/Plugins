using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 工程图尺寸布局算法（纯计算，不依赖 SolidWorks COM，可离线冒烟）。
    /// 坐标单位为 mm。策略：保留工程图中已经合理的尺寸定位，只处理实际文字框的严重重叠与
    /// 文字被可见图线（尺寸线/尺寸界线/引线/符号框线）穿过的情况，沿最小位移方向避开。
    /// 文字框取 SolidWorks 实际显示范围（含旋转/多行/上下偏差）；读不到时才回退估算框。
    /// </summary>
    public static class DimLayoutEngine
    {
        private const double Eps = 0.2;
        private const double StepMm = 0.5;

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
            double textH = Math.Max(1, options.TextHeightMm);
            space.AvoidPadMm = options.AvoidPadMm;

            foreach (DimItem item in items)
            {
                item.NewX = item.OldX;
                item.NewY = item.OldY;
                item.Moved = false;
                item.Skipped = false;
                item.Reason = "";
                item.ConflictBox = null;
                item.ConflictAnnotations = null;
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

            // 国标自动布局：可选，先于冲突整理执行；只处理视图外部水平/竖直线性尺寸，
            // 已移动项不再进入后续重叠/压线移动，避免二次位移破坏分层。
            AutoLayoutStats auto = options.AutoArrange ? AutoLayoutPlanner.Plan(items, space, options, textH) : null;
            if (options.FixLineConflicts)
                foreach (DimItem item in items)
                    if (!item.Hidden && !item.Locked && !item.OldOffsetText && item.Geometry != null &&
                        CheckRules.IsThreadCallout(item.Text))
                        PlanThreadLeader(item, items, space,
                            options.AutoArrange && !double.IsNaN(options.AutoMaxMoveMm) &&
                            !double.IsInfinity(options.AutoMaxMoveMm) && options.AutoMaxMoveMm >= 0
                                ? options.AutoMaxMoveMm : options.MaxMoveMm, textH);

            // 第二阶段：文字严重重叠。按实际文字框（墨迹口径）判定，朝远离另一方的最小方向移动。
            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i];
                for (int j = i + 1; j < items.Count; j++)
                {
                    var b = items[j];
                    if (a.Hidden || b.Hidden || (a.Skipped && b.Skipped)) continue;
                    if (OverlapAtCurrent(a, b, textH) < TextLineRules.PreciseOverlapRatio) continue;
                    DimItem mover;
                    if (a.Moved || b.Moved)
                    {
                        if (a.Moved && !b.Moved && !b.Skipped) mover = b;
                        else if (b.Moved && !a.Moved && !a.Skipped) mover = a;
                        else continue;
                    }
                    else mover = a.Skipped ? b : b.Skipped ? a : ChooseMover(a, b, midX, midY);
                    var other = ReferenceEquals(mover, a) ? b : a;
                    SolveMove(mover, other, items, space, options.MaxMoveMm, textH, "文字重叠", true);
                }
            }

            // 第三阶段：文字压线（仅实际标注图线：尺寸线/尺寸界线/引线/符号框线）。
            // 非线性尺寸（半径/直径/角度/孔标注）默认不参与重叠移动，但文字压线属于国标可读性硬约束：
            // 开启压线整理后同样按最小位移避开，除非人工偏移文字或受边界/障碍限制。
            foreach (var item in items)
            {
                if (item.Hidden || item.Locked || item.Moved) continue;
                bool nonLinearPending = item.Skipped && item.Reason == "非线性尺寸（半径/直径/角度）保持原位";
                bool autoBlocked = auto != null && auto.Blocked.Contains(item);
                if (item.Skipped && !nonLinearPending && !autoBlocked) continue;
                if (!options.FixLineConflicts)
                {
                    if (!item.Skipped) item.Reason = "保持原位置";
                    continue;
                }
                List<TextRect> hitRects;
                List<DimItem> owners;
                List<Segment2D> hitSegs;
                if (!FindLineConflicts(item, space, textH, out hitRects, out owners, out hitSegs))
                {
                    if (!item.Skipped) item.Reason = "保持原位置";
                    continue;
                }
                if (nonLinearPending || autoBlocked)
                {
                    item.Skipped = false;
                    item.Reason = "";
                }
                RecordLineConflict(item, hitRects, owners, hitSegs);
                if (item.OldOffsetText)
                {
                    item.Skipped = true;
                    item.Reason = "文字压线，偏移文字保留原位待复核";
                    continue;
                }
                SolveLineConflict(item, items, space, options.MaxMoveMm, textH);
            }

            // 其余未处理项保持原位置文案。
            foreach (var item in items)
                if (!item.Skipped && !item.Moved && string.IsNullOrEmpty(item.Reason))
                    item.Reason = "保持原位置";
        }

        private static void PlanThreadLeader(DimItem item, List<DimItem> items, LayoutSpace space,
            double limit, double textH)
        {
            foreach (Segment2D segment in item.Geometry.Lines)
            {
                bool textAtStart;
                if (!SheetLineRules.TryThreadLeader(item, segment, out textAtStart) ||
                    !LeaderBlocked(item, segment, items, space, textH, 0.75)) continue;
                var leader = new SheetLine { Segment = segment, Owner = item };
                for (double shift = StepMm; shift <= limit + 1e-9; shift += StepMm)
                    for (int direction = 0; direction < 16; direction++)
                    {
                        double angle = direction * Math.PI / 8;
                        double dx = shift * Math.Cos(angle), dy = shift * Math.Sin(angle);
                        string obstacle;
                        if (LeaderBlocked(item, SheetLineRules.Displace(leader, dx, dy), items, space, textH, 1.5) ||
                            !CanPlace(item, dx, dy, items, space, textH, out obstacle)) continue;
                        item.NewX = item.OldX + dx;
                        item.NewY = item.OldY + dy;
                        item.Moved = true;
                        item.Skipped = false;
                        item.Reason = "螺纹引线避让，移动 " + shift.ToString("0.0") + " mm";
                        return;
                    }
            }
        }

        private static bool LeaderBlocked(DimItem item, Segment2D leader, List<DimItem> items,
            LayoutSpace space, double textH, double clearance)
        {
            foreach (SheetLine line in space.SheetLines)
                if (!ReferenceEquals(line.Owner, item) && (line.Owner == null || !line.Owner.Hidden) &&
                    SheetLineRules.CloserThan(leader, AtTarget(line), clearance)) return true;
            foreach (DimItem other in items)
                if (!ReferenceEquals(other, item) && !other.Hidden)
                    foreach (TextRect text in RectsOf(other, textH))
                        if (TextLineRules.Crosses(new TextRect(text.CenterX + other.NewX - other.OldX,
                            text.CenterY + other.NewY - other.OldY, text.Angle, text.Width, text.Height, text.Exact), leader))
                            return true;
            return false;
        }

        private static void RecordLineConflict(DimItem item, List<TextRect> hitRects,
            List<DimItem> owners, List<Segment2D> hitSegs)
        {
            if (owners != null)
                foreach (DimItem owner in owners)
                    if (owner != null) item.AddConflictAnnotation(owner.Annotation);
            if (hitRects == null || hitSegs == null) return;
            double[] box = null;
            foreach (TextRect rect in hitRects)
                foreach (Segment2D seg in hitSegs)
                    box = SheetLineRules.UnionBox(box, SheetLineRules.FocusBox(rect, seg, 2.0));
            item.MergeConflictBox(box);
        }

        /// <summary>检出穿过文字墨迹框的实际标注图线（不含自身标注的图线）。</summary>
        private static bool FindLineConflicts(DimItem item, LayoutSpace space, double textH,
            out List<TextRect> hitRects, out List<DimItem> owners, out List<Segment2D> hitSegs)
        {
            hitRects = new List<TextRect>();
            owners = new List<DimItem>();
            hitSegs = new List<Segment2D>();
            if (space == null || space.SheetLines.Count == 0) return false;
            // TextLineRules.Crosses 内部已按墨迹边距缩框，这里必须传原始实际文字框，避免二次缩框漏检边缘压线。
            List<TextRect> rects = RectsOf(item, textH);
            foreach (TextRect rect in rects)
            {
                foreach (SheetLine line in space.SheetLines)
                {
                    if (ReferenceEquals(line.Owner, item) || (line.Owner != null && line.Owner.Hidden)) continue;
                    Segment2D segment = AtTarget(line);
                    if (!TextLineRules.Crosses(rect, segment)) continue;
                    hitRects.Add(rect);
                    hitSegs.Add(segment);
                    if (line.Owner != null && !owners.Contains(line.Owner)) owners.Add(line.Owner);
                }
            }
            return hitRects.Count > 0;
        }

        /// <summary>压线时的移动方向：优先沿文字法向/字向远离冲突图线，按最小位移选取可行方向。</summary>
        private static void SolveLineConflict(DimItem item, List<DimItem> items, LayoutSpace space,
            double limit, double textH)
        {
            List<TextRect> rects = RectsOf(item, textH);
            List<DimItem> owners;
            List<TextRect> hitRects;
            List<Segment2D> hitSegs;
            FindLineConflicts(item, space, textH, out hitRects, out owners, out hitSegs);
            double angle = rects[0].Angle;
            double ux = Math.Cos(angle), uy = Math.Sin(angle);
            double vx = -uy, vy = ux;
            double cx = rects[0].CenterX, cy = rects[0].CenterY;
            double mx = 0, my = 0;
            foreach (Segment2D seg in hitSegs)
            {
                mx += (seg.X1 + seg.X2) / 4;
                my += (seg.Y1 + seg.Y2) / 4;
            }
            mx /= hitSegs.Count; my /= hitSegs.Count;
            double dotV = vx * (mx - cx) + vy * (my - cy);
            double dotU = ux * (mx - cx) + uy * (my - cy);
            int sv = dotV > 1e-6 ? -1 : dotV < -1e-6 ? 1 : (IsVertical(item) ? 0 : Direction(item));
            int su = dotU > 1e-6 ? -1 : dotU < -1e-6 ? 1 : (IsVertical(item) ? Direction(item) : 0);
            if (sv == 0 && su == 0) sv = IsVertical(item) ? 1 : Direction(item);
            var dirs = new List<double[]> {
                new[] { vx * sv, vy * sv }, new[] { -vx * sv, -vy * sv },
                new[] { ux * su, uy * su }, new[] { -ux * su, -uy * su }
            };
            if (IsNonLinear(item))
            {
                // 引线标注可从斜向避开成组尺寸线，四个方向均复用同一套避让约束。
                const double diagonal = 0.7071067811865476;
                dirs.Add(new[] { diagonal, diagonal });
                dirs.Add(new[] { diagonal, -diagonal });
                dirs.Add(new[] { -diagonal, diagonal });
                dirs.Add(new[] { -diagonal, -diagonal });
            }

            double bestShift = double.PositiveInfinity;
            double bestDx = 0, bestDy = 0;
            string lastObstacle = "移动上限";
            foreach (double[] dir in dirs)
            {
                if (Math.Abs(dir[0]) < 1e-9 && Math.Abs(dir[1]) < 1e-9) continue;
                for (double shift = StepMm; shift <= limit + 1e-9; shift += StepMm)
                {
                    double dx = dir[0] * shift, dy = dir[1] * shift;
                    string obstacle;
                    if (CanPlace(item, dx, dy, items, space, textH, out obstacle))
                    {
                        if (shift < bestShift - 1e-9)
                        {
                            bestShift = shift; bestDx = dx; bestDy = dy;
                        }
                        break;
                    }
                    lastObstacle = obstacle;
                    if (obstacle == "图纸留边" || obstacle == "相邻视图") break;
                }
            }

            if (!double.IsInfinity(bestShift))
            {
                item.NewX = item.OldX + bestDx;
                item.NewY = item.OldY + bestDy;
                item.Moved = true;
                item.Reason = "文字压线，移动 " + bestShift.ToString("0.0") + " mm";
            }
            else
            {
                item.Skipped = true;
                item.Reason = "文字压线，受" + lastObstacle + "限制，保留原位待复核";
            }
        }

        private static void SolveMove(DimItem mover, DimItem other, List<DimItem> items, LayoutSpace space,
            double limit, double textH, string reason, bool awayFromOther)
        {
            if (mover.OldOffsetText)
            {
                mover.Skipped = true;
                mover.Reason = reason + "，偏移文字保留原位待复核";
                if (other != null) mover.AddConflictAnnotation(other.Annotation);
                return;
            }
            List<TextRect> rects = RectsOf(mover, textH);
            double angle = rects[0].Angle;
            bool vertical = Math.Abs(Math.Sin(angle)) > Math.Abs(Math.Cos(angle));
            double primaryDx = vertical ? 1 : 0, primaryDy = vertical ? 0 : 1;
            double c1x = rects[0].CenterX, c1y = rects[0].CenterY;
            double c2x = other != null && other.TextRects != null && other.TextRects.Count > 0
                ? other.TextRects[0].CenterX : (other != null ? other.OldX : c1x);
            double c2y = other != null && other.TextRects != null && other.TextRects.Count > 0
                ? other.TextRects[0].CenterY : (other != null ? other.OldY : c1y);
            int sp = Math.Sign((c1x - c2x) * primaryDx + (c1y - c2y) * primaryDy);
            if (sp == 0) sp = Direction(mover);
            string obstacle = "移动上限";
            double dirX = primaryDx * sp, dirY = primaryDy * sp;
            for (double shift = StepMm; shift <= limit + 1e-9; shift += StepMm)
            {
                double dx = dirX * shift, dy = dirY * shift;
                if (CanPlace(mover, dx, dy, items, space, textH, out obstacle))
                {
                    mover.NewX = mover.OldX + dx;
                    mover.NewY = mover.OldY + dy;
                    mover.Moved = true;
                    mover.Reason = reason + "，移动 " + shift.ToString("0.0") + " mm";
                    if (other != null)
                    {
                        mover.AddConflictAnnotation(other.Annotation);
                        List<TextRect> otherRects = RectsOf(other, textH);
                        mover.MergeConflictBox(SheetLineRules.FocusBoxOfRects(
                            RectsOf(mover, textH), otherRects, 2.0));
                    }
                    return;
                }
                if (obstacle == "图纸留边" || obstacle == "相邻视图") break;
            }
            mover.Skipped = true;
            mover.Reason = reason + "，受" + obstacle + "限制，保留原位待复核";
            if (other != null)
            {
                mover.AddConflictAnnotation(other.Annotation);
                mover.MergeConflictBox(SheetLineRules.FocusBoxOfRects(
                    RectsOf(mover, textH), RectsOf(other, textH), 2.0));
            }
        }

        /// <summary>候选位移是否可行：文字框不越界、不入避让/邻视图、不压其他标注图线、不与文字重叠。</summary>
        internal static bool CanPlace(DimItem item, double dx, double dy, List<DimItem> items,
            LayoutSpace space, double textH, out string obstacle)
        {
            obstacle = "移动上限";
            List<TextRect> rects = RectsOf(item, textH);
            var moved = new List<TextRect>();
            foreach (TextRect r in rects)
                moved.Add(new TextRect(r.CenterX + dx, r.CenterY + dy, r.Angle, r.Width, r.Height, r.Exact));

            // 1) 纸张留边、相邻视图、表区/符号/邻视图标注避让区。
            foreach (TextRect r in moved)
            {
                double[] b = r.Bounds();
                if (space != null && space.Bounds != null &&
                    (b[0] < space.Bounds[0] || b[1] < space.Bounds[1] || b[2] > space.Bounds[2] || b[3] > space.Bounds[3]))
                { obstacle = "图纸留边"; return false; }
                if (space != null)
                {
                    foreach (double[] nb in space.Neighbors)
                        if (b[2] > nb[0] && b[3] > nb[1] && b[0] < nb[2] && b[1] < nb[3])
                        { obstacle = "相邻视图"; return false; }
                    string zone = AvoidanceRules.FirstHit(space.AvoidZones, b, space.AvoidPadMm);
                    if (zone != null) { obstacle = zone; return false; }
                }
            }

            // 2) 其他标注的实际图线（按各标注当前目标位置平移）。
            if (space != null)
            {
                foreach (SheetLine line in space.SheetLines)
                {
                    if (ReferenceEquals(line.Owner, item) || (line.Owner != null && line.Owner.Hidden)) continue;
                    Segment2D shifted = AtTarget(line);
                    foreach (TextRect r in moved)
                    {
                        if (!TextLineRules.Crosses(r, shifted)) continue;
                        obstacle = line.Owner != null ? "其他标注图线" : "标注图线";
                        return false;
                    }
                }
            }

            // 3) 同时检查文字重叠，以及本尺寸移动后的图线是否穿过其他文字。
            var movedLines = new List<Segment2D>();
            if (item.Geometry != null)
                foreach (Segment2D segment in LayoutSpace.AnnotationSegments(item.Geometry))
                    movedLines.Add(SheetLineRules.Displace(new SheetLine { Owner = item, Segment = segment }, dx, dy));

            foreach (DimItem other in items)
            {
                if (ReferenceEquals(other, item) || other.Hidden) continue;
                double odx = other.NewX - other.OldX, ody = other.NewY - other.OldY;
                foreach (TextRect orect in RectsOf(other, textH))
                {
                    TextRect o = new TextRect(orect.CenterX + odx, orect.CenterY + ody,
                        orect.Angle, orect.Width, orect.Height, orect.Exact);
                    foreach (Segment2D segment in movedLines)
                        if (TextLineRules.Crosses(o, segment))
                        { obstacle = "其他标注文字"; return false; }
                    foreach (TextRect r in moved)
                        if (TextLineRules.InkOverlapRatio(r, o) >= TextLineRules.PreciseOverlapRatio)
                        { obstacle = "其他标注"; return false; }
                }
            }
            return true;
        }

        private static Segment2D AtTarget(SheetLine line)
        {
            DimItem owner = line.Owner;
            return owner == null ? line.Segment :
                SheetLineRules.Displace(line, owner.NewX - owner.OldX, owner.NewY - owner.OldY);
        }

        private static double OverlapAtCurrent(DimItem a, DimItem b, double textH)
        {
            double dxa = a.NewX - a.OldX, dya = a.NewY - a.OldY;
            double dxb = b.NewX - b.OldX, dyb = b.NewY - b.OldY;
            double best = 0;
            foreach (TextRect ra in RectsOf(a, textH))
                foreach (TextRect rb in RectsOf(b, textH))
                {
                    var ta = new TextRect(ra.CenterX + dxa, ra.CenterY + dya, ra.Angle, ra.Width, ra.Height, ra.Exact);
                    var tb = new TextRect(rb.CenterX + dxb, rb.CenterY + dyb, rb.Angle, rb.Width, rb.Height, rb.Exact);
                    best = Math.Max(best, TextLineRules.InkOverlapRatio(ta, tb));
                }
            return best;
        }

        /// <summary>尺寸的实际文字框；没有读取到实际几何时按方位/估算宽度合成，保持与旧版一致的估算口径。</summary>
        internal static List<TextRect> RectsOf(DimItem item, double textH)
        {
            if (item.TextRects != null && item.TextRects.Count > 0) return item.TextRects;
            double w = item.WidthM > 0 ? item.WidthM : EstimateWidth(item.Text, textH);
            w = Math.Max(w, textH);
            double angle = IsVertical(item) ? Math.PI / 2 : 0;
            return new List<TextRect> { new TextRect(item.OldX, item.OldY, angle, w, textH, false) };
        }

        private static List<TextRect> InkRectsOf(DimItem item, double textH)
        {
            var result = new List<TextRect>();
            foreach (TextRect r in RectsOf(item, textH))
            {
                TextRect ink = r.Shrink(TextLineRules.InkMarginMm);
                if (ink.Width > 0 && ink.Height > 0) result.Add(ink);
            }
            return result;
        }

        private static int Direction(DimItem item)
        {
            return item.Side == "右" || item.Side == "上" ? 1 : -1;
        }

        /// <summary>
        /// 判断文字沿哪个方向排布：上/下尺寸文字水平，左/右尺寸文字竖直。
        /// 先按与视图四条边的距离判断，再退回到相对视图中心的方位判断。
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
                   text.StartsWith("R", StringComparison.OrdinalIgnoreCase) ||
                   CheckRules.IsThreadCallout(text);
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
