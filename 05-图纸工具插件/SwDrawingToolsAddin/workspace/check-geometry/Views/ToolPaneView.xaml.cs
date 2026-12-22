using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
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
        private CheckReport _checkReport;
        private readonly ObservableCollection<CheckIssue> _checkRows = new ObservableCollection<CheckIssue>();

        private DwgMappingWindow _mappingWindow;

        public ToolPaneView()
        {
            InitializeComponent();
            DimGrid.ItemsSource = _rows;
            CheckGrid.ItemsSource = _checkRows;
            RefreshChoices();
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

        private void Status(string text)
        {
            StatusText.Text = text;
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
            options.FixLineConflicts = LineCheck.IsChecked == true;
            options.IncludeNonLinear = NonLinearCheck.IsChecked == true;
            return options;
        }

        private void Analyze_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_layout == null) { Status("SolidWorks 未连接。"); return; }
                LayoutOptions options = ReadOptions();
                if (options == null) return;
                _report = _layout.Analyze(options);
                _rows.Clear();
                foreach (DimItem item in _report.Items)
                    _rows.Add(item);
                RefreshChoices();
                UndoButton.IsEnabled = _undoReport != null;
                Status("分析完成：视图 " + _report.ViewCount + "，尺寸 " + _report.DimensionCount +
                       "，可优化 " + _report.MovedCount + "，跳过 " + _report.SkippedCount +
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
            DimGrid.Items.Filter = value => OnlyMoves.IsChecked != true || ((DimItem)value).Moved;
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
                int ok = _layout.Apply(_report);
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
                    Status("有尺寸未能回退，请先撤销并复核，暂勿保存。");
                    return;
                }
                Status("已应用 " + ok + " 个尺寸位置，勾选后未成功 " + (requested - ok) + " 个；请确认后点击“保存图纸”。");
            }
            catch (Exception exc)
            {
                Status("应用失败：" + exc.Message);
            }
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_layout == null || _undoReport == null) return;
                int ok = _layout.Undo(_undoReport);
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
                ResultBox.Text = "映射文件：" + map + Environment.NewLine +
                                 "字体片段：" + font + Environment.NewLine +
                                 "图层数：" + ToolsJson.Array(profile, "layers").Length +
                                 "，实体映射数：" + ToolsJson.Array(profile, "entities").Length;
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
                ExportResult result = _exporter.Export(ProfileBox.Text, OutputBox.Text.Trim());
                ResultBox.Text = string.Join(Environment.NewLine, result.Messages.ToArray());
                Status(result.Summary);
            }
            catch (Exception exc)
            {
                Status("导出失败：" + exc.Message);
                MessageBox.Show(exc.Message, "DWG 导出", MessageBoxButton.OK, MessageBoxImage.Error);
            }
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
                CheckSummaryText.Text = "视图 " + _checkReport.ScannedViews +
                    "，标注 " + _checkReport.ScannedAnnotations +
                    "，隐藏或未知 " + _checkReport.HiddenCount + "，识别直线尺寸 " + _checkReport.AxisCount +
                    "，缺投影视图 " + _checkReport.MissingViews + "；错误 E " + _checkReport.ErrorCount +
                    "，警告 W " + _checkReport.WarningCount +
                    "，提示 I " + _checkReport.InfoCount +
                    "；需人工复核 " + _checkReport.ManualReview.Count + " 类。";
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
