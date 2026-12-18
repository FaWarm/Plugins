using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 导出进度/结果窗口：分步骤实时状态，完成后提供打开 DWG 与定位文件夹按钮。
    /// 不使用 ShowDialog，避免阻塞 Dispatcher；导出期间禁用关闭，完成后手动关闭。
    /// </summary>
    public partial class ExportProgressWindow : Window
    {
        public enum StepState { Waiting, Running, Done, Failed, Skipped }

        private static readonly string[] StepNames = new string[]
        {
            "准备映射与字体配置",
            "保存原图",
            "打开导出副本",
            "标注分层",
            "SolidWorks 转换 DWG",
            "清理临时副本并恢复设置",
            "DWG 样式后处理",
            "导出核验"
        };

        private readonly DispatcherTimer _timer;
        private readonly List<ExportStepRow> _steps = new List<ExportStepRow>();
        private DateTime _started;
        private bool _running = true;
        private bool _centered;
        private string _outputPath = "";

        public ExportProgressWindow()
        {
            InitializeComponent();
            foreach (string name in StepNames) _steps.Add(new ExportStepRow(name));
            StepList.ItemsSource = _steps;
            Bar.Maximum = _steps.Count;
            ProgressText.Text = "步骤 0 / " + _steps.Count;
            _started = DateTime.Now;
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(200);
            _timer.Tick += delegate { UpdateElapsed(); };
            _timer.Start();
            LayoutUpdated += delegate
            {
                if (!_centered && ActualHeight > 0) { CenterOnOwner(); _centered = true; }
            };
        }

        private void UpdateElapsed()
        {
            ElapsedText.Text = "已用 " + (DateTime.Now - _started).TotalSeconds.ToString("0.0") + " 秒";
            foreach (ExportStepRow row in _steps) row.RefreshRunning();
        }

        /// <summary>后台阶段回调（UI 线程调用）：按阶段名推进步骤状态。</summary>
        public void Stage(string text)
        {
            if (_running && !string.IsNullOrEmpty(text))
            {
                int index = MatchStep(text);
                if (index >= 0) BeginStep(index);
                else if (text == "导出完成") MarkAllDone();
            }
            UpdateElapsed();
        }

        private static int MatchStep(string text)
        {
            if (text.StartsWith("准备", StringComparison.Ordinal)) return 0;
            if (text.StartsWith("保存", StringComparison.Ordinal)) return 1;
            if (text.StartsWith("打开", StringComparison.Ordinal)) return 2;
            if (text.StartsWith("标注", StringComparison.Ordinal)) return 3;
            if (text.IndexOf("转换", StringComparison.Ordinal) >= 0) return 4;
            if (text.StartsWith("清理", StringComparison.Ordinal)) return 5;
            if (text.StartsWith("DWG 样式", StringComparison.Ordinal)) return 6;
            if (text.StartsWith("导出核验", StringComparison.Ordinal)) return 7;
            return -1;
        }

        private void BeginStep(int index)
        {
            DateTime now = DateTime.Now;
            for (int i = 0; i < index; i++)
            {
                ExportStepRow row = _steps[i];
                if (row.State == StepState.Running) row.Finish(StepState.Done, now);
                else if (row.State == StepState.Waiting) row.Finish(StepState.Skipped, now);
            }
            ExportStepRow current = _steps[index];
            if (current.State != StepState.Running) current.Start(now);
            Bar.Value = index;
            ProgressText.Text = "步骤 " + (index + 1) + " / " + _steps.Count;
        }

        private void MarkAllDone()
        {
            DateTime now = DateTime.Now;
            foreach (ExportStepRow row in _steps)
            {
                if (row.State == StepState.Running) row.Finish(StepState.Done, now);
                else if (row.State == StepState.Waiting) row.Finish(StepState.Skipped, now);
            }
            Bar.Value = _steps.Count;
            ProgressText.Text = "步骤 " + _steps.Count + " / " + _steps.Count;
            HeaderText.Text = "导出完成，正在整理结果…";
        }

        /// <summary>导出结束：停留在结果态，显示打开按钮；失败时禁用打开按钮。</summary>
        public void Complete(ExportResult result, string error)
        {
            _running = false;
            _timer.Stop();
            Topmost = false;
            CloseButton.IsEnabled = true;
            UpdateElapsed();

            if (result == null || !string.IsNullOrEmpty(error))
            {
                HeaderText.Text = "导出失败";
                HintText.Text = string.IsNullOrEmpty(error) ? "导出未返回结果。" : error;
                DateTime now = DateTime.Now;
                foreach (ExportStepRow row in _steps)
                {
                    if (row.State == StepState.Running) row.Finish(StepState.Failed, now);
                    else if (row.State == StepState.Waiting) row.Finish(StepState.Skipped, now);
                }
                PathText.Visibility = Visibility.Collapsed;
                return;
            }

            MarkAllDone();
            _outputPath = result.OutputPath ?? "";
            bool hasFile = _outputPath.Length > 0 && File.Exists(_outputPath);
            OpenFileButton.IsEnabled = hasFile;
            OpenFolderButton.IsEnabled = hasFile || (Directory.Exists(Path.GetDirectoryName(_outputPath)) && _outputPath.Length > 0);
            HeaderText.Text = string.Equals(result.VerificationStatus, "Failed", StringComparison.Ordinal)
                ? "导出完成（核验未通过，请复核）" : "导出完成";
            HintText.Text = result.Summary;
            PathText.Text = hasFile ? "输出文件：" + _outputPath : "未找到输出文件：" + _outputPath;
            PathText.Visibility = Visibility.Visible;
        }

        private void OpenFile_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!File.Exists(_outputPath)) { MessageBox.Show("输出文件不存在：" + _outputPath); return; }
                Process.Start(new ProcessStartInfo(_outputPath) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("打开 DWG 失败：" + ex.Message); }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = Path.GetDirectoryName(_outputPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    MessageBox.Show("输出目录不存在：" + dir);
                    return;
                }
                string args = File.Exists(_outputPath)
                    ? "/select,\"" + _outputPath + "\"" : "\"" + dir + "\"";
                Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("打开文件夹失败：" + ex.Message); }
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_running) e.Cancel = true; // 导出中禁止误关，完成后允许关闭。
            base.OnClosing(e);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        /// <summary>居中于宿主窗口；宿主不可用则居中于主工作区。</summary>
        private void CenterOnOwner()
        {
            Rect area = SystemParameters.WorkArea;
            double width = ActualWidth > 0 ? ActualWidth : Width;
            double height = ActualHeight > 0 ? ActualHeight : 360;
            double left = area.Left + (area.Width - width) / 2;
            double top = area.Top + (area.Height - height) / 2;
            IntPtr handle = Owner == null ? IntPtr.Zero : new WindowInteropHelper(Owner).Handle;
            RECT rect;
            if (handle != IntPtr.Zero && GetWindowRect(handle, out rect))
            {
                left = rect.Left + ((rect.Right - rect.Left) - width) / 2;
                top = rect.Top + ((rect.Bottom - rect.Top) - height) / 2;
            }
            Left = Math.Max(area.Left, Math.Min(left, area.Right - width));
            Top = Math.Max(area.Top, Math.Min(top, area.Bottom - height));
        }

        public class ExportStepRow : INotifyPropertyChanged
        {
            private StepState _state = StepState.Waiting;
            private string _statusText = "等待中";
            private DateTime _startedAt;

            public ExportStepRow(string name) { DisplayName = name; }

            public string DisplayName { get; private set; }

            public StepState State { get { return _state; } }

            public string StatusText { get { return _statusText; } }

            public Brush StatusBrush
            {
                get
                {
                    byte r = 0x94, g = 0xA3, b = 0xB8;
                    if (_state == StepState.Running) { r = 0x25; g = 0x63; b = 0xEB; }
                    else if (_state == StepState.Done) { r = 0x15; g = 0x80; b = 0x3D; }
                    else if (_state == StepState.Failed) { r = 0xDC; g = 0x26; b = 0x26; }
                    return new SolidColorBrush(Color.FromRgb(r, g, b));
                }
            }

            public void Start(DateTime now)
            {
                _startedAt = now;
                SetState(StepState.Running, "进行中 0.0s");
            }

            public void Finish(StepState state, DateTime now)
            {
                double seconds = (now - _startedAt).TotalSeconds;
                string text;
                if (state == StepState.Done) text = "完成 " + seconds.ToString("0.0") + "s";
                else if (state == StepState.Failed) text = "失败";
                else if (state == StepState.Skipped) text = "跳过";
                else text = "等待中";
                SetState(state, text);
            }

            public void RefreshRunning()
            {
                if (_state != StepState.Running) return;
                SetState(StepState.Running,
                    "进行中 " + (DateTime.Now - _startedAt).TotalSeconds.ToString("0.0") + "s");
            }

            private void SetState(StepState state, string text)
            {
                _state = state;
                _statusText = text;
                if (PropertyChanged != null)
                {
                    PropertyChanged(this, new PropertyChangedEventArgs("StatusText"));
                    PropertyChanged(this, new PropertyChangedEventArgs("StatusBrush"));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }
    }
}
