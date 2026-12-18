import io

p = 'Models/TextGeometryModels.cs'
s = io.open(p, encoding='utf-8-sig').read()
old_consts = '''        /// <summary>
        /// GetTextInBoxWidth 给出的框宽含左右留白（约 0.343 倍字高每侧，默认 3.5mm 约 1.2mm）；
        /// 判定压线/重叠须扣除，否则文字框两端空白处的贴边尺寸线会被误报。
        /// </summary>
        public const double AlongPadFactor = 0.343;
        /// <summary>文字框高度方向的上下留白（字形墨迹高约 0.8 倍框高）。</summary>
        public const double NormalPadFactor = 0.115;
'''
new_consts = '''        /// <summary>
        /// GetTextInBoxWidth 给出的框宽含字距留白；Reader 会按文字内容收紧 Width 到字形宽度，
        /// 此处再给笔画外沿留少量安全边距（0.04 倍字高）。
        /// </summary>
        public const double AlongPadFactor = 0.04;
        /// <summary>文字框高度方向的上下留白（字形墨迹高约 0.77 倍框高）。</summary>
        public const double NormalPadFactor = 0.115;
'''
assert old_consts in s
s = s.replace(old_consts, new_consts)
old_fn = '''        /// <summary>从显示文字框扣除两端空白与上下行距，得到实际字形范围。</summary>
        public static TextRect GlyphCore(TextRect rect)
        {
            double h = Math.Max(0, rect.Height);
            return rect.ShrinkAxis(AlongPadFactor * h, NormalPadFactor * h);
        }
'''
new_fn = '''        /// <summary>
        /// 依据 IDisplayData.GetTextAtIndex 的实际显示字符串，把 GetTextInBoxWidth 的
        /// 宽框（含两端留白）收紧为字形宽度；超出框宽的按框宽处理。占位符按单个符号估宽。
        /// </summary>
        public static TextRect TrimToInk(TextRect rect, string text)
        {
            double h = Math.Max(0, rect.Height);
            if (h <= 0 || string.IsNullOrEmpty(text)) return rect;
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
                if (c == '\\r' || c == '\\n') continue;
                if (c >= 0x2E80) sum += 0.92 * h;
                else if (c == ' ') sum += 0.30 * h;
                else if (c == '.' || c == ',' || c == ':' || c == '\\'') sum += 0.20 * h;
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
'''
assert old_fn in s
s = s.replace(old_fn, new_fn)
io.open(p, 'w', encoding='utf-8-sig').write(s)

p = 'Services/TextGeometryReader.cs'
s = io.open(p, encoding='utf-8-sig').read()
old = '''                    int textCount = data.GetTextCount();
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
                        geometry.Texts.Add(FromAnchor(pos[0] * 1000, pos[1] * 1000, angle, width, height, true));
                    }
'''
new = '''                    int textCount = data.GetTextCount();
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
                        geometry.Texts.Add(TextLineRules.TrimToInk(rect, label));
                    }
'''
assert old in s
s = s.replace(old, new)
old2 = '''            double width = data.GetTextInBoxWidthAtIndex(index) * 1000;
            double height = data.GetTextHeightAtIndex(index) * 1000;
            if (!(width > 0 && height > 0)) return new TextRect();
            return FromAnchor(pos[0] * 1000, pos[1] * 1000, angle, width, height, true);
'''
new2 = '''            double width = data.GetTextInBoxWidthAtIndex(index) * 1000;
            double height = data.GetTextHeightAtIndex(index) * 1000;
            if (!(width > 0 && height > 0)) return new TextRect();
            TextRect rect = FromAnchor(pos[0] * 1000, pos[1] * 1000, angle, width, height, true);
            string label = null;
            try { label = data.GetTextAtIndex(index) as string; } catch (Exception) { }
            return TextLineRules.TrimToInk(rect, label);
'''
assert old2 in s
s = s.replace(old2, new2)
io.open(p, 'w', encoding='utf-8-sig').write(s)
print('ok')
