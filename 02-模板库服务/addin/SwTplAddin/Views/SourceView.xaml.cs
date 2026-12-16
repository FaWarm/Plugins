using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SwTplAddin
{
    /// <summary>模板源分区：布局在 SourceView.xaml，这里只做数据填充与交互。</summary>
    public partial class SourceView : UserControl
    {
        private readonly ManagerData _data;
        private readonly Action<string> _status;
        private readonly HashSet<long> _sel;
        private bool _suppressAll;

        public SourceView(ManagerData data, Action<string> status, HashSet<long> selection)
        {
            _data = data;
            _status = status;
            _sel = selection ?? new HashSet<long>();
            InitializeComponent();
            Refresh();
        }

        // ---------- smoke / 对外驱动面 ----------
        public DataGrid GridView { get { return SourceGrid; } }
        public bool HasCheckColumn { get { return SourceGrid.Columns.Count > 0 && SourceGrid.Columns[0] is DataGridTemplateColumn; } }
        public int SelectedCount { get { return _sel.Count; } }
        public string TopSummary
        {
            get { return (SelCount == null ? "" : SelCount.Text) + "|" + (AllCheck != null && AllCheck.IsChecked == true ? "1" : "0"); }
        }
        public void SelectAll() { SetGridSelection(true); }
        public void Refresh() { RefreshSources(); }

        private void RefreshSources()
        {
            var rows = _data.Sources();
            var view = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                var d = new Dictionary<string, object>(r);
                d["_selected"] = _sel.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            SourceGrid.ItemsSource = view;
            ReconcileSelection();
            if (view.Count > 0 && SourceGrid.SelectedIndex < 0) SourceGrid.SelectedIndex = 0;
        }

        private void ReconcileSelection()
        {
            _sel.Clear();
            foreach (object item in SourceGrid.Items)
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
            SelCount.Text = "已选 " + _sel.Count + " / " + SourceGrid.Items.Count;
            if (!_suppressAll)
            {
                _suppressAll = true;
                AllCheck.IsChecked = SourceGrid.Items.Count > 0 && _sel.Count == SourceGrid.Items.Count;
                _suppressAll = false;
            }
            SetBatchEnabled(_sel.Count > 0);
        }

        private void SetGridSelection(bool value)
        {
            foreach (object item in SourceGrid.Items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                d["_selected"] = value;
                long id = RowId(item);
                if (id <= 0) continue;
                if (value) _sel.Add(id); else _sel.Remove(id);
            }
            SourceGrid.Items.Refresh();
            ReconcileSelection();
        }

        private void SetBatchEnabled(bool hasSelection)
        {
            foreach (UIElement el in BatchBar.Children)
            {
                var b = el as Button;
                if (b == null || b.Tag as string == "always") continue;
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
        private void SourceGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) { ReconcileSelection(); }

        private void SourceGrid_LoadingRow(object sender, DataGridRowEventArgs e)
        {
            var d = e.Row.Item as Dictionary<string, object>;
            if (d == null) return;
            e.Row.ToolTip = ManagerData.S(d["label"]) + "\n路径：" + ManagerData.S(d["root_path"]) +
                "\n说明：" + (string.IsNullOrEmpty(ManagerData.S(d["note"])) ? "—" : ManagerData.S(d["note"]));
        }

        private void BatchVerify_Click(object sender, RoutedEventArgs e)
        {
            int ok = 0, bad = 0;
            foreach (var row in _data.Sources())
            {
                string p = ManagerData.S(row["root_path"]);
                if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) ok++; else bad++;
            }
            _status("模板源路径校验：" + ok + " 个有效，" + bad + " 个无效");
        }

        private void BatchDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_sel.Count == 0) { _status("请先勾选模板源"); return; }
            if (!new TplMessageWindowProxy().Confirm("批量移除模板源",
                    "将移除选中的 " + _sel.Count + " 个模板源登记（不删除源目录文件）。\n" +
                    "仍被模板引用的源不会移除。确定继续吗？")) return;
            int n = 0;
            foreach (long id in _sel)
            {
                if (_data.TemplateCountForSource(id) > 0) continue;
                try { _data.DeleteSource(id); n++; } catch (Exception) { }
            }
            _status("已移除 " + n + " 个模板源");
            _sel.Clear(); RefreshSources();
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择模板源目录" };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            string label = Path.GetFileName(dlg.SelectedPath.TrimEnd(Path.DirectorySeparatorChar));
            try
            {
                _data.AddSource(label, dlg.SelectedPath, "");
                _status("已新增模板源：" + label); RefreshSources();
            }
            catch (Exception exc) { _status("新增失败：" + exc.Message); }
        }

        private void Edit_Click(object sender, RoutedEventArgs e)
        {
            var d = SourceGrid.SelectedItem as Dictionary<string, object>;
            if (d == null) { _status("请先选择模板源"); return; }
            var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择新的模板源目录" };
            string cur = ManagerData.S(d["root_path"]);
            if (Directory.Exists(cur)) dlg.SelectedPath = cur;
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            try
            {
                _data.UpdateSource(Convert.ToInt64(d["id"]), ManagerData.S(d["label"]), dlg.SelectedPath, ManagerData.S(d["note"]));
                _status("已更新模板源路径"); RefreshSources();
            }
            catch (Exception exc) { _status("更新失败：" + exc.Message); }
        }
    }
}
