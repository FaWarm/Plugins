using System;
using System.Windows;
using System.Windows.Input;

namespace SwTplAddin
{
    /// <summary>
    /// 轻量 WPF 消息 / 确认窗：布局在 TplMessageWindow.xaml，这里只做状态与交互。
    /// 圆角面板、语义图标、可换行正文与明确按钮见 XAML。
    /// </summary>
    public partial class TplMessageWindow : Window
    {
        private bool _confirmed;

        private TplMessageWindow(string title, string message, bool isError, bool confirm)
        {
            InitializeComponent();
            Title = title ?? "";
            HeadTitle.Text = title ?? "";
            MessageText.Text = message ?? "";

            if (isError)
            {
                HeadIcon.Text = "\uE711";
                HeadIcon.Foreground = WpfTheme.Danger;
            }
            else
            {
                HeadIcon.Text = "\uE7BA";
                HeadIcon.Foreground = WpfTheme.Warning;
            }

            if (confirm)
            {
                CancelButton.Visibility = Visibility.Visible;
                OkButton.Content = "确定";
            }
            else
            {
                CancelButton.Visibility = Visibility.Collapsed;
                OkButton.Content = "知道了";
            }

            PreviewKeyDown += OnPreviewKeyDown;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            _confirmed = true;
            DialogResult = true;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                e.Handled = true;
            }
        }

        public static void Notice(System.Windows.Forms.IWin32Window owner, string title, string message, bool isError)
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

        public static bool Confirm(Window owner, string title, string message)
        {
            var window = new TplMessageWindow(title, message, true, true);
            if (owner != null) window.Owner = owner;
            window.ShowDialog();
            return window.DialogResult == true && window._confirmed;
        }
    }
}
