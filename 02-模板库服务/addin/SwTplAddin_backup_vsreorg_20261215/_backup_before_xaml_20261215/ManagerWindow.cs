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
    /// 用纯代码构建可视化树，保留 csc 构建链路。
    /// </summary>
    public sealed partial class ManagerWindow : Window
    {
        private ManagerData _data;
        private readonly HashSet<long> _selTemplates = new HashSet<long>();
        private readonly HashSet<long> _selDrawings = new HashSet<long>();
        private readonly HashSet<long> _selCategories = new HashSet<long>();
        private readonly HashSet<long> _selSources = new HashSet<long>();

        private Grid _root;
        private StackPanel _nav;
        private ContentControl _contentHost;
        private TextBlock _status;
        private string _tab = "templates";
        private string _search = "";
        private long _filterCategory;
        private int _sourceMode; // 0 all, 1 specific, 2 none
        private long _filterSource;

        // 响应式分栏 / 批量条状态
        private Grid _split;
        private FrameworkElement _splitTable;
        private FrameworkElement _splitInspector;
        private bool _suppressAll;
        private StackPanel _tBatch;
        private StackPanel _dBatch;
        private StackPanel _cBatch;
        private StackPanel _sBatch;

        public ManagerWindow()
        {
            _data = new ManagerData();
            Title = "模板与图纸管理";
            Width = 1180; Height = 760; MinWidth = 980; MinHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = WpfTheme.Canvas;
            FontFamily = new FontFamily(WpfTheme.FontName);
            BuildUi();
            SizeChanged += delegate { ApplySplitLayout(); };
            Loaded += delegate { ReloadAll(); SwitchTab("templates"); };
        }

        protected override void OnClosed(EventArgs e)
        {
            if (_data != null) { _data.Dispose(); _data = null; }
            base.OnClosed(e);
        }

        // -------------------------------------------------------------- UI --
        private void BuildUi()
        {
            _root = new Grid();
            _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var main = new Grid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _nav = new StackPanel { Background = WpfTheme.Surface };
            _nav.SetValue(Grid.ColumnProperty, 0);
            main.Children.Add(_nav);
            _contentHost = new ContentControl { Margin = new Thickness(14, 12, 14, 12) };
            _contentHost.SetValue(Grid.ColumnProperty, 1);
            main.Children.Add(_contentHost);
            _root.Children.Add(main);

            _status = WpfTheme.T("就绪", 11.5, WpfTheme.Text2);
            _status.TextWrapping = TextWrapping.Wrap;
            _status.MaxHeight = 40;
            _status.VerticalAlignment = VerticalAlignment.Top;
            WpfTheme.ToolTip(_status, "就绪");
            var statusBar = new Border { Background = WpfTheme.Surface, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 7, 14, 7), Child = _status };
            statusBar.SetValue(Grid.RowProperty, 1);
            _root.Children.Add(statusBar);
            Content = _root;

            BuildNav();
        }

        private void BuildNav()
        {
            _nav.Children.Clear();
            _nav.Children.Add(WpfTheme.T("模板工作台", 15, WpfTheme.Text1, FontWeights.SemiBold)
                .WithMargin(new Thickness(14, 16, 14, 4)));
            _nav.Children.Add(WpfTheme.T("管理", 11, WpfTheme.Text3).WithMargin(new Thickness(14, 0, 14, 14)));
            AddNavButton("templates", "模板管理", "\uE7B8");
            AddNavButton("drawing", "图纸台账", "\uE9F9");
            AddNavButton("category", "分类管理", "\uE8FD");
            AddNavButton("source", "模板源", "\uE838");
        }

        private void AddNavButton(string key, string label, string glyph)
        {
            var btn = WpfTheme.B(label, WpfTheme.ButtonKind.Ghost, delegate { SwitchTab(key); }, null, glyph, 38);
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            btn.Tag = key;
            btn.Background = key == _tab ? WpfTheme.PrimarySoft : Brushes.Transparent;
            btn.Foreground = key == _tab ? WpfTheme.Primary : WpfTheme.Text2;
            btn.Margin = new Thickness(6, 0, 6, 3);
            _nav.Children.Add(btn);
        }

        private void SwitchTab(string key)
        {
            _tab = key;
            _split = null;
            _splitTable = null;
            _splitInspector = null;
            foreach (UIElement el in _nav.Children)
            {
                var b = el as Button;
                if (b == null || b.Tag == null) continue;
                bool on = (string)b.Tag == key;
                b.Background = on ? WpfTheme.PrimarySoft : Brushes.Transparent;
                b.Foreground = on ? WpfTheme.Primary : WpfTheme.Text2;
            }
            switch (key)
            {
                case "templates": _contentHost.Content = TemplatesView(); break;
                case "drawing": _contentHost.Content = DrawingView(); break;
                case "category": _contentHost.Content = CategoryView(); break;
                case "source": _contentHost.Content = SourceView(); break;
            }
        }

        private void Status(string msg)
        {
            _status.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + msg;
            WpfTheme.ToolTip(_status, _status.Text);
        }

        // ----------------------------------------------------------- helpers --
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
            DataGrid grid = key == "templates" ? _tg : key == "drawing" ? _dg : key == "category" ? _cg : _sg;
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
        public string SmokeStatus { get { return _status == null ? "" : _status.Text; } }

        public bool SmokeHasCheckColumn(string key)
        {
            DataGrid grid = SmokeGrid(key);
            return grid != null && grid.Columns.Count > 0 && grid.Columns[0] is DataGridCheckBoxColumn;
        }

        public int SmokeSelectedCount(string key)
        {
            HashSet<long> set = key == "templates" ? _selTemplates : key == "drawing" ? _selDrawings
                : key == "category" ? _selCategories : _selSources;
            return set.Count;
        }

        public void SmokeSelectGrid(string key)
        {
            if (key == "templates") SetGridSelection(_tg, _selTemplates, true, _tSelCount, _tAll, _tBatch);
            else if (key == "drawing") SetGridSelection(_dg, _selDrawings, true, _dSelCount, _dAll, _dBatch);
            else if (key == "category") SetGridSelection(_cg, _selCategories, true, _cSelCount, _cAll, _cBatch);
            else SetGridSelection(_sg, _selSources, true, _sSelCount, _sAll, _sBatch);
        }

        private DataGrid SmokeGrid(string key)
        {
            return key == "templates" ? _tg : key == "drawing" ? _dg : key == "category" ? _cg : _sg;
        }

        public bool SmokeInspectorHasEditors()
        {
            return _insCategory != null && _insCategory.Items.Count > 0 &&
                   _insStatus != null && _insStatus.Items.Count == 3;
        }

        public bool SmokeCategoryNewKeepsEmpty()
        {
            CategoryNew(null, null);
            RefreshCategoryCount();
            return _cNewMode && _cEditId == 0 &&
                   string.IsNullOrEmpty(_cCode.Text) && string.IsNullOrEmpty(_cName.Text);
        }

        public void SmokeCategoryFill(string code, string name)
        { _cCode.Text = code; _cName.Text = name; }

        public void SmokeCategorySave() { CategorySave(null, null); }

        public bool SmokeCategoryExists(string name)
        {
            foreach (var c in _data.Categories())
                if (ManagerData.S(c["name"]) == name) return true;
            return false;
        }

        public void SmokeDeleteCategoryByName(string name)
        {
            foreach (var c in _data.Categories())
            {
                if (ManagerData.S(c["name"]) != name) continue;
                _data.DeleteCategory(Convert.ToInt64(c["id"]));
                break;
            }
            _cNewMode = false;
        }

        public string SmokeImportWithDrawing(string model, string drawing) { return DoImport(model, drawing); }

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
