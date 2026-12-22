using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>一条参与“文字压线/避让”判定的实际图线及其所属标注（尺寸线、界线、引线、符号框线）。</summary>
    public sealed class SheetLine
    {
        public Segment2D Segment;
        public DimItem Owner;
    }

    /// <summary>文字框与实际图线/重叠的纯几何判定，检查服务与布局引擎共用。</summary>
    public static class SheetLineRules
    {
        public static Segment2D Translate(Segment2D seg, double dx, double dy)
        {
            return new Segment2D { X1 = seg.X1 + dx, Y1 = seg.Y1 + dy, X2 = seg.X2 + dx, Y2 = seg.Y2 + dy };
        }

        /// <summary>
        /// 按标注计划的位移（dx,dy）换算其显示图线的新位置：线性尺寸的尺寸线只随法向位移平移，
        /// 尺寸界线靠尺寸线一端随动、靠轮廓一端固定（伸长/缩短），沿尺寸线方向滑动文字不移动尺寸线。
        /// 无实际几何/角度数据时退回整体平移，保持与旧逻辑一致。
        /// </summary>
        public static Segment2D Displace(SheetLine line, double dx, double dy)
        {
            if (line == null || (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9)) return line.Segment;
            DimItem owner = line.Owner;
            if (owner == null || owner.Geometry == null || owner.TextRects == null || owner.TextRects.Count == 0)
                return Translate(line.Segment, dx, dy);
            bool textAtStart;
            if (TryThreadLeader(owner, line.Segment, out textAtStart))
            {
                Segment2D leader = line.Segment;
                if (textAtStart) { leader.X1 += dx; leader.Y1 += dy; }
                else { leader.X2 += dx; leader.Y2 += dy; }
                double fx = textAtStart ? leader.X2 : leader.X1;
                double fy = textAtStart ? leader.Y2 : leader.Y1;
                foreach (Segment2D diameter in owner.Geometry.Lines)
                {
                    if (!diameter.Valid || diameter.Length < 1 || diameter.Length >= line.Segment.Length) continue;
                    if (PointDistance(fx, fy, diameter.X1, diameter.Y1) > .05 &&
                        PointDistance(fx, fy, diameter.X2, diameter.Y2) > .05) continue;
                    double cx = (diameter.X1 + diameter.X2) / 2;
                    double cy = (diameter.Y1 + diameter.Y2) / 2;
                    double vx = (textAtStart ? leader.X1 : leader.X2) - cx;
                    double vy = (textAtStart ? leader.Y1 : leader.Y2) - cy;
                    double length = PointDistance(0, 0, vx, vy);
                    if (length <= diameter.Length / 2) break;
                    double radiusFactor = diameter.Length / (2 * length);
                    if (textAtStart) { leader.X2 = cx + vx * radiusFactor; leader.Y2 = cy + vy * radiusFactor; }
                    else { leader.X1 = cx + vx * radiusFactor; leader.Y1 = cy + vy * radiusFactor; }
                    break;
                }
                return leader;
            }
            double angle = owner.TextRects[0].Angle;
            double ux = Math.Cos(angle), uy = Math.Sin(angle);
            double nx = -uy, ny = ux;
            double sdx = line.Segment.X2 - line.Segment.X1, sdy = line.Segment.Y2 - line.Segment.Y1;
            double len = Math.Sqrt(sdx * sdx + sdy * sdy);
            if (len < 1e-6) return line.Segment;
            double du = Math.Abs((sdx * ux + sdy * uy) / len);
            double dn = Math.Abs((sdx * nx + sdy * ny) / len);
            double deltaN = dx * nx + dy * ny;
            double tx = deltaN * nx, ty = deltaN * ny;
            if (du >= dn) return Translate(line.Segment, tx, ty); // 尺寸线/箭头延长段：仅法向随动
            // 尺寸界线（垂直尺寸线）：靠近尺寸线的一端移动，另一端固定。
            double annN = owner.OldX * nx + owner.OldY * ny;
            double d1 = Math.Abs(line.Segment.X1 * nx + line.Segment.Y1 * ny - annN);
            double d2 = Math.Abs(line.Segment.X2 * nx + line.Segment.Y2 * ny - annN);
            if (Math.Abs(d1 - d2) < 0.5) return Translate(line.Segment, tx, ty);
            if (d1 < d2)
                return new Segment2D { X1 = line.Segment.X1 + tx, Y1 = line.Segment.Y1 + ty, X2 = line.Segment.X2, Y2 = line.Segment.Y2 };
            return new Segment2D { X1 = line.Segment.X1, Y1 = line.Segment.Y1, X2 = line.Segment.X2 + tx, Y2 = line.Segment.Y2 + ty };
        }

        internal static bool TryThreadLeader(DimItem item, Segment2D line, out bool textAtStart)
        {
            double first = Math.Abs(line.X1 - item.OldX) + Math.Abs(line.Y1 - item.OldY);
            double second = Math.Abs(line.X2 - item.OldX) + Math.Abs(line.Y2 - item.OldY);
            textAtStart = first < second;
            return line.Valid && line.Length >= 5 && Math.Min(first, second) <= 6 &&
                Math.Max(first, second) >= 9 && CheckRules.IsThreadCallout(item.Text) &&
                item.Geometry != null && item.Geometry.Lines.Count <= 2;
        }

        internal static bool ProperlyCrosses(Segment2D a, Segment2D b)
        {
            return Side(a, b.X1, b.Y1) * Side(a, b.X2, b.Y2) < -1e-6 &&
                Side(b, a.X1, a.Y1) * Side(b, a.X2, a.Y2) < -1e-6;
        }

        internal static bool CloserThan(Segment2D a, Segment2D b, double clearance)
        {
            return ProperlyCrosses(a, b) ||
                DistanceToSegment(a.X1, a.Y1, b) < clearance || DistanceToSegment(a.X2, a.Y2, b) < clearance ||
                DistanceToSegment(b.X1, b.Y1, a) < clearance || DistanceToSegment(b.X2, b.Y2, a) < clearance;
        }

        private static double DistanceToSegment(double x, double y, Segment2D s)
        {
            double dx = s.X2 - s.X1, dy = s.Y2 - s.Y1;
            double lengthSquared = dx * dx + dy * dy;
            double t = lengthSquared > 0
                ? Math.Max(0, Math.Min(1, ((x - s.X1) * dx + (y - s.Y1) * dy) / lengthSquared))
                : 0;
            return PointDistance(x, y, s.X1 + t * dx, s.Y1 + t * dy);
        }

        private static double PointDistance(double x1, double y1, double x2, double y2)
        {
            double dx = x1 - x2, dy = y1 - y2;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double Side(Segment2D s, double x, double y)
        {
            return (s.X2 - s.X1) * (y - s.Y1) - (s.Y2 - s.Y1) * (x - s.X1);
        }

        /// <summary>文字框（墨迹口径）是否被平移后的图线穿过。</summary>
        public static bool Crosses(TextRect rect, SheetLine line, double ownerDx, double ownerDy, out Segment2D moved)
        {
            moved = Translate(line.Segment, ownerDx, ownerDy);
            return TextLineRules.Crosses(rect, moved);
        }

        public static double[] UnionBox(double[] a, double[] b)
        {
            if (a == null || a.Length < 4) return b == null ? null : (double[])b.Clone();
            if (b == null || b.Length < 4) return (double[])a.Clone();
            return new[] { Math.Min(a[0], b[0]), Math.Min(a[1], b[1]), Math.Max(a[2], b[2]), Math.Max(a[3], b[3]) };
        }

        /// <summary>文字框与线段端点的并集外框，再向四周留 pad mm，作为定位聚焦范围。</summary>
        public static double[] FocusBox(TextRect rect, Segment2D seg, double pad)
        {
            double[] b = rect.Bounds();
            double l = Math.Min(b[0], Math.Min(seg.X1, seg.X2)) - pad;
            double r = Math.Max(b[2], Math.Max(seg.X1, seg.X2)) + pad;
            double d = Math.Min(b[1], Math.Min(seg.Y1, seg.Y2)) - pad;
            double t = Math.Max(b[3], Math.Max(seg.Y1, seg.Y2)) + pad;
            return new[] { l, d, r, t };
        }

        public static double[] FocusBoxOfRects(List<TextRect> a, List<TextRect> b, double pad)
        {
            double l = double.PositiveInfinity, d = double.PositiveInfinity;
            double r = double.NegativeInfinity, t = double.NegativeInfinity;
            foreach (TextRect rect in a) Expand(rect, ref l, ref d, ref r, ref t);
            foreach (TextRect rect in b) Expand(rect, ref l, ref d, ref r, ref t);
            if (double.IsInfinity(l)) return null;
            return new[] { l - pad, d - pad, r + pad, t + pad };
        }

        private static void Expand(TextRect rect, ref double l, ref double d, ref double r, ref double t)
        {
            double[] b = rect.Bounds();
            l = Math.Min(l, b[0]); d = Math.Min(d, b[1]);
            r = Math.Max(r, b[2]); t = Math.Max(t, b[3]);
        }
    }

    // All coordinates are sheet millimetres. Rectangles use left, bottom, right, top.
    public sealed class LayoutSpace
    {
        public double[] Bounds;
        /// <summary>视图本体范围（由投影折线求包围框；不可用时退回视图外框），供国标分层计算尺寸线距轮廓距离。</summary>
        public double[] BodyBounds;
        public AutoLayoutStats AutoStats;
        public readonly List<double[]> Neighbors = new List<double[]>();
        // P1-C：表区/符号/邻视图标注等避让区。
        public readonly List<AvoidZone> AvoidZones = new List<AvoidZone>();
        public double AvoidPadMm;
        private readonly List<Segment> lines = new List<Segment>();
        public int SegmentCount { get { return lines.Count; } }
        /// <summary>实际标注图线（尺寸线/尺寸界线/引线/符号框线）；文字压线与避让只以此为准。</summary>
        public readonly List<SheetLine> SheetLines = new List<SheetLine>();

        private struct Segment
        {
            public double X, Y, Dx, Dy;
            public bool Hits(double x, double y, double w, double h)
            {
                double u = X + Dx * .5 - x, v = Y + Dy * .5 - y;
                // Separating axes of the rectangle and segment.
                return Math.Abs(u) <= w + Math.Abs(Dx) * .5 &&
                       Math.Abs(v) <= h + Math.Abs(Dy) * .5 &&
                       Math.Abs(u * Dy - v * Dx) <= w * Math.Abs(Dy) + h * Math.Abs(Dx);
            }
        }

        public bool ReadPolylines(double[] data, double[] matrix = null)
        {
            lines.Clear();
            if (data == null || (matrix != null && matrix.Length < 13)) return false;
            var parsed = new List<Segment>();
            int i = 0;
            while (i < data.Length)
            {
                // SW 2022 pads some section views with zeros, and type 0 has
                // no geometry payload even when its size field is nonzero.
                if (data.Length - i < 9 || (data[i] == 0 && data[i+1] == 0 && data[i+8] == 0))
                {
                    while (i < data.Length) if (data[i++] != 0) return false;
                    break;
                }
                int size = data[i] == 0 ? 0 : (int)data[i + 1];
                if (size < 0 || size > data.Length - i - 9) return false;
                i += size + 8;
                int count = (int)data[i++];
                if (count != data[i-1] || count < 0 || count > (data.Length - i) / 3) return false;
                for (int j = 1; j < count; j++)
                {
                    int k = i + j * 3;
                    double x = data[k-3], y = data[k-2];
                    double dx = data[k] - x, dy = data[k+1] - y;
                    if (matrix != null)
                    {
                        double z = data[k-1], dz = data[k+2] - z, scale = matrix[12];
                        double px = (x*matrix[0] + y*matrix[3] + z*matrix[6])*scale + matrix[9];
                        double vx = (dx*matrix[0] + dy*matrix[3] + dz*matrix[6])*scale;
                        y = (x*matrix[1] + y*matrix[4] + z*matrix[7])*scale + matrix[10];
                        dy = (dx*matrix[1] + dy*matrix[4] + dz*matrix[7])*scale;
                        x = px;
                        dx = vx;
                    }
                    if (dx != 0 || dy != 0)
                        parsed.Add(new Segment { X=x*1000, Y=y*1000, Dx=dx*1000, Dy=dy*1000 });
                }
                i += count * 3;
            }
            lines.AddRange(parsed);
            return lines.Count > 0;
        }

        /// <summary>
        /// 把按原始投影坐标（视图本地轴向，模型米）解析的折线映射到图纸毫米：
        /// x,y 取 IView.GetXform 的视图中心与比例（GetPolylines7 原始坐标即视图轴向、
        /// 无需 ModelToViewTransform 的旋转/平移；实测该矩阵在部分剖视/局部视图上平移不可靠）。
        /// </summary>
        public void MapProjection(double scale, double centerX, double centerY)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                Segment s = lines[i];
                s.X = s.X * scale + centerX;
                s.Y = s.Y * scale + centerY;
                s.Dx *= scale;
                s.Dy *= scale;
                lines[i] = s;
            }
        }

        /// <summary>投影折线（可见/不可见模型边）的包围框 [left,bottom,right,top]（mm）；无投影返回 null。</summary>
        public double[] ProjectionBounds()
        {
            if (lines.Count == 0) return null;
            double l = double.PositiveInfinity, b = double.PositiveInfinity;
            double r = double.NegativeInfinity, t = double.NegativeInfinity;
            foreach (Segment s in lines)
            {
                l = Math.Min(l, Math.Min(s.X, s.X + s.Dx));
                r = Math.Max(r, Math.Max(s.X, s.X + s.Dx));
                b = Math.Min(b, Math.Min(s.Y, s.Y + s.Dy));
                t = Math.Max(t, Math.Max(s.Y, s.Y + s.Dy));
            }
            if (double.IsInfinity(l)) return null;
            return new[] { l, b, r, t };
        }

        internal bool HitsLine(double x, double y, double w, double h)
        {
            foreach (var line in lines)
                if (line.Hits(x, y, w, h)) return true;
            return false;
        }

        /// <summary>P1-B：用实际有向文字框逐段判定与投影线相交（保留作证据/诊断，不再用于压线判定）。</summary>
        internal bool HitsText(TextRect rect)
        {
            foreach (var line in lines)
                if (rect.Hits(new Segment2D { X1 = line.X, Y1 = line.Y, X2 = line.X + line.Dx, Y2 = line.Y + line.Dy }))
                    return true;
            return false;
        }

        /// <summary>登记一个标注的全部显示图线：尺寸线/尺寸界线/引线为线段，圆弧按短弧采样。</summary>
        public void AddAnnotationGeometry(DimItem owner, TextGeometry geometry)
        {
            if (owner == null || geometry == null) return;
            foreach (Segment2D segment in AnnotationSegments(geometry))
                SheetLines.Add(new SheetLine { Segment = segment, Owner = owner });
        }

        internal static IEnumerable<Segment2D> AnnotationSegments(TextGeometry geometry)
        {
            foreach (Segment2D seg in geometry.Lines)
                if (seg.Valid && seg.Length > .05)
                    yield return seg;
            foreach (Arc2D arc in geometry.Arcs)
                foreach (Segment2D seg in arc.Segments(16))
                    if (seg.Valid && seg.Length > .02)
                        yield return seg;
        }

        public string Obstacle(double x, double y, double w, double h)
        {
            if (Bounds != null && (x-w < Bounds[0] || y-h < Bounds[1] || x+w > Bounds[2] || y+h > Bounds[3]))
                return "图纸留边";
            foreach (var box in Neighbors)
                if (x+w > box[0] && y+h > box[1] && x-w < box[2] && y-h < box[3])
                    return "相邻视图";
            string zone = AvoidanceRules.FirstHit(AvoidZones, new[] { x-w, y-h, x+w, y+h }, AvoidPadMm);
            if (zone != null) return zone;
            var probe = new TextRect(x, y, 0, 2 * w, 2 * h, false);
            foreach (SheetLine line in SheetLines)
                if (TextLineRules.Crosses(probe, line.Segment)) return "标注图线";
            return null;
        }
    }
}
