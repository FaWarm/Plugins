using System;
using System.Threading;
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
            var thread = new Thread(Run);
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

        private static void Run()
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
                Check(Find<CheckBox>(view, "LineCheck").IsChecked == false, "压线整理应默认关闭");
                Check(Find<TextBox>(view, "MarginBox") == null, "边距输入框应已移除。");
                Check(Find<TextBox>(view, "RowGapBox") == null, "行距输入框应已移除。");
                Check(Find<TextBox>(view, "PerRowBox") == null, "每行数量输入框应已移除。");
                Check(Find<CheckBox>(view, "NonLinearCheck") != null, "缺少非线性尺寸复选框。");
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
                Check(Find<DataGrid>(view, "LayerGrid") == null, "映射编辑控件应迁移到独立窗口，不应留在任务窗格。");
                Check(Find<TextBox>(view, "ResultBox") != null, "缺少执行结果文本框。");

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
                Check(FindWindow<CheckBox>(mapping, "RegroupCheck") != null, "弹窗缺少几何归层开关。");
                Check(FindWindow<CheckBox>(mapping, "EntityLwCheck") != null, "弹窗缺少实体线宽随层开关。");
                mapping.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Check(FindWindow<TextBlock>(mapping, "MapApplyStatus").Text != "尚未调整。",
                    "弹窗载入事件应读取配置并更新状态。");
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

                TextBlock status = Find<TextBlock>(view, "StatusText");
                Check(status != null, "缺少状态栏 StatusText。");

                view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Check(status.Text.IndexOf("SolidWorks 未连接", StringComparison.Ordinal) >= 0,
                    "未连接 SolidWorks 时应显示降级提示；实际：" + status.Text);

                _code = 0;
            }
            catch (Exception exc)
            {
                _error = exc;
                _code = 1;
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
