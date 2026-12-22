using System;
using System.Threading;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>
    /// UI 冒烟：在 STA 线程创建 TaskPane 的 WPF 视图，验证控件和未连接 SolidWorks 时的降级提示。
    /// </summary>
    public static class PaneSmoke
    {
        private static Exception _error;
        private static int _code;

        public static int Main(string[] args)
        {
            var thread = new Thread(() => Run(args.Length == 0 ? null : args[0]));
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (_error != null)
            {
                Console.Error.WriteLine(_error.ToString());
                return 1;
            }
            Console.WriteLine("PaneSmoke OK");
            return _code;
        }

        private static void Run(string previewFolder)
        {
            try
            {
                var view = new ToolPaneView();

                Check(Find<TextBlock>(view, "HeaderText") != null, "缺少标题控件 HeaderText。");
                Check(Find<TextBox>(view, "GapBox") != null, "缺少最小间隙输入框 GapBox。");
                var cleanup = Find<CheckBox>(view, "RemoveHiddenCheck");
                var remove = Find<Button>(view, "RemoveHiddenButton");
                Check(cleanup.IsChecked == false && !remove.IsEnabled, "隐藏尺寸清理应默认关闭");
                cleanup.IsChecked = true;
                Check(remove.IsEnabled, "勾选后应允许预览");
                cleanup.IsChecked = false;
                Check(!remove.IsEnabled, "关闭开关后应禁用移除");
                Check(Find<TextBox>(view, "SheetInsetBox").Text == "5", "纸张留边默认值错误");
                Check(Find<TextBox>(view, "MoveLimitBox").Text == "15", "最大移动默认值错误");
                Check(Find<CheckBox>(view, "LineCheck").IsChecked == true, "视图分析和自动布局应默认检查压线");
                Check(Find<CheckBox>(view, "AutoLayoutCheck").IsChecked == true, "选中视图分析应默认预览视图容量分层");
                Check(Find<TextBox>(view, "MarginBox") == null, "边距输入框应已移除。");
                Check(Find<TextBox>(view, "RowGapBox") == null, "行距输入框应已移除。");
                Check(Find<TextBox>(view, "PerRowBox") == null, "每行数量输入框应已移除。");
                Check(Find<CheckBox>(view, "NonLinearCheck") != null, "缺少非线性尺寸复选框。");
                Check(Find<CheckBox>(view, "AvoidNeighborTextCheck").IsChecked == true, "邻视图标注避让应默认开启。");
                Check(Find<CheckBox>(view, "AvoidTablesCheck").IsChecked == false &&
                      Find<CheckBox>(view, "AvoidSymbolsCheck").IsChecked == false,
                    "表区与符号边界未确认，避让应默认关闭。");
                Check(Find<ComboBox>(view, "PageScopeBox") != null && Find<ComboBox>(view, "SheetBox") != null,
                    "缺少页范围选择控件。");
                Check(!Find<ComboBox>(view, "SheetBox").IsEnabled, "指定页列表默认应禁用。");
                Check(Find<Button>(view, "ScanPagesButton") != null && Find<Button>(view, "AnalyzePagesButton") != null,
                    "缺少页扫描/页分析按钮。");
                Check(Find<TextBlock>(view, "PageSummaryText") != null && Find<ComboBox>(view, "PageReportBox") != null,
                    "缺少页汇总或页结果选择控件。");
                Check(Find<Button>(view, "AnalyzeButton") != null, "缺少分析按钮。");
                Check(Find<Button>(view, "ApplyButton") != null, "缺少应用按钮。");
                Check(Find<Button>(view, "UndoButton") != null, "缺少撤销按钮。");
                Check(Find<Button>(view, "SaveButton") != null, "缺少保存按钮。");
                Check(Find<Button>(view, "LocateDimButton") != null && Find<Button>(view, "LocateIssueButton") != null, "缺少定位按钮");
                Check(!Find<Button>(view, "LockButton").IsEnabled && !Find<Button>(view, "ToggleAllButton").IsEnabled, "空结果不应启用选择");
                Check(Find<DataGrid>(view, "DimGrid") != null, "缺少尺寸列表 DimGrid。");
                Check(Find<TextBox>(view, "ProfileBox") != null, "缺少样式配置输入框。");
                Check(Find<TextBox>(view, "OutputBox") != null, "缺少输出目录输入框。");
                Check(Find<Button>(view, "BuildMapButton") != null, "缺少生成映射按钮。");
                Check(Find<Button>(view, "ExportButton") != null, "缺少一键导出按钮。");
                Check(Find<Button>(view, "MapSettingsButton") != null, "缺少映射设置弹窗入口按钮。");
                var logButton = Find<Button>(view, "OpenLogFolderButton");
                Check(logButton != null && logButton.Content.ToString() == "打开日志文件夹", "缺少打开日志文件夹按钮。");
                Check(typeof(ToolPaneView).GetMethod("OpenLogFolder_Click",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) != null,
                    "打开日志文件夹按钮缺少点击处理。");
                Check(Find<DataGrid>(view, "LayerGrid") == null, "映射编辑控件应迁移到独立窗口，不应留在任务窗格。");
                Check(Find<TextBox>(view, "ResultBox") == null, "导出页执行结果文本框应已移除。");
                Check(Find<TextBox>(view, "LiveLogBox") != null, "缺少底部实时日志框。");
                var alertBar = Find<Border>(view, "AlertBar");
                var alertText = Find<TextBlock>(view, "AlertText");
                Check(alertBar != null && alertText != null, "缺少异常告警条 AlertBar/AlertText。");
                Check(alertBar.Visibility == Visibility.Collapsed, "无异常时告警条应折叠。");
                Check(typeof(ToolPaneView).GetMethod("ShowAlert",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic) != null,
                    "缺少告警条显示方法 ShowAlert。");
                var collectIssues = typeof(ToolPaneView).GetMethod("CollectExportIssues",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                Check(collectIssues != null, "缺少导出异常信号抽取方法 CollectExportIssues。");
                var failedResult = new ExportResult { VerificationStatus = "Failed", VerificationDetail = "内框层 缺层" };
                string issueText = (string)collectIssues.Invoke(null, new object[] { failedResult });
                Check(!string.IsNullOrEmpty(issueText) && issueText.Contains("缺层"),
                    "核验失败信号应在 UI 告警中可见；实际：" + issueText);
                string cleanIssue = (string)collectIssues.Invoke(null, new object[] {
                    new ExportResult { VerificationStatus = "Passed", VerificationDetail = "VERIFY_OK entities=3098" } });
                Check(string.IsNullOrEmpty(cleanIssue), "核验通过且无异常时不应产生告警；实际：" + cleanIssue);
                var showAlert = typeof(ToolPaneView).GetMethod("ShowAlert",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                showAlert.Invoke(view, new object[] { "核验失败：内框层 缺层", true });
                Check(alertBar.Visibility == Visibility.Visible &&
                      alertText.Text.Contains("异常") && alertText.Text.Contains("缺层"),
                    "异常信号必须让告警条可见并含错误摘要；实际：" + alertText.Text);
                if (previewFolder != null)
                {
                    Directory.CreateDirectory(previewFolder);
                    var bitmap = new RenderTargetBitmap(420, 140, 96, 96, PixelFormats.Pbgra32);
                    view.Measure(new Size(420, 140));
                    view.Arrange(new Rect(0, 0, 420, 140));
                    view.UpdateLayout();
                    bitmap.Render(alertBar);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var file = File.Create(Path.Combine(previewFolder, "alert-visible.png")))
                        encoder.Save(file);
                }
                showAlert.Invoke(view, new object[] { null, false });
                Check(alertBar.Visibility == Visibility.Collapsed, "清除后告警条应重新折叠。");

                var mapping = new DwgMappingWindow(ToolConfig.ProfilePath, null);
                Check(FindWindow<ComboBox>(mapping, "DwgVersionCombo") != null, "弹窗缺少 DWG 版本选择框。");
                Check(FindWindow<ComboBox>(mapping, "FontModeCombo") != null, "弹窗缺少字体模式选择框。");
                Check(FindWindow<ComboBox>(mapping, "LineStyleModeCombo") != null, "弹窗缺少线型模式选择框。");
                Check(FindWindow<ComboBox>(mapping, "OutputFontCombo") != null, "弹窗缺少输出字体选择框。");
                Check(FindWindow<CheckBox>(mapping, "UseMappingCheck") != null, "弹窗缺少使用映射复选框。");
                Check(FindWindow<CheckBox>(mapping, "NoScaleCheck") != null, "弹窗缺少出图比例复选框。");
                Check(FindWindow<TextBlock>(mapping, "MapApplyStatus") != null, "弹窗缺少映射生效状态文本。");
                Check(FindWindow<Button>(mapping, "ApplyMapButton") != null, "弹窗缺少立即应用按钮。");
                Check(FindWindow<Button>(mapping, "ReloadMapButton") != null, "弹窗缺少重新载入按钮。");
                Check(FindWindow<Button>(mapping, "ResetMapButton") != null, "弹窗缺少恢复默认按钮。");
                Check(FindWindow<Button>(mapping, "CloseButton") != null, "弹窗缺少关闭按钮。");
                Check(FindWindow<DataGrid>(mapping, "LayerGrid") != null, "弹窗缺少图层映射列表。");
                Check(FindWindow<DataGridComboBoxColumn>(mapping, "LayerLineWeightColumn") != null, "弹窗缺少图层线宽选择列。");
                Check(FindWindow<DataGridComboBoxColumn>(mapping, "LayerTextColorColumn") != null, "弹窗缺少图层文本颜色列。");
                Check(FindWindow<DataGridTextColumn>(mapping, "LayerTextFontColumn") != null, "弹窗缺少图层文本字体列。");
                Check(FindWindow<DataGridTextColumn>(mapping, "LayerTextBigFontColumn") != null, "弹窗缺少图层大字体列。");
                Check(FindWindow<DataGridTextColumn>(mapping, "LayerTextHeightColumn") != null, "弹窗缺少图层文本字高列。");
                Check(FindWindow<DataGridTextColumn>(mapping, "LayerTextWidthColumn") != null, "弹窗缺少图层文本宽度因子列。");
                Check(FindWindow<DataGridTextColumn>(mapping, "LayerTextObliqueColumn") != null, "弹窗缺少图层文本倾斜角列。");
                Check(FindWindow<DataGrid>(mapping, "FontGrid") != null, "弹窗缺少字体映射列表。");
                Check(FindWindow<DataGrid>(mapping, "EntityGrid") != null, "弹窗缺少实体图层映射列表。");
                Check(FindWindow<CheckBox>(mapping, "PostEnabledCheck") != null, "弹窗缺少样式后处理开关。");
                Check(FindWindow<ComboBox>(mapping, "CadFontCombo") != null, "弹窗缺少 CAD 字体文件选择框。");
                Check(FindWindow<ComboBox>(mapping, "TextFontKindCombo") != null, "弹窗缺少字体类型选择框。");
                Check(FindWindow<ComboBox>(mapping, "ShxFontCombo") != null, "弹窗缺少 SHX 字形选择框。");
                Check(FindWindow<ComboBox>(mapping, "ShxBigFontCombo") != null, "弹窗缺少 SHX 大字体选择框。");
                Check(FindWindow<StackPanel>(mapping, "TtfPanel") != null, "弹窗缺少 TrueType 字体面板。");
                Check(FindWindow<StackPanel>(mapping, "ShxPanel") != null, "弹窗缺少 SHX 字形面板。");
                Check(FindWindow<TextBlock>(mapping, "ShxDirsText") != null, "弹窗缺少字形来源提示。");
                Check(FindWindow<Button>(mapping, "RefreshShxButton") != null, "弹窗缺少重新扫描字形按钮。");
                Check(FindWindow<ComboBox>(mapping, "DimDecimalsCombo") != null, "弹窗缺少标注小数位选择框。");
                Check(FindWindow<ComboBox>(mapping, "DimZeroCombo") != null, "弹窗缺少标注末尾零选择框。");
                Check(FindWindow<ComboBox>(mapping, "DimColorModeCombo") != null, "弹窗缺少标注颜色模式选择框。");
                Check(FindWindow<ComboBox>(mapping, "DimColorCombo") != null, "弹窗缺少标注 ACI 颜色选择框。");
                Check(FindWindow<ComboBox>(mapping, "DimTextStyleCombo") != null, "弹窗缺少标注文字样式选择框。");
                Check(FindWindow<TextBox>(mapping, "DefaultDimStyleBox") != null, "弹窗缺少默认标注样式编辑框。");
                Check(FindWindow<TextBox>(mapping, "DefaultTextStyleBox") != null, "弹窗缺少默认文字样式编辑框。");
                Check(FindWindow<TextBox>(mapping, "NormalizeDimStylesBox") != null, "弹窗缺少归一化标注样式名单编辑框。");
                Check(FindWindow<CheckBox>(mapping, "NormalizeDefaultsCheck") != null, "弹窗缺少默认样式归一化开关。");
                Check(FindWindow<CheckBox>(mapping, "SyncStandardTextCheck") != null, "弹窗缺少 STANDARD 字体同步开关。");
                Check(FindWindow<CheckBox>(mapping, "RegroupCheck") != null, "弹窗缺少几何归层开关。");
                Check(FindWindow<CheckBox>(mapping, "EntityLwCheck") != null, "弹窗缺少实体线宽随层开关。");
                mapping.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Check(FindWindow<TextBlock>(mapping, "MapApplyStatus").Text != "尚未调整。",
                    "弹窗载入事件应读取配置并更新状态。");
                Check(FindWindow<TextBox>(mapping, "DefaultDimStyleBox").Text == "auto" &&
                      FindWindow<TextBox>(mapping, "DefaultTextStyleBox").Text == "SLDTEXTSTYLE0" &&
                      FindWindow<TextBox>(mapping, "NormalizeDimStylesBox").Text == "Standard,ISO-25" &&
                      FindWindow<ComboBox>(mapping, "DimTextStyleCombo").Text == "SLDTEXTSTYLE0" &&
                      FindWindow<CheckBox>(mapping, "NormalizeDefaultsCheck").IsChecked == true &&
                      FindWindow<CheckBox>(mapping, "SyncStandardTextCheck").IsChecked == true,
                    "默认标注/文字样式控件未载入默认值。");
                ComboBox shxFont = FindWindow<ComboBox>(mapping, "ShxFontCombo");
                bool hasDefaultShx = false;
                foreach (object item in shxFont.Items)
                    if (string.Equals(Convert.ToString(item), "gbenor.shx", StringComparison.OrdinalIgnoreCase))
                        hasDefaultShx = true;
                Check(hasDefaultShx, "SHX 字形下拉应包含默认 gbenor.shx。");
                Check(Find<Button>(view, "CheckButton") != null, "缺少检查按钮。");
                Check(Find<Button>(view, "SaveCheckReportButton") != null, "缺少导出检查报告按钮。");
                Check(Find<TextBlock>(view, "CheckSummaryText") != null, "缺少检查汇总文本。");
                Check(Find<DataGrid>(view, "CheckGrid") != null, "缺少检查结果列表 CheckGrid。");
                Check(Find<TextBox>(view, "ManualReviewBox") != null, "缺少人工复核清单 ManualReviewBox。");
                Check(Find<DataGrid>(view, "RegionGrid") != null, "缺少视图范围列表 RegionGrid。");
                Check(Find<Button>(view, "RegionScanButton") != null, "缺少识别视图范围按钮。");
                Check(!Find<Button>(view, "RegionAuxButton").IsEnabled &&
                      !Find<Button>(view, "RegionReportButton").IsEnabled &&
                      !Find<Button>(view, "RegionCollapseButton").IsEnabled,
                    "未识别前视图范围操作应禁用。");

                TextBlock status = Find<TextBlock>(view, "StatusText");
                Check(status != null, "缺少状态栏 StatusText。");

                view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Check(status.Text.IndexOf("SolidWorks 未连接", StringComparison.Ordinal) >= 0,
                    "未连接 SolidWorks 时应显示降级提示；实际：" + status.Text);

                VerifyLayout(view, previewFolder);
                _code = 0;
            }
            catch (Exception exc)
            {
                _error = exc;
                _code = 1;
            }
        }

        private static void VerifyLayout(ToolPaneView view, string previewFolder)
        {
            var tabs = Find<TabControl>(view, "ToolTabs");
            var modes = Find<TabControl>(view, "ExportModeTabs");
            Check(!Find<Button>(view,"LocateIssueButton").IsEnabled &&
                !Find<Button>(view,"SaveCheckReportButton").IsEnabled,
                "检查结果为空时应禁用定位和导出");
            var size = new Size(265, 630);
            if (previewFolder != null) Directory.CreateDirectory(previewFolder);
            for (int page = 0; page < 4; page++)
            {
                tabs.SelectedIndex = page == 0 ? 0 : (page == 3 ? 2 : 1);
                if (page == 1 || page == 2) modes.SelectedIndex = page - 1;
                view.Measure(size);
                view.Arrange(new Rect(size));
                view.UpdateLayout();
                string[] names = page == 0 ? new[] {"AnalyzeButton","ApplyButton","UndoButton","SaveButton"} :
                    page == 1 ? new[] {"ExportButton","BuildMapButton","BrowseButton"} :
                    page == 2 ? new[] {"BatchStartButton","BatchCancelButton","BatchAddButton"} :
                    new[] {"CheckButton","LocateIssueButton","SaveCheckReportButton"};
                foreach (string name in names)
                {
                    var control = Find<Button>(view,name);
                    Rect bounds = control.TransformToAncestor(view).TransformBounds(new Rect(control.RenderSize));
                    Check(bounds.Left >= 0 && bounds.Right <= size.Width + .5 && bounds.Bottom <= size.Height,
                        "窄窗格操作超出可视范围：" + name + " " + bounds);
                }
                if (previewFolder != null)
                {
                    var bitmap = new RenderTargetBitmap(265,630,96,96,PixelFormats.Pbgra32);
                    bitmap.Render(view);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var file = File.Create(Path.Combine(previewFolder,"pane-"+page+".png"))) encoder.Save(file);
                }
                if (page == 2)
                {
                    var toggle = typeof(ToolPaneView).GetMethod("SetBatchRunning",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    toggle.Invoke(view,new object[] {true});
                    Check(!Find<TabItem>(view,"LayoutTab").IsEnabled &&
                        !Find<TabItem>(view,"SingleExportTab").IsEnabled &&
                        Find<Button>(view,"BatchCancelButton").IsEnabled &&
                        Find<TextBox>(view,"BatchFilesBox").IsReadOnly,"批处理期间应保留取消并锁定队列");
                    toggle.Invoke(view,new object[] {false});
                    Check(Find<TabItem>(view,"LayoutTab").IsEnabled &&
                        Find<TabItem>(view,"SingleExportTab").IsEnabled &&
                        !Find<Button>(view,"BatchCancelButton").IsEnabled &&
                        !Find<TextBox>(view,"BatchFilesBox").IsReadOnly,"批处理完成后应恢复操作");
                }
            }
        }

        private static T Find<T>(UserControl view, string name) where T : FrameworkElement
        {
            return view.FindName(name) as T;
        }

        private static T FindWindow<T>(Window window, string name) where T : class
        {
            return window.FindName(name) as T;
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }
}
