using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>图纸毫米坐标下的有向文字矩形。Angle 为文字基线弧度。</summary>
    public struct TextRect
    {
        public double CenterX, CenterY, Angle, Width, Height;
        public bool Exact;

        public TextRect(double cx, double cy, double angle, double width, double height, bool exact)
        {
            CenterX = cx; CenterY = cy; Angle = angle;
            Width = Math.Max(0, width); Height = Math.Max(0, height);
            Exact = exact;
        }

        private double Ux { get { return Math.Cos(Angle); } }
        private double Uy { get { return Math.Sin(Angle); } }
        private double Vx { get { return -Math.Sin(Angle); } }
        private double Vy { get { return Math.Cos(Angle); } }

        public double[] Bounds()
        {
            double hx = Math.Abs(Ux) * Width / 2 + Math.Abs(Vx) * Height / 2;
            double hy = Math.Abs(Uy) * Width / 2 + Math.Abs(Vy) * Height / 2;
            return new[] { CenterX - hx, CenterY - hy, CenterX + hx, CenterY + hy };
        }

        /// <summary>矩形与线段是否相交；线段端点接触视为不相交。</summary>
        public bool Hits(Segment2D seg)
        {
            if (!seg.Valid || Width <= 0 || Height <= 0) return false;
            double mx = (seg.X1 + seg.X2) / 2 - CenterX;
            double my = (seg.Y1 + seg.Y2) / 2 - CenterY;
            double dx = (seg.X2 - seg.X1) / 2, dy = (seg.Y2 - seg.Y1) / 2;
            const double eps = 0.001;
            if (Math.Abs(Ux * mx + Uy * my) > Width / 2 + Math.Abs(Ux * dx + Uy * dy) + eps) return false;
            if (Math.Abs(Vx * mx + Vy * my) > Height / 2 + Math.Abs(Vx * dx + Vy * dy) + eps) return false;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < eps) return false;
            double nx = -dy / len, ny = dx / len;
            double radius = Math.Abs(nx * Ux + ny * Uy) * Width / 2 + Math.Abs(nx * Vx + ny * Vy) * Height / 2;
            return Math.Abs(nx * mx + ny * my) <= radius + eps;
        }

        /// <summary>两有向矩形交叠面积 / 较小矩形面积。</summary>
        public double OverlapRatio(TextRect other)
        {
            double a1 = Width * Height, a2 = other.Width * other.Height;
            if (a1 <= 0 || a2 <= 0) return 0;
            var poly = new List<double[]> {
                new[] { -Width/2, -Height/2 }, new[] { Width/2, -Height/2 },
                new[] { Width/2, Height/2 }, new[] { -Width/2, Height/2 }
            };
            double c = Math.Cos(Angle - other.Angle), s = Math.Sin(Angle - other.Angle);
            double ox = other.CenterX - CenterX, oy = other.CenterY - CenterY;
            double lx =  Ux * ox + Uy * oy;
            double ly =  Vx * ox + Vy * oy;
            for (int i = 0; i < poly.Count; i++)
            {
                double x = poly[i][0], y = poly[i][1];
                poly[i] = new[] { x * c - y * s - lx, x * s + y * c - ly };
            }
            poly = Clip(poly, 0, -1, other.Width / 2);
            if (poly.Count == 0) return 0;
            poly = Clip(poly, 0, 1, other.Width / 2);
            if (poly.Count == 0) return 0;
            poly = Clip(poly, 1, -1, other.Height / 2);
            if (poly.Count == 0) return 0;
            poly = Clip(poly, 1, 1, other.Height / 2);
            if (poly.Count < 3) return 0;
            double area = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                area += p[0] * q[1] - q[0] * p[1];
            }
            return Math.Abs(area) / 2 / Math.Min(a1, a2);
        }

        private static List<double[]> Clip(List<double[]> poly, int axis, int sign, double limit)
        {
            var result = new List<double[]>();
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                double da = sign * a[axis] - limit, db = sign * b[axis] - limit;
                if (da <= 0) result.Add(a);
                if ((da < 0 && db > 0) || (da > 0 && db < 0))
                {
                    double t = da / (da - db);
                    result.Add(new[] { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]) });
                }
            }
            return result;
        }
    }

    /// <summary>图纸线段。ProperIntersects 排除端点接触。</summary>
    public struct Segment2D
    {
        public double X1, Y1, X2, Y2;
        public bool Valid { get { return !double.IsNaN(X1) && !double.IsInfinity(X1) && !double.IsNaN(Y1) && !double.IsInfinity(Y1) && !double.IsNaN(X2) && !double.IsInfinity(X2) && !double.IsNaN(Y2) && !double.IsInfinity(Y2); } }
        public double Length { get { return Math.Sqrt((X2-X1)*(X2-X1) + (Y2-Y1)*(Y2-Y1)); } }

        public bool ProperIntersects(Segment2D other, double eps)
        {
            double rx = X2 - X1, ry = Y2 - Y1;
            double sx = other.X2 - other.X1, sy = other.Y2 - other.Y1;
            double den = rx * sy - ry * sx;
            if (Math.Abs(den) < 1e-9) return false;
            double qx = other.X1 - X1, qy = other.Y1 - Y1;
            double t = (qx * sy - qy * sx) / den;
            double u = (qx * ry - qy * rx) / den;
            return t > eps && t < 1 - eps && u > eps && u < 1 - eps;
        }

        public bool NearlyParallel(Segment2D other)
        {
            double a = Length, b = other.Length;
            if (a < .001 || b < .001) return false;
            double cross = Math.Abs((X2-X1)*(other.Y2-other.Y1) - (Y2-Y1)*(other.X2-other.X1));
            return cross / (a * b) < .02;
        }

        /// <summary>平行且有投影重叠时的垂距；不适用返回 null。</summary>
        public double? ParallelGap(Segment2D other)
        {
            if (!NearlyParallel(other)) return null;
            double len = Length, dx = (X2-X1)/len, dy = (Y2-Y1)/len;
            double a2 = len;
            double b1 = (other.X1-X1)*dx + (other.Y1-Y1)*dy;
            double b2 = (other.X2-X1)*dx + (other.Y2-Y1)*dy;
            double overlap = Math.Min(a2, Math.Max(b1, b2)) - Math.Max(0, Math.Min(b1, b2));
            if (overlap < .1) return null;
            return Math.Abs(-dy * (other.X1 - X1) + dx * (other.Y1 - Y1));
        }
    }

    /// <summary>圆弧，按短弧采样为折线用于相交判定。</summary>
    public struct Arc2D
    {
        public double Cx, Cy, R, Start, End;
        public bool Valid { get { return !double.IsNaN(Cx) && !double.IsInfinity(Cx) && !double.IsNaN(Cy) && !double.IsInfinity(Cy) && R > 0; } }

        public List<Segment2D> Segments(int divisions)
        {
            var result = new List<Segment2D>();
            if (!Valid) return result;
            double sweep = End - Start;
            while (sweep <= -Math.PI) sweep += 2 * Math.PI;
            while (sweep > Math.PI) sweep -= 2 * Math.PI;
            int n = Math.Max(4, Math.Min(24, divisions));
            double px = Cx + R * Math.Cos(Start), py = Cy + R * Math.Sin(Start);
            for (int i = 1; i <= n; i++)
            {
                double a = Start + sweep * i / n;
                double x = Cx + R * Math.Cos(a), y = Cy + R * Math.Sin(a);
                result.Add(new Segment2D { X1 = px, Y1 = py, X2 = x, Y2 = y });
                px = x; py = y;
            }
            return result;
        }
    }

    /// <summary>一个尺寸的实际显示几何：文字块、有效尺寸线、圆弧。</summary>
    public sealed class TextGeometry
    {
        public readonly List<TextRect> Texts = new List<TextRect>();
        public readonly List<Segment2D> Lines = new List<Segment2D>();
        public readonly List<Arc2D> Arcs = new List<Arc2D>();
        public bool HasActualData;

        public double[] Bounds()
        {
            if (Texts.Count == 0) return null;
            double l = double.PositiveInfinity, b = double.PositiveInfinity;
            double r = double.NegativeInfinity, t = double.NegativeInfinity;
            foreach (TextRect rect in Texts)
            {
                double[] box = rect.Bounds();
                l = Math.Min(l, box[0]); b = Math.Min(b, box[1]);
                r = Math.Max(r, box[2]); t = Math.Max(t, box[3]);
            }
            return new[] { l, b, r, t };
        }

        public double OverlapRatio(TextGeometry other)
        {
            double best = 0;
            foreach (TextRect a in Texts)
                foreach (TextRect b in other.Texts)
                    best = Math.Max(best, a.OverlapRatio(b));
            return best;
        }

        public bool TextHits(Segment2D seg)
        {
            foreach (TextRect rect in Texts) if (rect.Hits(seg)) return true;
            return false;
        }

        public bool TextHits(Arc2D arc)
        {
            foreach (Segment2D seg in arc.Segments(16)) if (TextHits(seg)) return true;
            return false;
        }
    }
}

