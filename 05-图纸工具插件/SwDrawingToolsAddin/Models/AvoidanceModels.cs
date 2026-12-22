using System;
using System.Collections.Generic;

namespace SwDrawingToolsAddin
{
    /// <summary>P1-C 避让区。Rect 为纸面毫米 [left,bottom,right,top]。</summary>
    public sealed class AvoidZone
    {
        public string Kind;      // 表区 / 标题栏 / 符号说明 / 邻视图标注 / 手动
        public string Source;    // 来源对象名
        public double[] Rect;
        public double[][] Polygon;
        public string Confidence; // 实际 / 估算

        public AvoidZone(string kind, string source, double[] rect, string confidence)
        {
            Kind = kind; Source = source; Rect = rect; Confidence = confidence;
        }

        public bool Valid
        {
            get { return Rect != null && Rect.Length >= 4 && Rect[2] > Rect[0] && Rect[3] > Rect[1]; }
        }
    }

    /// <summary>P1-C 避让扫描结果。只描述区域，不改图纸。</summary>
    public sealed class AvoidanceReport
    {
        public string SheetName;
        public List<AvoidZone> Zones = new List<AvoidZone>();
        public List<string> Notes = new List<string>();
        public int ExactCount, EstimatedCount;

        public string Summary()
        {
            return "避让区 " + Zones.Count + "（实际 " + ExactCount + " / 估算 " + EstimatedCount + "）";
        }
    }

    /// <summary>P1-C 避让判定的纯逻辑，供离线测试。</summary>
    public static class AvoidanceRules
    {
        /// <summary>向外包围盒相交判定；端点接触不算相交。</summary>
        public static bool Hits(double[] rect, double[] box, double pad)
        {
            if (rect == null || box == null || rect.Length < 4 || box.Length < 4) return false;
            double p = Math.Max(0, pad);
            return rect[0] - p < box[2] && rect[1] - p < box[3] &&
                   rect[2] + p > box[0] && rect[3] + p > box[1];
        }

        public static string FirstHit(IEnumerable<AvoidZone> zones, double[] box, double pad)
        {
            if (zones == null) return null;
            foreach (AvoidZone z in zones)
                if (z != null && z.Valid && Hits(z.Rect, box, pad) &&
                    (z.Polygon == null || PolygonHits(z.Polygon,box,pad))) return z.Kind;
            return null;
        }

        private static bool PolygonHits(double[][] polygon,double[] box,double pad)
        {
            var points=new List<double[]>(polygon);
            double p=Math.Max(0,pad);
            for(int edge=0;edge<4 && points.Count>0;edge++)
            {
                int axis=edge%2;
                bool lower=edge<2;
                double limit=box[edge]+(lower?-p:p);
                var clipped=new List<double[]>();
                var a=points[points.Count-1];
                foreach(var b in points)
                {
                    bool insideA=lower?a[axis]>=limit:a[axis]<=limit;
                    bool insideB=lower?b[axis]>=limit:b[axis]<=limit;
                    if(insideA!=insideB)
                    {
                        double t=(limit-a[axis])/(b[axis]-a[axis]);
                        clipped.Add(new[] {a[0]+t*(b[0]-a[0]),a[1]+t*(b[1]-a[1])});
                    }
                    if(insideB)clipped.Add(b);
                    a=b;
                }
                points=clipped;
            }
            double area=0;
            for(int i=0;i<points.Count;i++)
            {
                var a=points[i]; var b=points[(i+1)%points.Count];
                area+=a[0]*b[1]-a[1]*b[0];
            }
            return Math.Abs(area)>1e-8;
        }

        public static void Count(AvoidanceReport report)
        {
            if (report == null) return;
            report.ExactCount = 0; report.EstimatedCount = 0;
            foreach (AvoidZone z in report.Zones)
            {
                if (z == null || !z.Valid) continue;
                if (string.Equals(z.Confidence, "实际", StringComparison.Ordinal)) report.ExactCount++;
                else report.EstimatedCount++;
            }
        }
    }
}
