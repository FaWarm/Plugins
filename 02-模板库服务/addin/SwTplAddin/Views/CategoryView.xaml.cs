using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SwTplAddin
{
    /// <summary>分类管理分区：布局在 CategoryView.xaml，这里只做数据填充与交互。</summary>
    public partial class CategoryView : UserControl
    {
        private readonly ManagerData _data;
        private readonly Action<string> _status;
        private readonly HashSet<long> _sel;
        private long _editId;
        private bool _newMode;
        private bool _suppressAll;

        public CategoryView(ManagerData data, Action<string> status, HashSet<long> selection)
        {
            _data = data;
            _status = status;
            _sel = selection ?? new HashSet<long>();
            InitializeComponent();
            SizeChanged += delegate { ApplySplitLayout(); };
            Loaded += delegate { ApplySplitLayout(); };
            Refresh();
        }

        private void ApplySplitLayout()
        {
            if (Split == null) return;
            bool wide = ActualWidth >= 900;
            Split.ColumnDefinitions.Clear();
            Split.RowDefinitions.Clear();
            var table = CategoryGrid;
            var inspector = (FrameworkElement)Split.Children[1];
            if (wide)
            {
                Split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
                table.SetValue(Grid.ColumnProperty, 0);
                table.SetValue(Grid.RowProperty, 0);
                inspector.SetValue(Grid.ColumnProperty, 1);
                inspector.SetValue(Grid.RowProperty, 0);
                inspector.Margin = new Thickness(12, 0, 0, 0);
            }
            else
            {
                Split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                Split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(230) });
                table.SetValue(Grid.ColumnProperty, 0);
                table.SetValue(Grid.RowProperty, 0);
                inspector.SetValue(Grid.ColumnProperty, 0);
                inspector.SetValue(Grid.RowProperty, 1);
                inspector.Margin = new Thickness(0, 10, 0, 0);
            }
        }

        // ---------- smoke / 对外驱动面 ----------
        public DataGrid GridView { get { return CategoryGrid; } }
        public bool HasCheckColumn { get { return CategoryGrid.Columns.Count > 0 && CategoryGrid.Columns[0] is DataGridTemplateColumn; } }
        public int SelectedCount { get { return _sel.Count; } }
        public string TopSummary
        {
            get { return (SelCount == null ? "" : SelCount.Text) + "|" + (AllCheck != null && AllCheck.IsChecked == true ? "1" : "0"); }
        }
        public void SelectAll() { SetGridSelection(true); }
        public void Refresh() { RefreshCategories(); }

        public bool NewKeepsEmpty()
        {
            New_Click(null, null);
            ReconcileSelection();
            return _newMode && _editId == 0 &&
                   string.IsNullOrEmpty(CodeBox.Text) && string.IsNullOrEmpty(NameBox.Text);
        }
        public void Fill(string code, string name) { CodeBox.Text = code; NameBox.Text = name; }
        public void Save() { Save_Click(null, null); }
        public bool Exists(string name)
        {
            foreach (var c in _data.Categories())
                if (ManagerData.S(c["name"]) == name) return true;
            return false;
        }
        public void DeleteByName(string name)
        {
            foreach (var c in _data.Categories())
            {
                if (ManagerData.S(c["name"]) != name) continue;
                _data.DeleteCategory(Convert.ToInt64(c["id"]));
                break;
            }
            _newMode = false;
        }

        // ---------- 数据 ----------
        private void RefreshCategories()
        {
            var rows = _data.Categories();
            var view = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                var d = new Dictionary<string, object>(r);
                d["_selected"] = _sel.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            CategoryGrid.ItemsSource = view;
            ReconcileSelection();
            if (view.Count > 0 && CategoryGrid.SelectedIndex < 0) CategoryGrid.SelectedIndex = 0;
        }

        private void ReconcileSelection()
        {
            _sel.Clear();
            foreach (object item in CategoryGrid.Items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                object s;
                if (!d.TryGetValue("_selected", out s) || s == null) continue;
                bool on;
                try { on = Convert.ToBoolean(s); } catch (Exception) { on = false; }
                if (!on) continue;
                long id = RowId(item);
                if (id > 0) _sel.Add(id);
            }
            SelCount.Text = "已选 " + _sel.Count + " / " + CategoryGrid.Items.Count;
            if (!_suppressAll)
            {
                _suppressAll = true;
                AllCheck.IsChecked = CategoryGrid.Items.Count > 0 && _sel.Count == CategoryGrid.Items.Count;
                _suppressAll = false;
            }
            SetBatchEnabled(_sel.Count > 0);
        }

        private void SetGridSelection(bool value)
        {
            foreach (object item in CategoryGrid.Items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                d["_selected"] = value;
                long id = RowId(item);
                if (id <= 0) continue;
                if (value) _sel.Add(id); else _sel.Remove(id);
            }
            CategoryGrid.Items.Refresh();
            ReconcileSelection();
        }

        private void SetBatchEnabled(bool hasSelection)
        {
            foreach (UIElement el in BatchBar.Children)
            {
                var b = el as Button;
                if (b == null) continue;
                b.IsEnabled = hasSelection;
            }
        }

        private static long RowId(object item)
        {
            var d = item as Dictionary<string, object>;
            if (d == null || !d.ContainsKey("id") || d["id"] == null) return 0;
            try { return Convert.ToInt64(d["id"]); }
            catch (Exception) { return 0; }
        }

        // ---------- 事件 ----------
        private void AllCheck_Checked(object sender, RoutedEventArgs e)
        { if (!_suppressAll) SetGridSelection(true); }
        private void AllCheck_Unchecked(object sender, RoutedEventArgs e)
        { if (!_suppressAll) SetGridSelection(false); }

        /// <summary>行首勾选框绑定写回字典后，同步上方批量条的已选计数、全选状态与按钮可用性。</summary>
        private void RowCheck_Toggled(object sender, RoutedEventArgs e) { ReconcileSelection(); }

        private void CategoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_newMode && CategoryGrid.SelectedItem != null) _newMode = false;
            ReconcileSelection();
            if (_newMode) return;
            var d = CategoryGrid.SelectedItem as Dictionary<string, object>;
            if (d == null) return;
            _editId = Convert.ToInt64(d["id"]);
            CodeBox.Text = ManagerData.S(d["code"]);
            NameBox.Text = ManagerData.S(d["name"]);
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            _newMode = true;
            _editId = 0;
            CodeBox.Text = "";
            NameBox.Text = "";
            CategoryGrid.SelectedIndex = -1;
            CodeBox.Focus();
            _status("新建分类：填写编码与名称后点「保存」；点表格行可返回编辑");
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string code = CodeBox.Text.Trim();
            string name = NameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            { _status("保存失败：编码与名称不能为空"); return; }
            try
            {
                int sort = 1;
                if (_editId > 0)
                {
                    var row = _data.Categories().FirstOrDefault(c => Convert.ToInt64(c["id"]) == _editId);
                    if (row != null) sort = Convert.ToInt32(row["sort_order"]);
                }
                else
                {
                    var all = _data.Categories();
                    sort = all.Count == 0 ? 1 : all.Max(c => Convert.ToInt32(c["sort_order"])) + 1;
                }
                _data.SaveCategory(_editId, code, name, sort);
                long savedId = _editId;
                _newMode = false;
                _status("已" + (savedId > 0 ? "更新" : "新建") + "分类：" + name);
                RefreshCategories();
            }
            catch (Exception exc) { _status("保存失败：" + exc.Message); }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_editId <= 0) { _status("请先选择分类"); return; }
            if (!new TplMessageWindowProxy().Confirm("删除分类", "将删除分类「" + NameBox.Text.Trim() + "」。确定继续吗？")) return;
            try { _data.DeleteCategory(_editId); _newMode = false; _status("已删除分类"); RefreshCategories(); }
            catch (Exception exc) { _status("删除失败：" + exc.Message); }
        }

        private void BatchUp_Click(object sender, RoutedEventArgs e) { BatchMove(-1); }
        private void BatchDown_Click(object sender, RoutedEventArgs e) { BatchMove(1); }
        private void BatchMove(int delta)
        {
            if (_sel.Count == 0) { _status("请先勾选分类"); return; }
            foreach (long id in _sel) _data.MoveCategory(id, delta);
            _status("已调整 " + _sel.Count + " 个分类的排序");
            RefreshCategories();
        }

        private void BatchDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_sel.Count == 0) { _status("请先勾选分类"); return; }
            if (!new TplMessageWindowProxy().Confirm("批量删除分类",
                    "将删除选中的 " + _sel.Count + " 个分类（有模板引用的分类会被跳过）。确定继续吗？")) return;
            int n = 0;
            foreach (long id in _sel)
            {
                try { _data.DeleteCategory(id); n++; } catch (Exception) { }
            }
            _status("已删除 " + n + " 个分类");
            _sel.Clear(); _newMode = false; RefreshCategories();
        }
    }
}
