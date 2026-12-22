using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SwTplAddin
{
    /// <summary>链式设置 FrameworkElement 属性，便于在表达式中追加 margin/对齐。</summary>
    internal static class WpfExt
    {
        public static T WithMargin<T>(this T el, Thickness m) where T : FrameworkElement
        { el.Margin = m; return el; }
        public static T WithAlign<T>(this T el, HorizontalAlignment a) where T : FrameworkElement
        { el.HorizontalAlignment = a; return el; }
    }

    /// <summary>
    /// WPF 呈现层共享主题：颜色 / 字体 / 控件工厂 / Tooltip。
    /// token 与 03-UI重设计/DESIGN.md 第 1-4 章一一对应，纯代码构建，不依赖 XAML 编译。
    /// </summary>
    internal static class WpfTheme
    {
        // ---------- 颜色（DESIGN.md §2） ----------
        public static readonly Brush Canvas =Brush("#F1F5F9");
        public static readonly Brush Surface = Brush("#FFFFFF");
        public static readonly Brush Surface2 = Brush("#F8FAFC");
        public static readonly Brush Border =Brush("#E2E8F0");
        public static readonly Brush BorderStrong = Brush("#CBD5E1");
        public static readonly Brush Text1 =Brush("#0F172A");
        public static readonly Brush Text2 =Brush("#475569");
        public static readonly Brush Text3 =Brush("#64748B");
        public static readonly Brush Primary =Brush("#2563EB");
        public static readonly Brush PrimaryHover =Brush("#1D4ED8");
        public static readonly Brush PrimarySoft = Brush("#EFF6FF");
        public static readonly Brush Success =Brush("#15803D");
        public static readonly Brush SuccessSoft= Brush("#DCFCE7");
        public static readonly Brush Warning =Brush("#B45309");
        public static readonly Brush WarningSoft= Brush("#FEF3C7");
        public static readonly Brush Danger =Brush("#DC2626");
        public static readonly Brush DangerSoft = Brush("#FEE2E2");

        public static SolidColorBrush Brush(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public const string FontName = "Microsoft YaHei UI";
        // Segoe MDL2 Assets：无外部图片依赖的图标字体（DESIGN.md §3 图标 + 文字 + 色彩三重编码）
        public const string IconFont = "Segoe MDL2 Assets";

        // ---------- 文本 ----------
        public static TextBlock T(string text, double size = 13, Brush fg = null,
            FontWeight weight = default(FontWeight), TextAlignment align = TextAlignment.Left)
        {
            var tb = new TextBlock
            {
                Text = text ?? "",
                FontSize = size,
                Foreground = fg ?? Text1,
                TextAlignment = align,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (weight != default(FontWeight)) tb.FontWeight = weight;
            return tb;
        }

        public static TextBlock Icon(string glyph, double size = 14, Brush fg = null)
        {
            return new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily(IconFont),
                FontSize = size,
                Foreground = fg ?? Text2,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        // ---------- 按钮 ----------
        public enum ButtonKind { Primary, Secondary, Ghost, Danger }

        public static Button B(string text, ButtonKind kind, RoutedEventHandler onClick,
            string tip = null, string glyph = null, double height = 32)
        {
            var btn = new Button
            {
                Height = height,
                Padding = new Thickness(11, 0, 11, 0),
                FontFamily = new FontFamily(FontName),
                FontSize = 12.5,
                Cursor = System.Windows.Input.Cursors.Arrow,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            switch (kind)
            {
                case ButtonKind.Primary:
                    btn.Background = Primary; btn.Foreground = Brushes.White;
                    btn.BorderBrush = Primary; btn.FontWeight = FontWeights.SemiBold; break;
                case ButtonKind.Danger:
                    btn.Background = Surface; btn.Foreground = Danger;
                    btn.BorderBrush = BorderStrong; break;
                case ButtonKind.Ghost:
                    btn.Background = Brushes.Transparent; btn.Foreground = Text2;
                    btn.BorderBrush = Brushes.Transparent; break;
                default:
                    btn.Background = Surface; btn.Foreground = Text1;
                    btn.BorderBrush = BorderStrong; break;
            }
            btn.BorderThickness = new Thickness(1);
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (!string.IsNullOrEmpty(glyph))
                sp.Children.Add(new TextBlock
                {
                    Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = 13,
                    Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center
                });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            btn.Content = sp;
            if (onClick != null) btn.Click += onClick;
            if (!string.IsNullOrEmpty(tip)) ToolTip(btn, tip);
            return btn;
        }

        // ---------- Tooltip（DESIGN.md §4 / 用户确认：说明性文案不直接占页面） ----------
        public static void ToolTip(UIElement el, string text)
        {
            if (el == null || string.IsNullOrEmpty(text)) return;
            var tip = new System.Windows.Controls.ToolTip
            {
                Content = text,
                FontFamily = new FontFamily(FontName),
                FontSize = 12,
                Foreground = Text1,
                Background = Surface,
                BorderBrush = BorderStrong,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                HasDropShadow = true
            };
            ToolTipService.SetToolTip(el, tip);
            ToolTipService.SetInitialShowDelay(el, 350);
            ToolTipService.SetShowDuration(el, 8000);
        }

        // ---------- 输入 ----------
        public static TextBox Input(string text = null, string tip = null, bool readOnly = false)
        {
            var tb = new TextBox
            {
                Text = text ?? "",
                FontFamily = new FontFamily(FontName),
                FontSize = 12.5,
                Foreground = Text1,
                Background = readOnly ? Surface2 : Surface,
                BorderBrush = BorderStrong,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 5, 7, 5),
                Height = 32,
                VerticalContentAlignment = VerticalAlignment.Center,
                IsReadOnly = readOnly
            };
            if (!string.IsNullOrEmpty(tip)) ToolTip(tb, tip);
            return tb;
        }

        // ---------- 容器 ----------
        public static Border Card(UIElement child, Thickness? padding = null)
        {
            return new Border
            {
                Background = Surface,
                BorderBrush = Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = padding ?? new Thickness(10),
                Child = child
            };
        }

        public static Border Divider(bool vertical = false)
        {
            return new Border
            {
                Background = Border,
                Width = vertical ? 1 : double.NaN,
                Height = vertical ? double.NaN : 1
            };
        }

        public static Grid Row(params UIElement[] cells)
        {
            var g = new Grid();
            for (int i = 0; i < cells.Length; i++)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i].SetValue(Grid.ColumnProperty, i);
                g.Children.Add(cells[i]);
            }
            return g;
        }
    }
}
