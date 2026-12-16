using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SwTplAddin
{
    /// <summary>
    /// UI 统一错误呈现：弹窗告知“原因 + 处理建议”，同时落盘便于事后追溯。
    /// 任何 UI 操作异常都应经过这里，而不是只写一行日志后静默返回。
    /// 弹窗使用 WPF 呈现，保持设计与 TaskPane / ManagerWindow 一致。
    /// </summary>
    public static class TplDialog
    {
        private static string LogDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SwTplAddin", "logs");
            }
        }

        public static void Show(IWin32Window owner, string operation, Exception exc)
        {
            string text = TplGuard.Describe(exc);
            WriteLog(operation, text, exc);
            try
            {
                TplMessageWindow.Notice(owner, "操作失败：" + operation, text, true);
            }
            catch (Exception)
            {
                // 弹窗本身失败不影响主流程，错误信息已落盘。
            }
        }

        /// <summary>操作成功但存在降级/中止项时也明确告知用户，不伪造“全部成功”。</summary>
        public static void Warn(IWin32Window owner, string title, string message, string remedy)
        {
            string text = message + Environment.NewLine +
                          "处理建议：" + (string.IsNullOrEmpty(remedy) ? TplGuard.DefaultRemedy : remedy);
            WriteLog(title, text, null);
            try
            {
                TplMessageWindow.Notice(owner, title, text, false);
            }
            catch (Exception)
            {
                // 弹窗本身失败不影响主流程，信息已落盘。
            }
        }

        private static void WriteLog(string operation, string text, Exception exc)
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                var sb = new StringBuilder();
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.Append("  [").Append(operation).Append("] ");
                sb.Append(text.Replace(Environment.NewLine, " | "));
                if (exc != null && exc.StackTrace != null)
                    sb.Append(" | stack=").Append(exc.StackTrace.Replace(Environment.NewLine, " "));
                sb.AppendLine();
                File.AppendAllText(Path.Combine(LogDir, "ui_errors.log"), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>
    /// 轻量 WPF 消息 / 确认窗：圆角面板、语义图标、可换行正文与明确按钮。
    /// 不引入 XAML 编译，复用 WpfTheme token。
    /// </summary>
    internal sealed class TplMessageWindow : System.Windows.Window
    {
        private bool _confirmed;

        private TplMessageWindow(string title, string message, bool isError, bool confirm)
        {
            Title = title;
            MinWidth = 380;
            MaxWidth = 560;
            SizeToContent = System.Windows.SizeToContent.WidthAndHeight;
            ResizeMode = System.Windows.ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen;
            Background = WpfTheme.Canvas;
            FontFamily = new System.Windows.Media.FontFamily(WpfTheme.FontName);

            var root = new System.Windows.Controls.Grid { Margin = new System.Windows.Thickness(18, 16, 18, 16) };
            root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = System.Windows.GridLength.Auto });
            root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new System.Windows.GridLength(1, System.Windows.GridUnitType.Star) });
            root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = System.Windows.GridLength.Auto });

            var head = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            head.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = isError ? "\uE711" : "\uE7BA",
                FontFamily = new System.Windows.Media.FontFamily(WpfTheme.IconFont),
                FontSize = 16,
                Foreground = isError ? WpfTheme.Danger : WpfTheme.Warning,
                Margin = new System.Windows.Thickness(0, 0, 8, 0),
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            });
            head.Children.Add(WpfTheme.T(title, 15, WpfTheme.Text1, System.Windows.FontWeights.SemiBold));
            root.Children.Add(head);

            var msg = new System.Windows.Controls.TextBlock
            {
                Text = message ?? "",
                FontSize = 13,
                Foreground = WpfTheme.Text1,
                TextWrapping = System.Windows.TextWrapping.Wrap,
                LineHeight = 20,
                Margin = new System.Windows.Thickness(0, 14, 0, 0)
            };
            var scroll = new System.Windows.Controls.ScrollViewer
            {
                Content = msg,
                MaxHeight = 280,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled
            };
            scroll.SetValue(System.Windows.Controls.Grid.RowProperty, 1);
            root.Children.Add(scroll);

            var buttons = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new System.Windows.Thickness(0, 16, 0, 0)
            };
            if (confirm)
            {
                var no = WpfTheme.B("取消", WpfTheme.ButtonKind.Secondary, delegate { DialogResult = false; });
                no.MinWidth = 88;
                no.Margin = new System.Windows.Thickness(0, 0, 8, 0);
                buttons.Children.Add(no);
            }
            var yes = WpfTheme.B(confirm ? "确定" : "知道了", WpfTheme.ButtonKind.Primary, delegate
            {
                _confirmed = true;
                DialogResult = true;
            });
            yes.MinWidth = 88;
            buttons.Children.Add(yes);
            buttons.SetValue(System.Windows.Controls.Grid.RowProperty, 2);
            root.Children.Add(buttons);

            Content = root;
            PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    DialogResult = false;
                    e.Handled = true;
                }
            };
        }

        public static void Notice(IWin32Window owner, string title, string message, bool isError)
        {
            var window = new TplMessageWindow(title, message, isError, false);
            try
            {
                if (owner != null && owner.Handle != IntPtr.Zero)
                    new System.Windows.Interop.WindowInteropHelper(window).Owner = owner.Handle;
            }
            catch (Exception)
            {
                // 无可用宿主句柄时居中显示即可。
            }
            window.ShowDialog();
        }

        public static bool Confirm(System.Windows.Window owner, string title, string message)
        {
            var window = new TplMessageWindow(title, message, true, true);
            if (owner != null) window.Owner = owner;
            window.ShowDialog();
            return window.DialogResult == true && window._confirmed;
        }
    }
}
