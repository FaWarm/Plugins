import io

p = 'Models/TextGeometryModels.cs'
s = io.open(p, encoding='utf-8-sig').read()
s = s.replace('''        /// <summary>四边各内缩 margin 后的墨迹框；用于排除文本框边缘（基线/行距）接触。</summary>
        public TextRect Shrink(double margin)
        {
            return new TextRect(CenterX, CenterY, Angle,
                Math.Max(0, Width - 2 * margin), Math.Max(0, Height - 2 * margin), Exact);
        }
''', '''        /// <summary>四边各内缩 margin 后的框；用于排除框边留白接触。</summary>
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
''')
start = s.index('        /// <summary>墨迹边距，mm')
end = s.index('    /// <summary>圆弧，按短弧采样为折线用于相交判定。</summary>')
new = '''        /// <summary>兼容旧口径（保留给诊断），实际字形范围请用 GlyphCore。</summary>
        public const double InkMarginMm = 0.3;
        /// <summary>
        /// SolidWorks GetTextPositionAtIndex 返回的标注点位于文字框底边下方：
        /// 文字与尺寸线/引线的间距约为 0.22 倍字高（默认 3.5mm 字高约 0.77mm，与
        /// Annotation.GetTextFormat(0).CharHeightInPts 乘 0.000064m 一致）。
        /// </summary>
        public const double NormalGapFactor = 0.22;
        /// <summary>
        /// GetTextInBoxWidth 给出的框宽含左右留白（约 0.343 倍字高每侧，默认 3.5mm 约 1.2mm）；
        /// 判定压线/重叠须扣除，否则文字框两端空白处的贴边尺寸线会被误报。
        /// </summary>
        public const double AlongPadFactor = 0.343;
        /// <summary>文字框高度方向的上下留白（字形墨迹高约 0.8 倍框高）。</summary>
        public const double NormalPadFactor = 0.10;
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

'''
s = s[:start] + new + s[end:]
io.open(p, 'w', encoding='utf-8-sig').write(s)

p = 'Tests/CoreSmoke.cs'
t = io.open(p, encoding='utf-8-sig').read()
t = t.replace('Check(Math.Abs(viaAnchor.CenterY - 51.75) < 1e-9 && Math.Abs(viaAnchor.CenterX - 110) < 1e-9,',
              'Check(Math.Abs(viaAnchor.CenterY - (50 + 3.5 * 0.72)) < 1e-9 && Math.Abs(viaAnchor.CenterX - 110) < 1e-9,')
t = t.replace('Check(Math.Abs(rotatedAnchor.CenterX + 1.75) < 1e-9 && Math.Abs(rotatedAnchor.CenterY - 10) < 1e-9,',
              'Check(Math.Abs(rotatedAnchor.CenterX + 3.5 * 0.72) < 1e-9 && Math.Abs(rotatedAnchor.CenterY - 10) < 1e-9,')
io.open(p, 'w', encoding='utf-8-sig').write(t)
print('done')
