using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace SwTplAddin
{
    /// <summary>图纸台账分区：布局在 DrawingView.xaml，这里只做数据填充与交互。</summary>
    public partial class DrawingView : UserControl
    {
        private readonly ManagerData _data;
        private readonly Action<string> _status;
        private readonly HashSet<long> _sel;
        private bool _suppressAll;

        public DrawingView(ManagerData data, Action<string> status, HashSet<long> selection)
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
            bool wide = ActualWidth >= 1000;
            Split.ColumnDefinitions.Clear();
            Split.RowDefinitions.Clear();
            var table = LedgerGrid;
            var inspector = (FrameworkElement)Split.Children[1];
            if (wide)
            {
                Split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
                table.SetValue(Grid.ColumnProperty, 0);
                table.SetValue(Grid.RowProperty, 0);
                inspector.SetValue(Grid.ColumnProperty, 1);
                inspector.SetValue(Grid.RowProperty, 0);
                inspector.ClearValue(FrameworkElement.MaxHeightProperty);
                inspector.Margin = new Thickness(12, 0, 0, 0);
            }
            else
            {
                Split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                Split.RowDefinitions.Add(new RowDefinition { Height = new GridLength(260) });
                table.SetValue(Grid.ColumnProperty, 0);
                table.SetValue(Grid.RowProperty, 0);
                inspector.SetValue(Grid.ColumnProperty, 0);
                inspector.SetValue(Grid.RowProperty, 1);
                inspector.MaxHeight = 260;
                inspector.Margin = new Thickness(0, 10, 0, 0);
            }
        }

        // ---------- smoke / 对外驱动面 ----------
        public DataGrid GridView { get { return LedgerGrid; } }
        public bool HasCheckColumn { get { return LedgerGrid.Columns.Count > 0 && LedgerGrid.Columns[0] is DataGridTemplateColumn; } }
        public int SelectedCount { get { return _sel.Count; } }
        public string TopSummary
        {
            get { return (SelCount == null ? "" : SelCount.Text) + "|" + (AllCheck != null && AllCheck.IsChecked == true ? "1" : "0"); }
        }
        public void SelectAll() { SetGridSelection(true); }
        public void Refresh() { RefreshDrawings(); }
        public void SmokeSelectRow(int index)
        {
            if (index >= 0 && index < LedgerGrid.Items.Count) LedgerGrid.SelectedIndex = index;
        }
        public string SmokeDetailText()
        {
            return (DetailCode == null ? "" : DetailCode.Text) + "|" + DetailNo.Text + "|" +
                   DetailTime.Text + "|" + DetailState.Text;
        }

        // ---------- 数据 ----------
        private void RefreshDrawings()
        {
            long keepId = SelectedTemplateId();
            var rows = _data.Drawings();
            var view = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                var d = new Dictionary<string, object>(r);
                d["drawingState"] = _data.FileState(ManagerData.S(r["drawing_path"]), ManagerData.S(r["drawing_sha256"]));
                d["_selected"] = _sel.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            LedgerGrid.ItemsSource = view;
            ReconcileSelection();
            int target = -1;
            if (keepId > 0)
            {
                for (int i = 0; i < view.Count; i++)
                {
                    if (Convert.ToInt64(view[i]["id"]) == keepId) { target = i; break; }
                }
            }
            if (target < 0 && view.Count > 0) target = 0;
            LedgerGrid.SelectedIndex = target;
            UpdateDetail();
        }

        private long SelectedTemplateId()
        {
            var d = LedgerGrid.SelectedItem as Dictionary<string, object>;
            if (d == null || !d.ContainsKey("id") || d["id"] == null) return 0;
            try { return Convert.ToInt64(d["id"]); }
            catch (Exception) { return 0; }
        }

        private void ReconcileSelection()
        {
            _sel.Clear();
            foreach (object item in LedgerGrid.Items)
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
            SelCount.Text = "已选 " + _sel.Count + " / " + LedgerGrid.Items.Count;
            if (!_suppressAll)
            {
                _suppressAll = true;
                AllCheck.IsChecked = LedgerGrid.Items.Count > 0 && _sel.Count == LedgerGrid.Items.Count;
                _suppressAll = false;
            }
            SetBatchEnabled(_sel.Count > 0);
        }

        private void SetGridSelection(bool value)
        {
            foreach (object item in LedgerGrid.Items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                d["_selected"] = value;
                long id = RowId(item);
                if (id <= 0) continue;
                if (value) _sel.Add(id); else _sel.Remove(id);
            }
            LedgerGrid.Items.Refresh();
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

        private void LedgerGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ReconcileSelection();
            UpdateDetail();
        }

        /// <summary>按当前选中行刷新“最近同步详情”。即使该模板尚无同步记录也要更新模板行与未同步状态。</summary>
        private void UpdateDetail()
        {
            var d = LedgerGrid.SelectedItem as Dictionary<string, object>;
            if (d == null)
            {
                SetDrawingDetail("—", "—", "—", "—", "（请选择图纸记录）");
                return;
            }
            string code = ManagerData.S(d["code"]);
            long id = Convert.ToInt64(d["id"]);
            var detail = _data.TemplateSyncDetail(id);
            if (detail == null)
            {
                SetDrawingDetail(code, "—", "—", "未同步", "（该模板暂无同步记录：尚未执行过图纸同步）");
                return;
            }
            string no = ManagerData.S(detail["drawing_no"]);
            string time = ManagerData.S(detail["ended_at"]);
            string state = ManagerData.S(d["_syncState"]);
            string json = "--- drawing_sync_json ---\n" + Pretty(detail["drawing_sync_json"] as string) + "\n\n" +
                          "--- sync_result_json ---\n" + Pretty(detail["sync_result_json"] as string);
            SetDrawingDetail(code, no, time, state, json);
        }

        private void SetDrawingDetail(string code, string no, string time, string state, string json)
        {
            DetailCode.Text = string.IsNullOrEmpty(code) ? "—" : code;
            DetailNo.Text = string.IsNullOrEmpty(no) ? "—" : no;
            DetailTime.Text = string.IsNullOrEmpty(time) ? "—" : time;
            DetailState.Text = string.IsNullOrEmpty(state) ? "—" : state;
            WpfTheme.ToolTip(DetailCode, DetailCode.Text);
            WpfTheme.ToolTip(DetailNo, DetailNo.Text);
            WpfTheme.ToolTip(DetailTime, DetailTime.Text);
            WpfTheme.ToolTip(DetailState, DetailState.Text);
            JsonBox.Text = json;
        }

        private static string Pretty(string json)
        {
            if (string.IsNullOrEmpty(json)) return "(空)";
            try { return DirectJson.Stringify(DirectJson.ParseAny(json)); }
            catch (Exception) { return json; }
        }

        private void BatchVerify_Click(object sender, RoutedEventArgs e)
        { RefreshDrawings(); _status("已重新校验图纸文件状态"); }

        private void BatchRepairSha_Click(object sender, RoutedEventArgs e)
        {
            if (_sel.Count == 0) { _status("请先勾选台账记录"); return; }
            int n = 0;
            foreach (long id in _sel) n += _data.RepairSha(id);
            _status("已修复 " + n + " 个 SHA256");
            RefreshDrawings();
        }

        private void BatchClearPath_Click(object sender, RoutedEventArgs e)
        {
            if (_sel.Count == 0) { _status("请先勾选台账记录"); return; }
            if (!new TplMessageWindowProxy().Confirm("清理失效图纸路径",
                    "将清空选中的 " + _sel.Count + " 个模板的图纸路径与 SHA256（磁盘文件保留）。确定继续吗？")) return;
            foreach (long id in _sel) _data.ClearDrawingPath(id);
            _status("已清理 " + _sel.Count + " 条图纸路径");
            _sel.Clear(); RefreshDrawings();
        }
    }
}
