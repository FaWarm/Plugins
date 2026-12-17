using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    // All coordinates are sheet millimetres. Rectangles use left, bottom, right, top.
    public sealed class LayoutSpace
    {
        public double[] Bounds;
        public readonly List<double[]> Neighbors = new List<double[]>();
        // P1-C：表区/符号/邻视图标注等避让区。
        public readonly List<AvoidZone> AvoidZones = new List<AvoidZone>();
        public double AvoidPadMm;
        private readonly List<Segment> lines = new List<Segment>();
        public int SegmentCount { get { return lines.Count; } }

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

        internal bool HitsLine(double x, double y, double w, double h)
        {
            foreach (var line in lines)
                if (line.Hits(x, y, w, h)) return true;
            return false;
        }

        /// <summary>P1-B：用实际有向文字框逐段判定与投影线相交。</summary>
        internal bool HitsText(TextRect rect)
        {
            foreach (var line in lines)
                if (rect.Hits(new Segment2D { X1 = line.X, Y1 = line.Y, X2 = line.X + line.Dx, Y2 = line.Y + line.Dy }))
                    return true;
            return false;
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
            return HitsLine(x, y, w, h) ? "投影线" : null;
        }
    }
}
