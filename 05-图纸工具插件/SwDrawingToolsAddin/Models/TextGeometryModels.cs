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

        /// <summary>四边各内缩 margin 后的框；用于排除框边留白接触。</summary>
        public TextRect Shrink(double margin)
        {
            return new TextRect(CenterX, CenterY, Angle,
                Math.Max(0, Width - 2 * margin), Math.Max(0, Height - 2 * margin), Exact);
        }

        /// <summary>沿文字方向内缩 alongMm、法向内缩 normalMm；Width 沿文字方向，Height 沿法向。</summary>
        public TextRect ShrinkAxis(double alongMm, double normalMm)
        {
            return new TextRect(CenterX, CenterY, Angle,
                Math.Max(0, Width - 2 * alongMm), Math.Max(0, Height - 2 * normalMm), Exact);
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

    /// <summary>
    /// 文字—图线冲突的纯计算口径（GB/T 4458.4：尺寸数字不可被任何图线通过）。
    /// 实际文字框的基线边与尺寸线/引线贴边是标准排布（文字在尺寸线上方或左侧），
    /// 因此先按墨迹边距内缩再判定，只有图线真正进入字形区域才计为压线。
    /// </summary>
    public static class TextLineRules
    {
        /// <summary>兼容旧口径（保留给诊断），实际字形范围请用 GlyphCore。</summary>
        public const double InkMarginMm = 0.3;
        /// <summary>
        /// SolidWorks GetTextPositionAtIndex 返回的标注点位于文字框底边下方：
        /// 文字与尺寸线/引线的间距约为 0.22 倍字高（默认 3.5mm 字高约 0.77mm，与
        /// Annotation.GetTextFormat(0).CharHeightInPts 乘 0.000064m 一致）。
        /// </summary>
        public const double NormalGapFactor = 0.22;
        /// <summary>
        /// GetTextInBoxWidth 给出的框宽含字距留白；Reader 会按文字内容收紧 Width 到字形宽度，
        /// 此处再给笔画外沿留少量安全边距（0.04 倍字高）。
        /// </summary>
        public const double AlongPadFactor = 0.04;
        /// <summary>文字框高度方向的上下留白（字形墨迹高约 0.77 倍框高）。</summary>
        public const double NormalPadFactor = 0.115;
        /// <summary>实际文字框重叠判定比例（相对较小框，字形框口径）。</summary>
        public const double PreciseOverlapRatio = 0.25;

        /// <summary>
        /// 由 SolidWorks 文字位置点换算有向文字框中心：
        /// 沿字向偏移半个框宽；法向 (-sin, cos) 偏移半字高再加文字与尺寸线间距（0.22 倍字高）。
        /// </summary>
        public static TextRect FromAnchor(double anchorXmm, double anchorYmm, double angle,
            double widthMm, double heightMm, bool exact)
        {
            double ux = Math.Cos(angle), uy = Math.Sin(angle);
            double vx = -uy, vy = ux;
            double normal = heightMm * (0.5 + NormalGapFactor);
            return new TextRect(
                anchorXmm + ux * widthMm / 2 + vx * normal,
                anchorYmm + uy * widthMm / 2 + vy * normal,
                angle, widthMm, heightMm, exact);
        }

        /// <summary>
        /// 依据 IDisplayData.GetTextAtIndex 的实际显示字符串，把 GetTextInBoxWidth 的
        /// 宽框（含两端留白）收紧为字形宽度；超出框宽的按框宽处理。占位符按单个符号估宽。
        /// </summary>
        public static TextRect TrimToInk(TextRect rect, string text)
        {
            double h = Math.Max(0, rect.Height);
            if (h <= 0 || string.IsNullOrEmpty(text)) return rect;
            text = text.Trim();
            if (text.Length == 0) return rect;
            double sum = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close > i)
                    {
                        sum += 0.65 * h;
                        i = close;
                        continue;
                    }
                }
                if (c == '\r' || c == '\n') continue;
                if (c >= 0x2E80) sum += 0.92 * h;
                else if (c == ' ') sum += 0.30 * h;
                else if (c == '.' || c == ',' || c == ':' || c == '\'') sum += 0.20 * h;
                else if (c == '-' || c == '~') sum += 0.35 * h;
                else sum += 0.38 * h;
            }
            double tight = Math.Max(0.4 * h, Math.Min(rect.Width, sum));
            return new TextRect(rect.CenterX, rect.CenterY, rect.Angle, tight, rect.Height, rect.Exact);
        }

        /// <summary>从显示文字框扣除两端空白与上下行距，得到实际字形范围。</summary>
        public static TextRect GlyphCore(TextRect rect)
        {
            double h = Math.Max(0, rect.Height);
            return rect.ShrinkAxis(AlongPadFactor * h, NormalPadFactor * h);
        }

        public static bool Crosses(TextRect rect, Segment2D seg)
        {
            if (!seg.Valid || seg.Length < .05) return false;
            TextRect ink = GlyphCore(rect);
            if (ink.Width <= 0 || ink.Height <= 0) return false;
            return ink.Hits(seg);
        }

        public static bool Crosses(TextRect rect, Arc2D arc)
        {
            foreach (Segment2D seg in arc.Segments(16))
                if (Crosses(rect, seg)) return true;
            return false;
        }

        public static double InkOverlapRatio(TextRect a, TextRect b)
        {
            return GlyphCore(a).OverlapRatio(GlyphCore(b));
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
        internal string DisplaySignature;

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

        /// <summary>按墨迹框（扣除框边行距）计算两标注文字的重叠比例。</summary>
        public double InkOverlapRatio(TextGeometry other)
        {
            double best = 0;
            foreach (TextRect a in Texts)
                foreach (TextRect b in other.Texts)
                    best = Math.Max(best, TextLineRules.InkOverlapRatio(a, b));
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


