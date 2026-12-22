using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WinForms = System.Windows.Forms;
using SldWorks = SolidWorks.Interop.sldworks;

namespace SwDrawingToolsAddin
{
    public partial class ToolPaneView : UserControl
    {
        private readonly ObservableCollection<DimItem> _rows = new ObservableCollection<DimItem>();
        private LayoutReport _report, _undoReport;
        private DimLayoutService _layout;
        private DwgExportService _exporter;
        private DrawingCheckService _checker;
        private DrawingRegionService _region;
        private PageScopeService _pages;
        private PageReport _pageReport;
        private readonly ObservableCollection<LayoutReport> _pageReports = new ObservableCollection<LayoutReport>();
        private CheckReport _checkReport;
        private readonly ObservableCollection<CheckIssue> _checkRows = new ObservableCollection<CheckIssue>();
        private RegionReport _regionReport;
        private readonly ObservableCollection<ViewRegion> _regionRows = new ObservableCollection<ViewRegion>();
        private bool _regionCollapsed;
        private readonly List<BatchItemResult> _batchItems = new List<BatchItemResult>();
        private BatchReport _batchReport;
        private BatchCancel _batchCancel;
        private System.Threading.Thread _batchThread;
        private bool _batchRunning;
        private System.Threading.Thread _exportThread;
        private bool _exportRunning;

        private DwgMappingWindow _mappingWindow;

        // LiveSmoke/PaneLive 在无 WPF Application 的容器中运行，需要通过静态引用定位结果窗口。
        public static ExportProgressWindow LastExportProgressWindow { get; private set; }

        // 后台线程获取 SolidWorks：优先复用插件进程内实例；GetActiveObject 依赖 ROT 注册，
        // 独立宿主 / 非交互会话下常抛 MK_E_UNAVAILABLE，故用 ProgID 激活回退。
        internal static SldWorks.ISldWorks ResolveWorkerSw()
        {
            var connect = SwDrawingToolsConnect.Instance;
            if (connect != null && connect.SwApp != null) return connect.SwApp;
            try
            {
                return (SldWorks.ISldWorks)System.Runtime.InteropServices.Marshal.GetActiveObject("SldWorks.Application");
            }
            catch
            {
                return (SldWorks.ISldWorks)Activator.CreateInstance(Type.GetTypeFromProgID("SldWorks.Application"));
            }
        }

        public ToolPaneView()
        {
            InitializeComponent();
            DimGrid.ItemsSource = _rows;
            CheckGrid.ItemsSource = _checkRows;
            RegionGrid.ItemsSource = _regionRows;
            BatchGrid.ItemsSource = _batchItems;
            PageReportBox.ItemsSource = _pageReports;
            RefreshChoices();
            ToolConfig.LogPosted += ToolConfig_LogPosted;
        }

        private void UserControl_Unloaded(object sender, RoutedEventArgs e)
        {
            ToolConfig.LogPosted -= ToolConfig_LogPosted;
        }

        private readonly List<string> _liveLogs = new List<string>();

        /// <summary>底部实时日志：保留最近数条，单行横向滚动显示，完整内容仍在 addin.log。</summary>
        private void AppendLiveLog(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text) || LiveLogBox == null) return;
                string prefix = System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2}\s")
                    ? "" : DateTime.Now.ToString("HH:mm:ss") + " ";
                _liveLogs.Add(prefix + text.Trim());
                while (_liveLogs.Count > 6) _liveLogs.RemoveAt(0);
                LiveLogBox.Text = string.Join("  |  ", _liveLogs.ToArray());
                LiveLogBox.ScrollToEnd();
            }
            catch (Exception) { }
        }

        private void ToolConfig_LogPosted(string line)
        {
            try
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.BeginInvoke(new Action<string>(ToolConfig_LogPosted), line);
                    return;
                }
                AppendLiveLog(line);
                // ERROR 级日志同步抬到告警条：后台线程异常即使被 catch，UI 也不再“看起来成功”。
                if (line != null && line.IndexOf("[ERROR]", StringComparison.Ordinal) >= 0 &&
                    line.IndexOf("LogPosted", StringComparison.Ordinal) < 0)
                    ShowAlert(line.Length > 160 ? line.Substring(0, 160) + "…" : line, true);
            }
            catch (Exception) { }
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            ProfileBox.Text = ToolConfig.ProfilePath;
            SldWorks.ISldWorks sw = SwDrawingToolsConnect.Instance == null ? null : SwDrawingToolsConnect.Instance.SwApp;
            if (sw == null)
            {
                Status("SolidWorks 未连接；界面可浏览，操作需等待插件加载。");
                return;
            }
            _layout = new DimLayoutService(sw);
            _exporter = new DwgExportService(sw);
            _checker = new DrawingCheckService(sw);
            _region = new DrawingRegionService(sw);
            _pages = new PageScopeService(sw, _layout);
            Status("已连接 SolidWorks。");
        }

        private void MapSettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_mappingWindow == null || !_mappingWindow.IsLoaded)
                {
                    _mappingWindow = new DwgMappingWindow(ProfileBox.Text, Status);
                    Window owner = Window.GetWindow(this);
                    if (owner != null) _mappingWindow.Owner = owner;
                    _mappingWindow.Closed += MappingWindow_Closed;
                }
                if (!_mappingWindow.IsVisible) _mappingWindow.Show();
                _mappingWindow.Activate();
                Status("映射设置窗口已打开；修改会立即保存并生效。");
            }
            catch (Exception exc)
            {
                Status("打开映射设置失败：" + exc.Message);
            }
        }

        private void MappingWindow_Closed(object sender, EventArgs e)
        {
            _mappingWindow = null;
        }

        /// <summary>打开日志目录：addin.log 与轮转日志都在 ToolConfig.WorkspaceDir 下。</summary>
        private void OpenLogFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = ToolConfig.WorkspaceDir;
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"")
                {
                    UseShellExecute = true
                });
                Status("已打开日志文件夹：" + dir);
            }
            catch (Exception exc)
            {
                Status("打开日志文件夹失败：" + exc.Message);
                MessageBox.Show("打开日志文件夹失败：" + exc.Message, "图纸工具",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Status(string text)
        {
            StatusText.Text = text;
        }

        /// <summary>异常告警条：把日志/核验中的错误信号显式呈现在 UI，默认折叠，不占用正常布局。</summary>
        private void ShowAlert(string text, bool error)
        {
            try
            {
                if (AlertBar == null || AlertText == null) return;
                if (string.IsNullOrWhiteSpace(text))
                {
                    AlertBar.Visibility = Visibility.Collapsed;
                    AlertText.Text = "";
                    return;
                }
                AlertBar.Visibility = Visibility.Visible;
                AlertBar.Background = new System.Windows.Media.SolidColorBrush(
                    error ? System.Windows.Media.Color.FromRgb(0xFE, 0xE2, 0xE2)
                          : System.Windows.Media.Color.FromRgb(0xFF, 0xF7, 0xED));
                AlertBar.BorderBrush = new System.Windows.Media.SolidColorBrush(
                    error ? System.Windows.Media.Color.FromRgb(0xDC, 0x26, 0x26)
                          : System.Windows.Media.Color.FromRgb(0xB4, 0x53, 0x09));
                AlertText.Foreground = new System.Windows.Media.SolidColorBrush(
                    error ? System.Windows.Media.Color.FromRgb(0xB9, 0x1C, 0x1C)
                          : System.Windows.Media.Color.FromRgb(0x9A, 0x41, 0x0B));
                AlertText.Text = (error ? "✖ 异常：" : "⚠ 提示：") + text;
                AlertText.ToolTip = text;
            }
            catch (Exception) { }
        }

        /// <summary>从导出消息与核验结果中抽取需要在 UI 显式呈现的异常信号；无信号返回空串。</summary>
        private static string CollectExportIssues(ExportResult result)
        {
            var issues = new List<string>();
            if (result == null) return "导出未返回结果。";
            if (!string.IsNullOrEmpty(result.VerificationDetail) &&
                result.VerificationDetail.IndexOf("VERIFY_OK", StringComparison.Ordinal) < 0 &&
                (string.Equals(result.VerificationStatus, "Failed", StringComparison.Ordinal) ||
                 result.VerificationDetail.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0))
                issues.Add("核验：" + result.VerificationDetail);
            if (string.Equals(result.VerificationStatus, "Failed", StringComparison.Ordinal))
                issues.Add("导出核验未通过");
            if (result.RecoveryFailed) issues.Add("环境恢复失败");
            foreach (string raw in result.Messages ?? new List<string>())
            {
                string m = raw ?? "";
                if (m.StartsWith("导出核验失败：", StringComparison.Ordinal) ||
                    m.StartsWith("样式处理失败：", StringComparison.Ordinal) ||
                    m.StartsWith("导出清理或恢复失败：", StringComparison.Ordinal) ||
                    m.StartsWith("导出失败：", StringComparison.Ordinal) ||
                    m.IndexOf("[ERROR]", StringComparison.Ordinal) >= 0 ||
                    m.IndexOf("失败：", StringComparison.Ordinal) >= 0)
                    issues.Add(m.Length > 120 ? m.Substring(0, 120) + "…" : m);
                else if (m.StartsWith("字体映射：", StringComparison.Ordinal) &&
                         (m.Contains("非阻断") || m.Contains("未合并") || m.Contains("不可写")))
                    issues.Add("字体映射未合并（非阻断，片段已保留）");
            }
            return issues.Count == 0 ? "" : string.Join("  |  ", issues.Distinct().ToArray());
        }

        /// <summary>醒目状态提示：成功绿/失败红加粗，普通文字恢复默认色。</summary>
        private void StatusBanner(string text, bool ok)
        {
            StatusText.Text = text;
            StatusText.Foreground = new System.Windows.Media.SolidColorBrush(
                ok ? System.Windows.Media.Color.FromRgb(0x15, 0x80, 0x3D)
                    : System.Windows.Media.Color.FromRgb(0xDC, 0x26, 0x26));
            StatusText.FontWeight = FontWeights.Bold;
            StatusText.FontSize = 13;
        }

        private static bool Num(TextBox box, string label, out double value)
        {
            value = 0;
            if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !(value >= 0) || double.IsInfinity(value))
            {
                MessageBox.Show(label + " 必须是非负有限数字。", "图纸工具", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private LayoutOptions ReadOptions()
        {
            var options = new LayoutOptions();
            double v;
            if (Num(GapBox, "最小间隙", out v)) options.GapMm = v;
            else return null;
            if (!Num(MoveLimitBox, "最大移动", out v)) return null;
            options.MaxMoveMm = v;
            if (!Num(SheetInsetBox, "纸张留边", out v)) return null;
            options.MarginMm = v;
            options.AutoArrange = AutoLayoutCheck.IsChecked == true;
            if (options.AutoArrange)
            {
                if (!Num(AutoFirstBox, "层首距", out v)) return null;
                options.AutoFirstMm = v;
                if (!Num(AutoSpaceBox, "层间距", out v)) return null;
                options.AutoSpacingMm = v;
                if (!Num(AutoMoveLimitBox, "自动布局上限", out v)) return null;
                options.AutoMaxMoveMm = v;
                if (options.AutoSpacingMm < 1) { MessageBox.Show("层间距须不小于 1 mm。", "图纸工具", MessageBoxButton.OK, MessageBoxImage.Warning); return null; }
                if (options.AutoFirstMm < 1) { MessageBox.Show("层首距须不小于 1 mm。", "图纸工具", MessageBoxButton.OK, MessageBoxImage.Warning); return null; }
            }
            options.FixLineConflicts = LineCheck.IsChecked == true;
            options.IncludeNonLinear = NonLinearCheck.IsChecked == true;
            options.AvoidTables = AvoidTablesCheck.IsChecked == true;
            options.AvoidSymbols = AvoidSymbolsCheck.IsChecked == true;
            options.AvoidNeighborText = AvoidNeighborTextCheck.IsChecked == true;
            return options;
        }

        private PageScopeSpec PageSpecFromUi()
        {
            var spec = new PageScopeSpec();
            var item = PageScopeBox.SelectedItem as ComboBoxItem;
            spec.Scope = item == null ? "当前页" : Convert.ToString(item.Content);
            spec.SheetName = SheetBox.SelectedItem == null ? "" : Convert.ToString(SheetBox.SelectedItem);
            return spec;
        }

        private void PageScope_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SheetBox == null || PageScopeBox == null) return; // XAML 初始化期间控件尚未赋值
            var item = PageScopeBox.SelectedItem as ComboBoxItem;
            bool specified = item != null && Convert.ToString(item.Content) == "指定页";
            SheetBox.IsEnabled = specified;
        }

        private void ScanPages_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_pages == null) { Status("SolidWorks 未连接。"); return; }
                _pageReport = _pages.Scan(PageSpecFromUi());
                var lines = new List<string>();
                foreach (SheetPageInfo s in _pageReport.Sheets)
                {
                    string detail = "";
                    foreach (DetailViewInfo d in s.DetailViews)
                        detail += d.Name + " " + PageRules.ScaleText(d.Scale) + "；";
                    lines.Add(s.Name + " " + F2(s.WidthMm) + "×" + F2(s.HeightMm) +
                              " mm，页比例 " + PageRules.ScaleText(s.SheetScale) +
                              "，视图 " + s.ViewCount + "，局部放大 " + s.DetailViews.Count +
                              (detail.Length == 0 ? "" : "（" + detail.TrimEnd('；') + "）"));
                }
                lines.AddRange(_pageReport.Warnings);
                PageSummaryText.Text = _pageReport.Summary();
                Status(lines.Count == 0 ? "页范围内无图纸页。" : string.Join("  |  ", lines.ToArray()));
            }
            catch (Exception exc) { Status("扫描页范围失败：" + exc.Message); }
        }

        private void ShowPageReport(LayoutReport report)
        {
            _report = report;
            _rows.Clear();
            if (report != null)
                foreach (DimItem item in report.Items) _rows.Add(item);
            RefreshChoices();
            UndoButton.IsEnabled = _undoReport != null;
        }

        private void AnalyzePages_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_pages == null) { Status("SolidWorks 未连接。"); return; }
                LayoutOptions options = ReadOptions();
                if (options == null) return;
                var reports = _pages.Analyze(PageSpecFromUi(), options);
                _pageReports.Clear();
                foreach (LayoutReport r in reports) _pageReports.Add(r);
                PageReportBox.IsEnabled = _pageReports.Count > 0;
                if (_pageReports.Count > 0) PageReportBox.SelectedIndex = 0;
                string summary = "分析页 " + _pageReports.Count;
                foreach (LayoutReport r in _pageReports)
                    summary += "  |  " + r.SheetName + " 比例 " + PageRules.ScaleText(r.SheetScale) +
                               " 视图 " + r.ViewCount + " 尺寸 " + r.DimensionCount +
                               " 避让区 " + r.AvoidZones.Count;
                PageSummaryText.Text = summary;
                Status("页范围分析完成；应用/撤销会自动切换到结果所在页，完成后恢复原活动页。");
            }
            catch (Exception exc)
            {
                Status("分析页范围失败：" + exc.Message);
                MessageBox.Show(exc.Message, "尺寸布局", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void PageReport_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            LayoutReport report = PageReportBox.SelectedItem as LayoutReport;
            if (report != null) ShowPageReport(report);
        }

        private void AutoLayout_Click(object sender, RoutedEventArgs e)
        {
            AutoLayoutCheck.IsChecked = true;
            Analyze_Click(sender, e);
        }

        private void Analyze_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_layout == null) { Status("SolidWorks 未连接。"); return; }
                LayoutOptions options = ReadOptions();
                if (options == null) return;
                _report = _layout.Analyze(options);
                ShowPageReport(_report);
                string auto = _report.AutoLayoutEnabled
                    ? "，国标自动分层：候选 " + _report.AutoCandidateCount + "、移动 " + _report.AutoMovedCount +
                      "、保持 " + _report.AutoKeptCount + "、受限 " + _report.AutoLimitedCount
                    : "";
                Status("分析完成：页比例 " + PageRules.ScaleText(_report.SheetScale) +
                       "，局部放大 " + _report.DetailViewCount +
                       "，视图 " + _report.ViewCount + "，尺寸 " + _report.DimensionCount +
                       "，可优化 " + _report.MovedCount + "，跳过 " + _report.SkippedCount +
                       "，疑似重复标注 " + _report.Items.FindAll(item => item.NeedsReview).Count +
                       "，避让区 " + _report.AvoidZones.Count + auto +
                       "，未读取到投影线的视图 " + _report.MissingGeometryViews + "。");
            }
            catch (Exception exc)
            {
                Status("分析失败：" + exc.Message);
                MessageBox.Show(exc.Message, "尺寸布局", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RefreshChoices()
        {
            int selected = _report == null ? 0 : _report.RequestedCount;
            int locked = _report == null ? 0 : _report.Items.FindAll(x => x.Locked).Count;
            ChoiceSummary.Text = "勾选 " + selected + "  ·  锁定 " + locked;
            bool active = _report != null && !_report.Applied;
            ApplyButton.IsEnabled = active && selected > 0;
            LockButton.IsEnabled = active;
            ToggleAllButton.IsEnabled = active;
            DimGrid.Items.Refresh();
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            DimGrid.Items.Filter = value => OnlyMoves.IsChecked != true || ((DimItem)value).Moved || ((DimItem)value).NeedsReview;
        }

        private void Choice_Click(object sender, RoutedEventArgs e)
        {
            var box = (CheckBox)sender;
            var item = box.DataContext as DimItem;
            if (item == null || !item.CanInclude) return;
            item.Included = box.IsChecked == true;
            RefreshChoices();
        }

        private void ToggleAll_Click(object sender, RoutedEventArgs e)
        {
            if (_report == null || _report.Applied) return;
            bool include = _report.Items.Exists(i => i.CanInclude && !i.Included);
            foreach (var item in _report.Items)
                if (item.CanInclude) item.Included = include;
            RefreshChoices();
        }

        private void Lock_Click(object sender, RoutedEventArgs e)
        {
            var item = DimGrid.SelectedItem as DimItem;
            if (item == null) { Status("请先选择尺寸行。"); return; }
            try
            {
                _layout.SetLocked(_report, item, !item.Locked);
                RefreshChoices();
                Status(item.Name + (item.Locked ? " 已锁定，本页重新分析时保留。" : " 已解锁。"));
            }
            catch (Exception ex) { Status(ex.Message); }
        }

        private void LocateDim_Click(object sender, RoutedEventArgs e)
        {
            var item = DimGrid.SelectedItem as DimItem;
            if (item == null) { Status("请先选择尺寸行。"); return; }
            try
            {
                _layout.Locate(_report, item);
                Status("已选中 " + item.ViewName + " · " + item.Name);
            }
            catch (Exception ex) { Status("定位失败：" + ex.Message); }
        }

        private void LocateIssue_Click(object sender, RoutedEventArgs e)
        {
            var issue = CheckGrid.SelectedItem as CheckIssue;
            if (issue == null) { Status("请先选择检查结果。"); return; }
            try
            {
                _checker.Locate(_checkReport, issue);
                Status("已选中 " + issue.ViewName + " · " + issue.ObjectName);
            }
            catch (Exception ex) { Status("定位失败：" + ex.Message); }
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_layout == null || _report == null) { Status("请先分析选中视图。"); return; }
                int requested = _report.RequestedCount;
                if (requested == 0) { Status("请先勾选要移动的尺寸。"); return; }
                int ok = _pages != null ? _pages.Apply(_report) : _layout.Apply(_report);
                foreach (var item in _report.Items)
                {
                    if (item.Moved && !item.Skipped)
                        item.Reason = item.Locked ? "已锁定，保留原位" : !item.Included ? "未勾选，保留原位" :
                            _report.UndoItems.Contains(item) ? "已应用：" + item.Reason : "未执行";
                    item.Closed = true;
                }
                RefreshChoices();
                _rows.Clear();
                foreach (DimItem item in _report.Items)
                    _rows.Add(item);
                ApplyButton.IsEnabled = false;
                if (_report.UndoItems.Count > 0) _undoReport = _report;
                UndoButton.IsEnabled = _undoReport != null;
                if (_report.UndoItems.Count > ok)
                {
                    StatusBanner("有尺寸未能回退，请先撤销并复核，暂勿保存。", false);
                    return;
                }
                string done = "✓ 已应用 " + ok + " 个尺寸位置，勾选后未成功 " + (requested - ok) +
                    " 个。请确认后点击“保存图纸”。";
                StatusBanner(done, true);
            }
            catch (Exception exc)
            {
                StatusBanner("应用失败：" + exc.Message, false);
            }
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_layout == null || _undoReport == null) return;
                int ok = _pages != null ? _pages.Undo(_undoReport) : _layout.Undo(_undoReport);
                int remaining = _undoReport.UndoItems.Count;
                _report = null;
                _rows.Clear();
                RefreshChoices();
                ApplyButton.IsEnabled = false;
                UndoButton.IsEnabled = remaining > 0;
                if (remaining == 0) _undoReport = null;
                Status("已撤销 " + ok + " 个尺寸位置，待重试 " + remaining + " 个。请重新分析。");
            }
            catch (Exception exc) { Status("撤销失败：" + exc.Message); }
        }

        private void RemoveHidden_Click(object sender, RoutedEventArgs e)
        {
            if (_layout == null || RemoveHiddenCheck.IsChecked != true) return;
            try
            {
                int removed = _layout.RemoveHiddenDimensions(preview =>
                {
                    if (MessageBox.Show(preview, "移除隐藏尺寸", MessageBoxButton.YesNo,
                        MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
                    _report = null;
                    _rows.Clear();
                    RefreshChoices();
                    _checkReport = null;
                    _checkRows.Clear();
                    CheckSummaryText.Text = "请重新检查图纸。";
                    SaveCheckReportButton.IsEnabled = false;
                    ManualReviewBox.Clear();
                    return true;
                });
                Status(removed < 0 ? "已取消，未移除尺寸。" : removed == 0 ? "选中视图没有可移除的隐藏参考尺寸。" :
                    "已移除并核对 " + removed + " 个隐藏参考尺寸，尚未保存。");
            }
            catch (Exception ex)
            {
                Status("清理中止：" + ex.Message);
                MessageBox.Show(ex.Message, "移除隐藏尺寸", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { RemoveHiddenCheck.IsChecked = false; }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_layout == null) { Status("SolidWorks 未连接。"); return; }
                Status(_layout.Save() ? "图纸已保存。" : "图纸保存失败。");
            }
            catch (Exception exc) { Status("保存失败：" + exc.Message); }
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new WinForms.FolderBrowserDialog())
            {
                dialog.Description = "选择 DWG 输出目录";
                if (!string.IsNullOrEmpty(OutputBox.Text))
                    dialog.SelectedPath = OutputBox.Text;
                if (dialog.ShowDialog() == WinForms.DialogResult.OK)
                    OutputBox.Text = dialog.SelectedPath;
            }
        }

        private void BuildMap_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                object profile = DwgMappingBuilder.LoadProfile(ProfileBox.Text);
                string stamp = ToolConfig.Timestamp();
                string map = Path.Combine(ToolConfig.WorkspaceDir, "maps", "map-" + stamp + ".txt");
                string font = Path.Combine(ToolConfig.WorkspaceDir, "fonts", "drawfontmap.fragment-" + stamp + ".txt");
                DwgMappingBuilder.GenerateMapFile(profile, map);
                DwgMappingBuilder.GenerateFontFragment(profile, font);
                AppendLiveLog("映射文件：" + map + "；字体片段：" + font +
                    "；图层数：" + ToolsJson.Array(profile, "layers").Length +
                    "，实体映射数：" + ToolsJson.Array(profile, "entities").Length);
                Status("映射文件已生成。");
            }
            catch (Exception exc)
            {
                Status("生成映射失败：" + exc.Message);
            }
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_exporter == null) { Status("SolidWorks 未连接。"); return; }
                if (_exportRunning) { Status("导出正在进行中，请等待本次完成。"); return; }
                SldWorks.ISldWorks sw = SwDrawingToolsConnect.Instance == null
                    ? null : SwDrawingToolsConnect.Instance.SwApp;
                SldWorks.ModelDoc2 doc = sw == null ? null : sw.ActiveDoc as SldWorks.ModelDoc2;
                if (doc == null) { Status("没有活动的工程图，无法导出。"); return; }
                if (doc.IsOpenedReadOnly())
                {
                    Status("原图只读，已取消导出；未改动任何文件。");
                    return;
                }
                // P0-A：未保存改动必须显式确认；取消时原图哈希与全局设置保持不变。
                if (doc.GetSaveFlag())
                {
                    MessageBoxResult choice = MessageBox.Show(
                        "当前工程图有未保存改动。是否保存后导出 DWG？\n" +
                        "选择“否”或“取消”将保持原图与设置不变。",
                        "DWG 导出", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning,
                        MessageBoxResult.No);
                    if (choice != MessageBoxResult.Yes)
                    {
                        Status("已取消导出：原图未保存，设置未改动。");
                        return;
                    }
                }

                string profile = ProfileBox.Text;
                string output = OutputBox.Text.Trim();
                _exportRunning = true;
                ShowAlert(null, false);
                ExportButton.IsEnabled = false;
                BuildMapButton.IsEnabled = false;
                AppendLiveLog("正在导出 DWG。SolidWorks 自身转换期间可能短暂忙碌，完成后自动显示核验结果。");
                Status("正在导出 DWG：后台执行，界面保持可操作；完成后显示核验结果。");

                // 模态进度窗口：置顶 + 禁用主窗，视觉/交互等效模态；不阻塞 Dispatcher，
                // 保证后台线程与既有 Dispatcher 泵测试（PaneLive）都能正常完成。
                var progressWindow = new ExportProgressWindow();
                LastExportProgressWindow = progressWindow;
                Window owner = Window.GetWindow(this);
                if (owner != null) progressWindow.Owner = owner;
                if (owner != null) owner.IsEnabled = false;
                System.Threading.Thread worker = new System.Threading.Thread(() =>
                {
                    ExportResult result = null;
                    string error = null;
                    Action<string> stage = delegate(string text)
                    {
                        Dispatcher.BeginInvoke(new Action(() => progressWindow.Stage(text)));
                    };
                    try
                    {
                        // 后台 STA 线程解析 COM 实例；优先复用插件连接，避免 ROT 未注册导致失败。
                        var workerSw = ResolveWorkerSw();
                        result = new DwgExportService(workerSw).Export(profile, output, true, "", stage);
                    }
                    catch (Exception exc)
                    {
                        error = exc.Message; // UI 简版；完整堆栈写入 addin.log。
                        ToolConfig.LogError("DWG 导出后台线程失败", exc);
                    }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        progressWindow.Complete(result, error);
                        if (owner != null) owner.IsEnabled = true;
                        ExportFinished(result, error);
                    }));
                });
                worker.IsBackground = true;
                worker.SetApartmentState(System.Threading.ApartmentState.STA);
                _exportThread = worker;
                try
                {
                    progressWindow.Topmost = true;
                    worker.Start();
                    progressWindow.Show();
                }
                catch (Exception ex)
                {
                    progressWindow.Complete(null, ex.Message);
                    if (owner != null) owner.IsEnabled = true;
                    ExportFinished(null, ex.Message);
                }
            }
            catch (Exception exc)
            {
                Status("导出失败：" + exc.Message);
                MessageBox.Show(exc.Message, "DWG 导出", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportFinished(ExportResult result, string error)
        {
            ExportButton.IsEnabled = true;
            BuildMapButton.IsEnabled = true;
            _exportRunning = false;
            _exportThread = null;
            if (result == null)
            {
                string detail = "导出失败：" + error;
                AppendLiveLog(detail);
                Status(detail);
                ShowAlert(detail, true);
                MessageBox.Show(error, "DWG 导出", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string fullLog = WriteExportFullLog(result);
            AppendLiveLog("导出完成：流程 " + (result.Stages == null ? 0 : result.Stages.Count) +
                " 步；导出核验：" + (result.VerificationStatus ?? "未执行") +
                "；输出：" + (string.IsNullOrEmpty(result.OutputPath) ? "无" : Path.GetFileName(result.OutputPath)));
            string statusText = result.Summary + (string.IsNullOrEmpty(fullLog) ? "" : "；完整日志：" + fullLog);
            Status(statusText);
            bool failed = string.Equals(result.VerificationStatus, "Failed", StringComparison.Ordinal) ||
                          result.RecoveryFailed || string.IsNullOrEmpty(result.OutputPath);
            string issues = CollectExportIssues(result);
            if (failed)
            {
                ShowAlert("导出核验未通过；" + (string.IsNullOrEmpty(issues) ? result.VerificationDetail : issues) +
                    (string.IsNullOrEmpty(fullLog) ? "" : "；完整日志：" + fullLog), true);
                StatusBanner("导出核验未通过，请查看告警与完整日志。", false);
                MessageBox.Show("导出核验未通过，DWG 已保留供人工复核。\n" +
                    (string.IsNullOrEmpty(issues) ? result.VerificationDetail : issues),
                    "DWG 导出", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            else if (!string.IsNullOrEmpty(issues))
            {
                ShowAlert(issues + (string.IsNullOrEmpty(fullLog) ? "" : "；完整日志：" + fullLog), false);
                StatusBanner("导出完成（有非阻断提示，请查看告警条）。", false);
            }
            else
            {
                ShowAlert(null, false);
                StatusBanner("导出完成：核验通过。" + (string.IsNullOrEmpty(fullLog) ? "" : " 完整日志：" + fullLog), true);
            }
        }

        private static string WriteExportFullLog(ExportResult result)
        {
            try
            {
                ToolConfig.EnsureDirectories();
                string dir = Path.Combine(ToolConfig.WorkspaceDir, "export");
                Directory.CreateDirectory(dir);
                string name = "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" +
                    Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt";
                string path = Path.Combine(dir, name);
                var all = new List<string>();
                all.Add("status: " + result.VerificationStatus);
                all.Add("summary: " + result.Summary);
                if (result.Stages != null && result.Stages.Count > 0)
                {
                    all.Add("--- 阶段耗时 ---");
                    all.AddRange(result.Stages);
                }
                if (result.Messages != null) all.AddRange(result.Messages);
                File.WriteAllText(path, string.Join(Environment.NewLine, all.ToArray()),
                    new System.Text.UTF8Encoding(false));
                return path;
            }
            catch (Exception) { return ""; }
        }

        private static string After(string line, string prefix)
        {
            return line != null && line.StartsWith(prefix, StringComparison.Ordinal)
                ? line.Substring(prefix.Length).Trim() : null;
        }

        private static string FormatExportResult(ExportResult result)
        {
            var flow = new List<string>();
            var issues = new List<string>();
            string verifyLine = "";
            bool postAdded = false;
            foreach (string line in (result.VerificationDetail ?? "").Split(new char[] { '\r', '\n' }))
            {
                if (line.Trim().StartsWith("VERIFY_OK", StringComparison.Ordinal))
                    verifyLine = line.Trim();
            }

            foreach (string raw in result.Messages ?? new List<string>())
            {
                string m = raw ?? "";
                string v;
                if ((v = After(m, "映射文件：")) != null)
                { flow.Add("映射生成：" + Path.GetFileName(v)); continue; }
                if ((v = After(m, "SolidWorks 运行时映射副本：")) != null)
                { flow.Add("SW 运行时映射：已写入"); continue; }
                if ((v = After(m, "字体映射：")) != null)
                {
                    if (v.Contains("非阻断提示") || v.Contains("未合并") || v.Contains("不可写"))
                        issues.Add("提示：字体映射未合并（Program Files 不可写）；片段已保留");
                    else
                        flow.Add("字体映射：" + (v.Contains("无需修改") ? "无需修改" : "已合并"));
                    continue;
                }
                if ((v = After(m, "SW 图纸比例：")) != null)
                { flow.Add("图纸比例：" + v); continue; }
                if ((v = After(m, "标注分层：")) != null)
                { flow.Add("标注分层：" + v); continue; }
                if ((v = After(m, "输出字体：")) != null)
                { flow.Add("输出字体：" + v); continue; }
                if ((v = After(m, "DWG 已生成：")) != null)
                { flow.Add("DWG 生成：" + Path.GetFileName(v)); continue; }
                if (m.StartsWith("DWG 样式后处理完成：", StringComparison.Ordinal) ||
                    m.StartsWith("公差框校准:", StringComparison.Ordinal))
                {
                    if (!postAdded) { flow.Add("样式后处理：完成"); postAdded = true; }
                    continue;
                }
                if (m.StartsWith("图幅识别:", StringComparison.Ordinal)) continue;
                if ((v = After(m, "DWG 转换器:")) != null)
                { flow.Add("转换器：" + v); continue; }
                if ((v = After(m, "输出:")) != null)
                { flow.Add("后处理输出：" + Path.GetFileName(v)); continue; }
                if (m.StartsWith("导出核验：", StringComparison.Ordinal))
                {
                    flow.Add("导出核验：" + (result.VerificationStatus ?? "未执行") +
                        (string.IsNullOrEmpty(verifyLine) ? "" : "（" + verifyLine + "）"));
                    continue;
                }
                if (m.StartsWith("导出核验失败：", StringComparison.Ordinal) ||
                    m.StartsWith("样式处理失败：", StringComparison.Ordinal) ||
                    m.StartsWith("导出清理或恢复失败：", StringComparison.Ordinal) ||
                    m.StartsWith("导出失败：", StringComparison.Ordinal) ||
                    m.IndexOf("异常", StringComparison.Ordinal) >= 0)
                    issues.Add("异常：" + m);
            }
            if (!flow.Any(x => x.StartsWith("导出核验：", StringComparison.Ordinal)))
                flow.Add("导出核验：" + (result.VerificationStatus ?? "未执行"));

            var lines = new List<string> { "流程" };
            for (int i = 0; i < flow.Count; i++) lines.Add((i + 1).ToString(CultureInfo.InvariantCulture) + ". " + flow[i]);
            if (result.Stages != null && result.Stages.Count > 0)
            {
                lines.Add("");
                lines.Add("阶段耗时：" + string.Join(" · ", result.Stages.ToArray()));
            }
            if (issues.Count > 0)
            {
                lines.Add("");
                lines.Add("异常/提示");
                foreach (string issue in issues) lines.Add("- " + issue);
            }
            return string.Join(Environment.NewLine, lines.ToArray());
        }

        private void Check_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_checker == null) { Status("SolidWorks 未连接。"); return; }
                var options = new CheckOptions {
                    Crossings = CrossingRule.IsChecked == true, Projection = ProjectionRule.IsChecked == true,
                    Spacing = SpacingRule.IsChecked == true, Bounds = BoundsRule.IsChecked == true
                };
                double value;
                if (options.Spacing)
                {
                    if (!Num(SpacingLimit, "间距下限", out value)) return;
                    options.MinLineGapMm = value;
                }
                if (options.Bounds && !Num(InsetLimit, "纸张留边", out options.Inset)) return;
                _checkReport = _checker.Scan(options);
                _checkRows.Clear();
                foreach (CheckIssue issue in _checkReport.Issues)
                    _checkRows.Add(issue);
                string checkScope = "";
                if (_regionReport != null)
                {
                    int excluded = 0, suppressed = 0;
                    foreach (ViewRegion v in _regionReport.Views) if (!v.IncludeInCheck) excluded++;
                    foreach (CheckIssue issue in _checkReport.Issues)
                        foreach (ViewRegion v in _regionReport.Views)
                            if (!v.IncludeInCheck && issue.ViewName == v.Name) { suppressed++; break; }
                    checkScope = "；视图范围：辅助/排除 " + excluded + "，检查汇总暂不计入 " + suppressed + " 条（明细仍保留）";
                }
                CheckSummaryText.Text = "视图 " + _checkReport.ScannedViews +
                    "，标注 " + _checkReport.ScannedAnnotations +
                    "，隐藏或未知 " + _checkReport.HiddenCount + "，识别直线尺寸 " + _checkReport.AxisCount +
                    "，缺投影视图 " + _checkReport.MissingViews +
                    "；实际文字块 " + _checkReport.ActualTextCount + "，估算回退 " + _checkReport.EstimatedTextCount +
                    "；错误 E " + _checkReport.ErrorCount +
                    "，警告 W " + _checkReport.WarningCount +
                    "，提示 I " + _checkReport.InfoCount +
                    "；需人工复核 " + _checkReport.ManualReview.Count + " 类" + checkScope + "。";
                SaveCheckReportButton.IsEnabled = true;
                ManualReviewBox.Text = string.Join(Environment.NewLine,
                    _checkReport.ManualReview.ToArray());
                Status("检查完成：" + _checkReport.Issues.Count + " 条自动检查项。");
            }
            catch (Exception exc)
            {
                Status("检查失败：" + exc.Message);
                MessageBox.Show(exc.Message, "标注检查", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DimGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            LocateDimButton.IsEnabled = DimGrid.SelectedItem is DimItem;
        }

        private void CheckGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            LocateIssueButton.IsEnabled = CheckGrid.SelectedItem is CheckIssue;
        }

        private void RegionScan_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_region == null) { Status("SolidWorks 未连接。"); return; }
                _regionReport = _region.Scan(new RegionOptions());
                _regionCollapsed = false;
                RefreshRegionRows();
                int zones = _regionReport.TableZones.Count + _regionReport.TemplateCellPolygons.Count;
                RegionSummaryText.Text = _regionReport.Summary() + "；已识别表区 " + zones + " 处。";
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("文档：" + _regionReport.Document + "  图纸页：" + _regionReport.SheetName);
                sb.AppendLine("纸张：" + F2(_regionReport.SheetWidth) + " × " + F2(_regionReport.SheetHeight) +
                              " mm；图框：" + _regionReport.FrameFrom + " " + RectText(_regionReport.Frame));
                if (!string.IsNullOrEmpty(_regionReport.FrameNote)) sb.AppendLine("图框说明：" + _regionReport.FrameNote);
                foreach (string warn in _regionReport.Warnings) sb.AppendLine("警告：" + warn);
                foreach (string note in _regionReport.TableNotes) sb.AppendLine("禁入区：" + note);
                sb.AppendLine("---- 越界对象（可逐项定位）----");
                foreach (ViewRegion v in _regionReport.Views)
                {
                    if (v.OutsideCount == 0) continue;
                    sb.AppendLine(v.Name + " [" + v.Classification + "] " + v.OutsideCount + " 项：" +
                                  string.Join(", ", v.OutsideObjects.ToArray()));
                }
                RegionDetailBox.Text = sb.ToString();
                Status("视图范围识别完成：" + _regionReport.Summary());
            }
            catch (Exception exc)
            {
                Status("视图范围识别失败：" + exc.Message);
                MessageBox.Show(exc.Message, "视图范围", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string F2(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string RectText(RegionRect r)
        {
            return r == null || !r.Valid ? "不可读" :
                "(" + F2(r.Left) + "," + F2(r.Bottom) + ")-(" + F2(r.Right) + "," + F2(r.Top) + ")";
        }

        private void RefreshRegionRows()
        {
            _regionRows.Clear();
            if (_regionReport == null) return;
            foreach (ViewRegion v in _regionReport.Views)
                if (!_regionCollapsed || !v.IsAuxiliary) _regionRows.Add(v);
            bool has = _regionRows.Count > 0;
            RegionLocateButton.IsEnabled = has;
            RegionAuxButton.IsEnabled = has;
            RegionCollapseButton.IsEnabled = _regionReport != null;
            RegionAllButton.IsEnabled = _regionReport != null;
            RegionReportButton.IsEnabled = _regionReport != null;
            RegionCollapseButton.Content = _regionCollapsed ? "展开辅助明细" : "收起辅助明细";
        }

        private ViewRegion SelectedRegion()
        {
            return RegionGrid.SelectedItem as ViewRegion;
        }

        private void RegionGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ViewRegion v = SelectedRegion();
            if (v == null || _regionReport == null) return;
            RegionDetailBox.Text = "视图：" + v.Name + "\n分类：" + v.Classification + "\n依据：" + v.Basis +
                "\n主体：" + RectText(v.Body) + "\n标注：" + RectText(v.Markups) +
                "\n尺寸：" + v.DimensionCount + "，越界：" + v.OutsideCount + "（D07 " + v.D07Count + "）" +
                "\n越界对象：" + (v.OutsideObjects.Count == 0 ? "无" : string.Join(", ", v.OutsideObjects.ToArray())) +
                "\n参与检查：" + (v.IncludeInCheck ? "是" : "否") + "，辅助视图：" + (v.IsAuxiliary ? "是" : "否");
        }

        private void RegionLocate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ViewRegion v = SelectedRegion();
                if (v == null) { Status("请先选择视图。"); return; }
                if (_checker == null || _checkReport == null) { Status("请先用当前图纸页执行检查，再定位视图。"); return; }
                if (_checkReport.SheetName != DimLayoutService.CurrentSheet(_checkReport.Source))
                { Status("请回到原图纸页再定位。"); return; }
                if (DocSelectView(v.Name)) Status("已定位视图：" + v.Name);
                else Status("未能选中视图：" + v.Name);
            }
            catch (Exception exc) { Status("定位视图失败：" + exc.Message); }
        }

        private bool DocSelectView(string name)
        {
            SldWorks.ISldWorks sw = SwDrawingToolsConnect.Instance == null ? null : SwDrawingToolsConnect.Instance.SwApp;
            SldWorks.ModelDoc2 doc = sw == null ? null : sw.ActiveDoc as SldWorks.ModelDoc2;
            if (doc == null) return false;
            doc.ClearSelection2(true);
            return doc.Extension.SelectByID2(name, "DRAWINGVIEW", 0, 0, 0, false, 0, null, 0);
        }

        private void RegionAux_Click(object sender, RoutedEventArgs e)
        {
            ViewRegion v = SelectedRegion();
            if (v == null) return;
            RegionAuxLogic(v);
            RefreshRegionRows();
            RegionGrid_SelectionChanged(sender, null);
            Status((v.IsAuxiliary ? "已标记辅助视图：" : "已取消辅助标记：") + v.Name +
                   "；只影响检查汇总，导出范围不变。");
        }

        private static void RegionAuxLogic(ViewRegion v)
        {
            RegionSelection.ToggleAuxiliary(v);
        }

        private void RegionCollapse_Click(object sender, RoutedEventArgs e)
        {
            _regionCollapsed = !_regionCollapsed;
            RefreshRegionRows();
            Status(_regionCollapsed ? "已收起辅助视图明细，可点击“展开辅助明细”恢复。" : "已展开全部视图明细。");
        }

        private void RegionAll_Click(object sender, RoutedEventArgs e)
        {
            if (_regionReport == null) return;
            RegionSelection.SelectAll(_regionReport);
            _regionCollapsed = false;
            RefreshRegionRows();
            Status("已恢复全部 " + _regionReport.Views.Count + " 个视图参与检查。");
        }

        private void RegionReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_regionReport == null) { Status("请先识别视图范围。"); return; }
                ToolConfig.EnsureDirectories();
                string dir = Path.Combine(ToolConfig.WorkspaceDir, "regions");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "region-" + ToolConfig.Timestamp() + ".txt");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("视图范围报告（P1-A：只读识别，不改变图纸与导出）");
                sb.AppendLine("文档：" + _regionReport.Document + "  图纸页：" + _regionReport.SheetName);
                sb.AppendLine(_regionReport.Summary());
                sb.AppendLine("图框：" + _regionReport.FrameFrom + " " + RectText(_regionReport.Frame) + " " + _regionReport.FrameNote);
                foreach (string w in _regionReport.Warnings) sb.AppendLine("警告：" + w);
                foreach (string n in _regionReport.TableNotes) sb.AppendLine("禁入区：" + n);
                foreach (ViewRegion v in _regionReport.Views)
                {
                    sb.AppendLine("[" + v.Classification + "] " + v.Name + " 尺寸=" + v.DimensionCount +
                                  " 越界=" + v.OutsideCount + " D07=" + v.D07Count +
                                  " 参与检查=" + v.IncludeInCheck + " 辅助=" + v.IsAuxiliary);
                    sb.AppendLine("  依据：" + v.Basis);
                    sb.AppendLine("  主体：" + RectText(v.Body) + " 标注：" + RectText(v.Markups));
                    if (v.OutsideObjects.Count > 0)
                        sb.AppendLine("  越界对象：" + string.Join(", ", v.OutsideObjects.ToArray()));
                }
                File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8);
                Status("视图范围报告已导出：" + path);
            }
            catch (Exception exc) { Status("导出范围报告失败：" + exc.Message); }
        }

        private static List<string> BatchLines(string text)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;
            foreach (string line in text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string value = line.Trim().Trim('"');
                if (value.Length > 0) lines.Add(value);
            }
            return lines;
        }

        private void BatchAdd_Click(object sender, RoutedEventArgs e)
        {
            using (var dialog = new WinForms.OpenFileDialog())
            {
                dialog.Multiselect = true;
                dialog.Filter = "SolidWorks 工程图 (*.slddrw)|*.slddrw|所有文件 (*.*)|*.*";
                dialog.Title = "选择要批量导出的工程图";
                if (dialog.ShowDialog() != WinForms.DialogResult.OK) return;
                var lines = BatchLines(BatchFilesBox.Text);
                foreach (string file in dialog.FileNames)
                    if (!lines.Contains(file, StringComparer.OrdinalIgnoreCase)) lines.Add(file);
                BatchFilesBox.Text = string.Join(Environment.NewLine, lines.ToArray());
                Status("已加入 " + dialog.FileNames.Length + " 个文件；同名输出会自动追加序号。");
            }
        }

        private void BatchClear_Click(object sender, RoutedEventArgs e)
        {
            if (_batchRunning) return;
            BatchFilesBox.Clear();
            BatchDetailsBox.Clear();
            BatchDetailsSection.IsExpanded = false;
            _batchItems.Clear();
            BatchGrid.Items.Refresh();
            BatchSummaryText.Text = "尚未批处理。";
            _batchReport = null;
            BatchReportButton.IsEnabled = false;
        }

        private void SetBatchRunning(bool running)
        {
            _batchRunning = running;
            LayoutTab.IsEnabled = !running;
            CheckTab.IsEnabled = !running;
            SingleExportTab.IsEnabled = !running;
            MappingSection.IsEnabled = !running;
            if (_mappingWindow != null) _mappingWindow.IsEnabled = !running;
            OutputBox.IsReadOnly = running;
            BrowseButton.IsEnabled = !running;
            BatchFilesBox.IsReadOnly = running;
            BatchRetryBox.IsReadOnly = running;
            BatchSaveDirtyCheck.IsEnabled = !running;
            BatchStopOnErrorCheck.IsEnabled = !running;
            BatchStartButton.IsEnabled = !running;
            BatchAddButton.IsEnabled = !running;
            BatchClearButton.IsEnabled = !running;
            BatchCancelButton.IsEnabled = running;
        }

        private void BatchRunFinished(BatchReport report, string reportPath, string error)
        {
            SetBatchRunning(false);
            BatchGrid.Items.Refresh();
            if (report != null)
            {
                _batchReport = report;
                BatchSummaryText.Text = report.Summary();
                BatchReportButton.IsEnabled = true;
                BatchDetailsBox.Text = report.ToText();
                Status((string.IsNullOrEmpty(error) ? "" : error + " ") + report.Summary() +
                       "；报告：" + reportPath);
                string batchIssues = report.FailedCount > 0 || report.PartialCount > 0
                    ? "批量：" + report.Summary() + (string.IsNullOrEmpty(reportPath) ? "" : "；报告：" + reportPath)
                    : (!string.IsNullOrEmpty(error) ? "批量：" + error : null);
                ShowAlert(batchIssues, report.FailedCount > 0 || !string.IsNullOrEmpty(error));
            }
            else
            {
                BatchSummaryText.Text = "批处理失败：" + error;
                Status("批处理失败：" + error);
                ShowAlert("批处理失败：" + error, true);
            }
        }

        private void BatchStart_Click(object sender, RoutedEventArgs e)
        {
            if (_batchRunning) return;
            List<string> lines = BatchLines(BatchFilesBox.Text);
            var sources = BatchRules.Normalize(lines, OutputBox.Text.Trim());
            if (sources.Count == 0) { Status("请先添加至少一个 .slddrw 文件。"); return; }
            int retries;
            if (!int.TryParse(BatchRetryBox.Text.Trim(), out retries) || retries < 0 || retries > 5)
            { Status("重试次数必须是 0–5 的整数。"); return; }
            if (!File.Exists(ProfileBox.Text)) { Status("样式配置不存在：" + ProfileBox.Text); return; }

            _batchItems.Clear();
            foreach (BatchSource source in sources) _batchItems.Add(BatchRules.Pending(source));
            BatchGrid.Items.Refresh();
            _batchCancel = new BatchCancel();
            _batchReport = null;
            BatchDetailsBox.Clear();
            BatchDetailsSection.IsExpanded = false;
            SetBatchRunning(true);
            BatchReportButton.IsEnabled = false;
            BatchSummaryText.Text = "批处理中：0/" + sources.Count + "，可随时取消（当前图纸结束后生效）。";

            string profile = ProfileBox.Text;
            string folder = OutputBox.Text.Trim();
            var options = new BatchOptions {
                MaxRetries = retries,
                SaveDirty = BatchSaveDirtyCheck.IsChecked == true,
                StopOnError = BatchStopOnErrorCheck.IsChecked == true
            };
            BatchCancel token = _batchCancel;
            System.Threading.Thread worker = new System.Threading.Thread(() =>
            {
                BatchReport report = null;
                string reportPath = "";
                string error = "";
                Action<BatchItemResult> progress = item =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        BatchGrid.Items.Refresh();
                        BatchSummaryText.Text = "批处理中：" + item.Status + " · " +
                            (string.IsNullOrEmpty(item.SourcePath) ? "" : System.IO.Path.GetFileName(item.SourcePath));
                    }));
                };
                try
                {
                    var sw = ResolveWorkerSw();
                    var service = new BatchExportService(sw);
                    report = service.Run(_batchItems, profile, folder, options, token, progress);
                    reportPath = BatchRules.WriteReport(report, ToolConfig.WorkspaceDir);
                }
                catch (Exception exc)
                {
                    error = exc.Message; // UI 简版；完整堆栈写入 addin.log。
                    ToolConfig.LogError("批量导出后台线程失败", exc);
                }
                Dispatcher.BeginInvoke(new Action(() => BatchRunFinished(report, reportPath, error)));
            });
            worker.IsBackground = true;
            worker.SetApartmentState(System.Threading.ApartmentState.STA);
            _batchThread = worker;
            try { worker.Start(); }
            catch (Exception ex) { BatchRunFinished(null, "", ex.Message); }
        }

        private void BatchCancel_Click(object sender, RoutedEventArgs e)
        {
            if (_batchCancel == null || !_batchRunning) return;
            _batchCancel.Cancel();
            BatchCancelButton.IsEnabled = false;
            Status("已请求取消；当前图纸导出结束后生效，已完成结果保留。");
        }

        private void BatchReport_Click(object sender, RoutedEventArgs e)
        {
            if (_batchReport == null) { Status("请先完成批处理。"); return; }
            try
            {
                string path = BatchRules.WriteReport(_batchReport, ToolConfig.WorkspaceDir);
                Status("批处理报告已导出：" + path);
            }
            catch (Exception exc) { Status("导出批处理报告失败：" + exc.Message); }
        }

        private void SaveCheckReport_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_checkReport == null) { Status("请先执行检查。"); return; }
                string path = _checker.SaveReport(_checkReport);
                Status("检查报告已导出：" + path);
                MessageBox.Show("检查报告已保存到：" + path, "标注检查",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception exc)
            {
                Status("导出检查报告失败：" + exc.Message);
            }
        }
    }
}
