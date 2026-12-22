using System;
using System.Collections.Generic;
using SolidWorks.Interop.sldworks;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// P1-B：从 IDisplayDimension 的实际显示数据读取文字框、尺寸线与圆弧。
    /// 数据不可用时回退到原估算框，并标记 Exact=false。
    /// </summary>
    internal static class TextGeometryReader
    {
        internal static TextGeometry Read(IDisplayDimension dim, DimItem item, double textHeightMm, string side)
        {
            var geometry = new TextGeometry();
            try
            {
                DisplayData data = dim == null ? null : dim.IGetDisplayData();
                if (data != null)
                {
                    int textCount = data.GetTextCount();
                    var labels = new List<string>();
                    for (int i = 0; i < textCount; i++)
                    {
                        double[] pos = data.GetTextPositionAtIndex(i) as double[];
                        if (pos == null || pos.Length < 2) continue;
                        double angle = data.GetTextAngleAtIndex(i);
                        double height = data.GetTextHeightAtIndex(i) * 1000;
                        double width = data.GetTextInBoxWidthAtIndex(i) * 1000;
                        if (!(height > 0)) height = textHeightMm;
                        if (!(width > 0)) width = Math.Max(textHeightMm, item.WidthM);
                        if (!(width > 0)) continue;
                        TextRect rect = FromAnchor(pos[0] * 1000, pos[1] * 1000, angle, width, height, true);
                        string label = null;
                        try { label = data.GetTextAtIndex(i) as string; } catch (Exception) { }
                        if (!string.IsNullOrWhiteSpace(label)) labels.Add(label.Trim());
                        geometry.Texts.Add(TextLineRules.TrimToInk(rect, label));
                    }
                    if (labels.Count > 0) geometry.DisplaySignature = string.Join("\u001f", labels.ToArray());

                    int lineCount = data.GetLineCount();
                    for (int i = 0; i < lineCount; i++)
                    {
                        double[] raw = data.GetLineAtIndex3(i) as double[];
                        if (raw == null || raw.Length < 10) continue;
                        geometry.Lines.Add(new Segment2D {
                            X1 = raw[4] * 1000, Y1 = raw[5] * 1000,
                            X2 = raw[7] * 1000, Y2 = raw[8] * 1000
                        });
                    }

                    int arcCount = data.GetArcCount();
                    for (int i = 0; i < arcCount; i++)
                    {
                        double[] raw = data.GetArcAtIndex(i) as double[];
                        if (raw == null || raw.Length < 10) continue;
                        double cx = raw[7] * 1000, cy = raw[8] * 1000;
                        double r = Math.Sqrt(Math.Pow(raw[1] * 1000 - cx, 2) + Math.Pow(raw[2] * 1000 - cy, 2));
                        if (!(r > 0)) continue;
                        geometry.Arcs.Add(new Arc2D {
                            Cx = cx, Cy = cy, R = r,
                            Start = Math.Atan2(raw[2] * 1000 - cy, raw[1] * 1000 - cx),
                            End = Math.Atan2(raw[5] * 1000 - cy, raw[4] * 1000 - cx)
                        });
                    }
                }
            }
            catch (Exception) { }

            if (geometry.Texts.Count == 0)
            {
                double angle2 = side == "左" || side == "右" ? Math.PI / 2 : 0;
                double width2 = item.WidthM > 0 ? item.WidthM : textHeightMm;
                geometry.Texts.Add(new TextRect(item.OldX, item.OldY, angle2, width2, textHeightMm, false));
            }
            geometry.HasActualData = true;
            foreach (TextRect rect in geometry.Texts) geometry.HasActualData &= rect.Exact;
            return geometry;
        }

        /// <summary>
        /// 由 SolidWorks 文字锚点（文本框底边中点）换算有向文字框中心。
        /// 沿文字方向偏移半个框宽，再沿文字法向（-sin, cos）偏移半个字高；
        /// 旧实现只加了沿字向的半宽，导致水平文字框整体下移半个字高、竖排文字向一侧偏斜。
        /// </summary>
        internal static TextRect FromAnchor(double anchorXmm, double anchorYmm, double angle,
            double widthMm, double heightMm, bool exact)
        {
            return TextLineRules.FromAnchor(anchorXmm, anchorYmm, angle, widthMm, heightMm, exact);
        }

        /// <summary>由 IDisplayData 的文字项构造实际文字框，供避让区等复用同一锚点口径。</summary>
        internal static TextRect FromDisplay(DisplayData data, int index)
        {
            if (data == null) return new TextRect();
            double[] pos = data.GetTextPositionAtIndex(index) as double[];
            if (pos == null || pos.Length < 2) return new TextRect();
            double angle = data.GetTextAngleAtIndex(index);
            double width = data.GetTextInBoxWidthAtIndex(index) * 1000;
            double height = data.GetTextHeightAtIndex(index) * 1000;
            if (!(width > 0 && height > 0)) return new TextRect();
            TextRect rect = FromAnchor(pos[0] * 1000, pos[1] * 1000, angle, width, height, true);
            string label = null;
            try { label = data.GetTextAtIndex(index) as string; } catch (Exception) { }
            return TextLineRules.TrimToInk(rect, label);
        }

        /// <summary>筛选穿过文字标注点的尺寸线段；端点接触允许 0.05 mm 容差。</summary>
        internal static List<Segment2D> PrimaryLines(TextGeometry geometry, DimItem item)
        {
            var result = new List<Segment2D>();
            if (geometry == null || item == null) return result;
            const double tol = .05;
            foreach (Segment2D seg in geometry.Lines)
            {
                if (!seg.Valid || seg.Length < .1) continue;
                double dx = seg.X2 - seg.X1, dy = seg.Y2 - seg.Y1;
                double len = seg.Length;
                double ux = dx / len, uy = dy / len;
                double px = item.OldX - seg.X1, py = item.OldY - seg.Y1;
                double along = px * ux + py * uy;
                double perp = Math.Abs(-uy * px + ux * py);
                if (perp <= tol && along >= -tol && along <= len + tol) result.Add(seg);
            }
            return result;
        }
    }
}
