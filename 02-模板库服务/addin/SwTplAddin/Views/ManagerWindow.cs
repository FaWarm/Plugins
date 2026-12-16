using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SwTplAddin
{
    /// <summary>
    /// WPF 模板与图纸管理窗（DESIGN.md §5）：左侧四分区导航（模板/图纸台账/分类/模板源）
    /// + 批量条 + 数据表 + 右侧检查器。数据操作全部经 ManagerData（不碰 UI 控件的纯数据层）。
    /// 主框架/导航/状态栏在 ManagerWindow.xaml；四个分区视图由分部文件构建并挂到 ContentHost。
    /// </summary>
    public sealed partial class ManagerWindow : Window
    {
        private ManagerData _data;
        private readonly HashSet<long> _selTemplates = new HashSet<long>();
        private readonly HashSet<long> _selDrawings = new HashSet<long>();
        private readonly HashSet<long> _selCategories = new HashSet<long>();
        private readonly HashSet<long> _selSources = new HashSet<long>();

        private string _tab = "templates";

        // 分区已 XAML 化；这些窗口级字段保留供通用 helper 使用。
        private Grid _split;
        private FrameworkElement _splitTable;
        private FrameworkElement _splitInspector;
        private bool _suppressAll;

        public ManagerWindow()
        {
            _data = new ManagerData();
            InitializeComponent();
            SizeChanged += delegate { ApplySplitLayout(); };
            Loaded += delegate { ReloadAll(); SwitchTab("templates"); };
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_data != null) { _data.Dispose(); _data = null; }
            base.OnClosed(e);
        }

        // -------------------------------------------------------------- UI --
        private void NavButton_Click(object sender, RoutedEventArgs e)
        {
            var b = sender as Button;
            if (b == null || b.Tag == null) return;
            SwitchTab((string)b.Tag);
        }

        private void SwitchTab(string key)
        {
            _tab = key;
            _split = null;
            _splitTable = null;
            _splitInspector = null;
            var navButtons = new Button[] { NavTemplates, NavDrawing, NavCategory, NavSource };
            foreach (var b in navButtons)
            {
                if (b == null || b.Tag == null) continue;
                bool on = (string)b.Tag == key;
                b.Background = on ? WpfTheme.PrimarySoft : Brushes.Transparent;
                b.Foreground = on ? WpfTheme.Primary : WpfTheme.Text2;
            }
            switch (key)
            {
                case "templates": ContentHost.Content = TemplatesViewHost(); break;
                case "drawing": ContentHost.Content = DrawingViewHost(); break;
                case "category": ContentHost.Content = CategoryViewHost(); break;
                case "source": ContentHost.Content = SourceViewHost(); break;
            }
        }

        private void Status(string msg)
        {
            StatusLabel.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            WpfTheme.ToolTip(StatusLabel, StatusLabel.Text);
        }

        // ----------------------------------------------------------- helpers --
        private static Button BatchBtn(string text, RoutedEventHandler onClick, bool danger = false, bool always = false)
        {
            var b = WpfTheme.B(text, danger ? WpfTheme.ButtonKind.Danger : WpfTheme.ButtonKind.Secondary,
                onClick, null, null, 28);
            b.FontSize = 11.5;
            if (always) b.Tag = "always";
            return b;
        }

        private DataGrid NewGrid()
        {
            var g = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                SelectionMode = DataGridSelectionMode.Extended,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1),
                Background = WpfTheme.Surface,
                RowBackground = WpfTheme.Surface,
                AlternatingRowBackground = WpfTheme.Surface2,
                FontSize = 12,
                ColumnHeaderHeight = 30,
                RowHeight = 28,
                CanUserResizeRows = false
            };
            return g;
        }

        private static DataGridTextColumn Col(string header, string binding, double w)
        {
            return new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(binding),
                Width = w,
                IsReadOnly = true
            };
        }

        private Border Section(string title, UIElement content)
        {
            var sp = new StackPanel();
            sp.Children.Add(WpfTheme.T(title, 14, WpfTheme.Text1, FontWeights.SemiBold)
                .WithMargin(new Thickness(0, 0, 0, 10)));
            sp.Children.Add(content);
            return new Border
            {
                Background = WpfTheme.Surface,
                BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Child = sp
            };
        }

        /// <summary>表格列：用权重星号分配宽度，避免固定宽度相加后把尾部列挤出视口。</summary>
        private static DataGridTextColumn Cell(string header, string binding, double weight, double minWidth)
        {
            return new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(binding),
                Width = new DataGridLength(weight, DataGridLengthUnitType.Star),
                MinWidth = minWidth,
                IsReadOnly = true
            };
        }

        /// <summary>行首勾选列：批量操作以显式勾选为准，不能只靠点击行。</summary>
        private static DataGridCheckBoxColumn CheckCol()
        {
            return new DataGridCheckBoxColumn
            {
                Header = "",
                Binding = new Binding("[_selected]") { Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                Width = new DataGridLength(34),
                CanUserResize = false,
                IsReadOnly = false
            };
        }

        /// <summary>整表勾选/取消：字典不是 INotifyPropertyChanged，改值后需要刷新 ItemsSource。</summary>
        private void SetGridSelection(DataGrid grid, HashSet<long> ids, bool value,
            TextBlock count, CheckBox all, StackPanel batch)
        {
            if (grid == null) return;
            foreach (object item in grid.Items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                d["_selected"] = value;
                long id = RowId(item);
                if (id <= 0) continue;
                if (value) ids.Add(id); else ids.Remove(id);
            }
            grid.Items.Refresh();
            ReconcileSelection(grid, ids, count, all, batch);
        }

        /// <summary>表格 + 检查器：宽窗左右分栏，窄窗改为上下分栏。</summary>
        private Grid MakeSplit(FrameworkElement table, FrameworkElement inspector)
        {
            _split = new Grid();
            _splitTable = table;
            _splitInspector = inspector;
            _split.Children.Add(table);
            _split.Children.Add(inspector);
            ApplySplitLayout();
            return _split;
        }

        private void ApplySplitLayout()
        {
            if (_split == null || _splitTable == null || _splitInspector == null) return;
            bool wide = ActualWidth >= 1120;
            _split.ColumnDefinitions.Clear();
            _split.RowDefinitions.Clear();

            if (wide)
            {
                _split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                _split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
                _splitTable.SetValue(Grid.ColumnProperty, 0);
                _splitTable.SetValue(Grid.RowProperty, 0);
                _splitInspector.SetValue(Grid.ColumnProperty, 1);
                _splitInspector.SetValue(Grid.RowProperty, 0);
                _splitInspector.ClearValue(FrameworkElement.MaxHeightProperty);
                _splitInspector.Margin = new Thickness(12, 0, 0, 0);
            }
            else
            {
                _split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                _split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(220) });
                _splitTable.SetValue(Grid.ColumnProperty, 0);
                _splitTable.SetValue(Grid.RowProperty, 0);
                _splitInspector.SetValue(Grid.ColumnProperty, 0);
                _splitInspector.SetValue(Grid.RowProperty, 1);
                _splitInspector.MaxHeight = 220;
                _splitInspector.Margin = new Thickness(0, 10, 0, 0);
            }
        }

        private static long RowId(object item)
        {
            var d = item as Dictionary<string, object>;
            if (d == null || !d.ContainsKey("id") || d["id"] == null) return 0;
            try { return Convert.ToInt64(d["id"]); }
            catch (Exception) { return 0; }
        }

        /// <summary>批量选择以 DataGrid 当前选中项为唯一真源，避免“已选”计数与勾选状态漂移。</summary>
        private void ReconcileSelection(DataGrid grid, HashSet<long> ids, TextBlock count, CheckBox all, StackPanel batch)
        {
            if (grid == null || count == null) return;
            ids.Clear();
            foreach (object item in grid.Items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                object sel;
                if (!d.TryGetValue("_selected", out sel) || sel == null) continue;
                bool on;
                try { on = Convert.ToBoolean(sel); } catch (Exception) { on = false; }
                if (!on) continue;
                long id = RowId(item);
                if (id > 0) ids.Add(id);
            }
            count.Text = "已选 " + ids.Count + " / " + grid.Items.Count;
            if (all != null && !_suppressAll)
            {
                _suppressAll = true;
                all.IsChecked = grid.Items.Count > 0 && ids.Count == grid.Items.Count;
                _suppressAll = false;
            }
            SetBatchEnabled(batch, ids.Count > 0);
        }

        private static void SetBatchEnabled(Panel bar, bool hasSelection)
        {
            if (bar == null) return;
            foreach (UIElement el in bar.Children)
            {
                var b = el as Button;
                if (b == null || b.Tag as string == "always") continue;
                b.IsEnabled = hasSelection;
            }
        }

        /// <summary>二次确认弹窗：点名对象与后果（DESIGN.md §7）。返回是否确认。</summary>
        private bool Confirm(string title, string message)
        {
            return TplMessageWindow.Confirm(this, title, message);
        }

        private void ReloadAll()
        {
            try { _data.Dispose(); }
            catch (Exception) { }
            _data = new ManagerData();
            _selTemplates.Clear(); _selDrawings.Clear(); _selCategories.Clear(); _selSources.Clear();
        }

        // ------------------------------------------------- smoke 驱动公开面 --
        public int TabCount { get { return 4; } }
        public string CurrentTab { get { return _tab; } }
        public void SmokeSwitchTab(string key) { SwitchTab(key); }
        public int SmokeRowCount(string key)
        {
            DataGrid grid = SmokeGrid(key);
            return grid == null ? -1 : grid.Items.Count;
        }
        public bool SmokeVerifyPaths()
        {
            foreach (var row in _data.Sources())
            {
                string p = ManagerData.S(row["root_path"]);
                if (string.IsNullOrWhiteSpace(p) || !Directory.Exists(p)) return false;
            }
            return true;
        }
        public string SmokeStatus { get { return StatusLabel == null ? "" : StatusLabel.Text; } }

        public bool SmokeHasCheckColumn(string key)
        {
            DataGrid grid = SmokeGrid(key);
            return grid != null && grid.Columns.Count > 0 && grid.Columns[0] is DataGridTemplateColumn;
        }

        public int SmokeSelectedCount(string key)
        {
            HashSet<long> set = key == "templates" ? _selTemplates : key == "drawing" ? _selDrawings
                : key == "category" ? _selCategories : _selSources;
            return set.Count;
        }

        public void SmokeSelectGrid(string key)
        {
            if (key == "templates") { if (_templatesView != null) _templatesView.SelectAll(); }
            else if (key == "drawing") { if (_drawingView != null) _drawingView.SelectAll(); }
            else if (key == "category") { if (_categoryView != null) _categoryView.SelectAll(); }
            else if (_sourceView != null) _sourceView.SelectAll();
        }

        /// <summary>上方批量条显示：已选计数文本|全选是否勾选。</summary>
        public string SmokeTopSummary(string key)
        {
            if (key == "templates") return _templatesView == null ? "" : _templatesView.TopSummary;
            if (key == "drawing") return _drawingView == null ? "" : _drawingView.TopSummary;
            if (key == "category") return _categoryView == null ? "" : _categoryView.TopSummary;
            return _sourceView == null ? "" : _sourceView.TopSummary;
        }

        /// <summary>通过可视化树切换行首真实 CheckBox，验证勾选后上方批量条同步刷新。</summary>
        public bool SmokeToggleRowCheckbox(string key, int index, bool on)
        {
            DataGrid grid = SmokeGrid(key);
            if (grid == null || index < 0 || index >= grid.Items.Count) return false;
            grid.UpdateLayout();
            DataGridRow row = grid.ItemContainerGenerator.ContainerFromIndex(index) as DataGridRow;
            if (row == null)
            {
                grid.ScrollIntoView(grid.Items[index]);
                grid.UpdateLayout();
                row = grid.ItemContainerGenerator.ContainerFromIndex(index) as DataGridRow;
            }
            if (row == null) return false;
            CheckBox cb = FindVisualChild<CheckBox>(row);
            if (cb == null) return false;
            cb.IsChecked = on;
            return true;
        }

        private static T FindVisualChild<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                T hit = child as T;
                if (hit != null) return hit;
                T deeper = FindVisualChild<T>(child);
                if (deeper != null) return deeper;
            }
            return null;
        }

        public string SmokeSelectDrawingRow(int index)
        {
            if (_drawingView == null) DrawingViewHost();
            _drawingView.SmokeSelectRow(index);
            return _drawingView.SmokeDetailText();
        }

        private DataGrid SmokeGrid(string key)
        {
            if (key == "templates") return _templatesView == null ? null : _templatesView.GridView;
            if (key == "drawing") return _drawingView == null ? null : _drawingView.GridView;
            if (key == "category") return _categoryView == null ? null : _categoryView.GridView;
            return _sourceView == null ? null : _sourceView.GridView;
        }

        public bool SmokeInspectorHasEditors()
        {
            return _templatesView != null && _templatesView.InspectorCategory != null &&
                   _templatesView.InspectorCategory.Items.Count > 0 &&
                   _templatesView.InspectorStatus != null && _templatesView.InspectorStatus.Items.Count == 3;
        }

        public bool SmokeCategoryNewKeepsEmpty()
        {
            if (_categoryView == null) return false;
            return _categoryView.NewKeepsEmpty();
        }

        public void SmokeCategoryFill(string code, string name)
        { if (_categoryView != null) _categoryView.Fill(code, name); }

        public void SmokeCategorySave() { if (_categoryView != null) _categoryView.Save(); }

        public bool SmokeCategoryExists(string name)
        {
            foreach (var c in _data.Categories())
                if (ManagerData.S(c["name"]) == name) return true;
            return false;
        }

        public void SmokeDeleteCategoryByName(string name)
        { if (_categoryView != null) _categoryView.DeleteByName(name); }

        public string SmokeImportWithDrawing(string model, string drawing)
        {
            if (_templatesView == null) TemplatesViewHost();
            return _templatesView.ImportWithDrawing(model, drawing);
        }

        public string SmokeLastImportLinkInfo()
        {
            return _templatesView == null ? "" : _templatesView.LastImportLinkInfo;
        }

        public string SmokeTemplateDrawingPath(string code)
        {
            using (var db = new DirectDb(_data.Config.DbPath))
            {
                var row = db.One("SELECT drawing_path FROM template WHERE code=@p0", code);
                return row == null ? null : ManagerData.S(row["drawing_path"]);
            }
        }

        public void SmokeRemoveTemplateByCode(string code)
        {
            using (var db = new DirectDb(_data.Config.DbPath))
            {
                var row = db.One("SELECT id, model_path, drawing_path FROM template WHERE code=@p0", code);
                if (row == null) return;
                string mp = _data.ResolveLibraryPath(ManagerData.S(row["model_path"]));
                string dp = _data.ResolveLibraryPath(ManagerData.S(row["drawing_path"]));
                _data.DeleteTemplate(Convert.ToInt64(row["id"]));
                try { if (!string.IsNullOrEmpty(dp) && File.Exists(dp)) File.Delete(dp); } catch (Exception) { }
                try { if (!string.IsNullOrEmpty(mp) && File.Exists(mp)) File.Delete(mp); } catch (Exception) { }
                try { if (!string.IsNullOrEmpty(mp)) Directory.Delete(Path.GetDirectoryName(mp), true); } catch (Exception) { }
            }
        }

        // ------------------------------------------------------- 分区视图（见分部文件） --
        // TemplatesView / DrawingView / CategoryView / SourceView 在分部文件中
    }
}
