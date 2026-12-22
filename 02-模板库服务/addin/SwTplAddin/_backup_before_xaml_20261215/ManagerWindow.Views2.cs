using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace SwTplAddin
{
    public sealed partial class ManagerWindow
    {
        // ======================================================= 图纸台账 ==
        private DataGrid _dg;
        private TextBlock _dSelCount;
        private CheckBox _dAll;
        private TextBox _jsonBox;
        private TextBlock _dDetailNo;
        private TextBlock _dDetailTime;
        private TextBlock _dDetailState;
        private long _dDetailId;

        private UIElement DrawingView()
        {
            var sp = new StackPanel();

            var batch = new Border { Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 0, 10) };
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            _dBatch = bar;
            var all = new CheckBox { Content = "全选", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _dAll = all;
            all.Checked += delegate { if (_suppressAll) return; SetGridSelection(_dg, _selDrawings, true, _dSelCount, _dAll, _dBatch); };
            all.Unchecked += delegate { if (_suppressAll) return; SetGridSelection(_dg, _selDrawings, false, _dSelCount, _dAll, _dBatch); };
            bar.Children.Add(all);
            _dSelCount = WpfTheme.T("已选 0", 11.5, WpfTheme.Text2).WithMargin(new Thickness(12, 0, 12, 0));
            bar.Children.Add(_dSelCount);
            bar.Children.Add(BatchBtn("校验文件", BatchDrawingVerify, false, true));
            bar.Children.Add(BatchBtn("修复 SHA", BatchDrawingRepairSha).WithMargin(new Thickness(6, 0, 0, 0)));
            bar.Children.Add(BatchBtn("清理失效路径", BatchDrawingClearPath, true).WithMargin(new Thickness(6, 0, 0, 0)));
            WpfTheme.ToolTip(bar.Children[bar.Children.Count - 1], "只清空台账中的图纸路径与 SHA256，磁盘文件保留");
            batch.Child = bar;
            sp.Children.Add(batch);

            _dg = NewGrid();
            _dg.Columns.Add(CheckCol());
            _dg.Columns.Add(Cell("模板编码", "[code]", 1.0, 110));
            _dg.Columns.Add(Cell("名称", "[name]", 1.2, 120));
            _dg.Columns.Add(Cell("最近图号", "[_lastNo]", 0.8, 90));
            _dg.Columns.Add(Cell("文件状态", "[drawingState]", 0.6, 70));
            _dg.Columns.Add(Cell("最近同步", "[_lastTime]", 1.0, 120));
            _dg.Columns.Add(Cell("同步结果", "[_syncState]", 0.7, 80));
            _dg.SelectionChanged += delegate { RefreshDrawingCount(); };

            sp.Children.Add(MakeSplit(_dg, BuildDrawingInspector()));

            RefreshDrawings();
            return Section("图纸台账", sp);
        }

        private FrameworkElement BuildDrawingInspector()
        {
            var sp = new StackPanel();
            var title = WpfTheme.T("最近同步详情", 13, WpfTheme.Text1, FontWeights.SemiBold)
                .WithMargin(new Thickness(0, 0, 0, 10));
            WpfTheme.ToolTip(title, "图号、时间与结果来自最近一次同步记录；原始报文可在下方折叠查看");
            sp.Children.Add(title);

            var detail = new Grid();
            detail.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            detail.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _dDetailNo = AddDetailRow(detail, 0, "图号");
            _dDetailTime = AddDetailRow(detail, 1, "时间");
            _dDetailState = AddDetailRow(detail, 2, "结果");
            sp.Children.Add(detail);

            var exp = new Expander { Header = "查看原始 JSON", Margin = new Thickness(0, 12, 0, 0),
                FontFamily = new FontFamily(WpfTheme.FontName), FontSize = 11.5 };
            _jsonBox = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Height = 180, FontFamily = new FontFamily("Consolas"), FontSize = 10.5,
                Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border };
            exp.Content = _jsonBox;
            WpfTheme.ToolTip(exp, "仅在核对原始报文时展开；常规判断请查看上方结构化字段");
            sp.Children.Add(exp);
            return new Border { Background = WpfTheme.Surface, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12), Child = new ScrollViewer { Content = sp } };
        }

        private static TextBlock AddDetailRow(Grid grid, int row, string label)
        {
            var lb = WpfTheme.T(label, 11, WpfTheme.Text2).WithMargin(new Thickness(0, 0, 10, 5));
            lb.SetValue(Grid.RowProperty, row);
            lb.SetValue(Grid.ColumnProperty, 0);
            grid.Children.Add(lb);
            var value = WpfTheme.T("—", 11.5, WpfTheme.Text1);
            value.Margin = new Thickness(0, 0, 0, 5);
            value.SetValue(Grid.RowProperty, row);
            value.SetValue(Grid.ColumnProperty, 1);
            grid.Children.Add(value);
            return value;
        }

        private void RefreshDrawings()
        {
            if (_dg == null) return;
            var rows = _data.Drawings();
            var view = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                var d = new Dictionary<string, object>(r);
                d["drawingState"] = _data.FileState(ManagerData.S(r["drawing_path"]), ManagerData.S(r["drawing_sha256"]));
                d["_selected"] = _selDrawings.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            _dg.ItemsSource = view;
            RefreshDrawingCount();
            if (view.Count > 0 && _dg.SelectedIndex < 0) _dg.SelectedIndex = 0;
        }

        private void RefreshDrawingCount()
        {
            if (_dSelCount == null) return;
            ReconcileSelection(_dg, _selDrawings, _dSelCount, _dAll, _dBatch);
            var d = _dg.SelectedItem as Dictionary<string, object>;
            if (d == null)
            {
                SetDrawingDetail("—", "—", "—", "（请选择模板）");
                return;
            }
            _dDetailId = Convert.ToInt64(d["id"]);
            var detail = _data.TemplateSyncDetail(_dDetailId);
            if (detail == null)
            {
                SetDrawingDetail("—", "—", "—", "（该模板没有同步记录）");
                return;
            }
            string no = ManagerData.S(detail["drawing_no"]);
            string time = ManagerData.S(detail["ended_at"]);
            string state = ManagerData.S(d["_syncState"]);
            string json = "--- drawing_sync_json ---\n" + Pretty(detail["drawing_sync_json"] as string) + "\n\n" +
                          "--- sync_result_json ---\n" + Pretty(detail["sync_result_json"] as string);
            SetDrawingDetail(no, time, state, json);
        }

        private void SetDrawingDetail(string no, string time, string state, string json)
        {
            _dDetailNo.Text = string.IsNullOrEmpty(no) ? "—" : no;
            _dDetailTime.Text = string.IsNullOrEmpty(time) ? "—" : time;
            _dDetailState.Text = string.IsNullOrEmpty(state) ? "—" : state;
            WpfTheme.ToolTip(_dDetailNo, _dDetailNo.Text);
            WpfTheme.ToolTip(_dDetailTime, _dDetailTime.Text);
            WpfTheme.ToolTip(_dDetailState, _dDetailState.Text);
            _jsonBox.Text = json;
        }

        private static string Pretty(string json)
        {
            if (string.IsNullOrEmpty(json)) return "(空)";
            try
            {
                var obj = DirectJson.ParseAny(json);
                return DirectJson.Stringify(obj);
            }
            catch (Exception) { return json; }
        }

        private void BatchDrawingVerify(object s, RoutedEventArgs e)
        { RefreshDrawings(); Status("已重新校验图纸文件状态"); }
        private void BatchDrawingRepairSha(object s, RoutedEventArgs e)
        {
            if (_selDrawings.Count == 0) { Status("请先勾选台账记录"); return; }
            int n = 0; foreach (long id in _selDrawings) n += _data.RepairSha(id);
            Status("已修复 " + n + " 个 SHA256"); RefreshDrawings();
        }
        private void BatchDrawingClearPath(object s, RoutedEventArgs e)
        {
            if (_selDrawings.Count == 0) { Status("请先勾选台账记录"); return; }
            if (!Confirm("清理失效图纸路径",
                    "将清空选中的 " + _selDrawings.Count + " 个模板的图纸路径与 SHA256（磁盘文件保留）。确定继续吗？")) return;
            foreach (long id in _selDrawings) _data.ClearDrawingPath(id);
            Status("已清理 " + _selDrawings.Count + " 条图纸路径"); _selDrawings.Clear(); RefreshDrawings();
        }

        // ======================================================= 分类管理 ==
        private DataGrid _cg;
        private TextBlock _cSelCount;
        private CheckBox _cAll;
        private TextBox _cCode, _cName;
        private long _cEditId;
        private bool _cNewMode;

        private UIElement CategoryView()
        {
            var sp = new StackPanel();
            var batch = new Border { Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 0, 10) };
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            _cBatch = bar;
            var all = new CheckBox { Content = "全选", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _cAll = all;
            all.Checked += delegate { if (_suppressAll) return; SetGridSelection(_cg, _selCategories, true, _cSelCount, _cAll, _cBatch); };
            all.Unchecked += delegate { if (_suppressAll) return; SetGridSelection(_cg, _selCategories, false, _cSelCount, _cAll, _cBatch); };
            bar.Children.Add(all);
            _cSelCount = WpfTheme.T("已选 0", 11.5, WpfTheme.Text2).WithMargin(new Thickness(12, 0, 12, 0));
            bar.Children.Add(_cSelCount);
            bar.Children.Add(BatchBtn("上移", BatchCategoryUp));
            bar.Children.Add(BatchBtn("下移", BatchCategoryDown).WithMargin(new Thickness(6, 0, 0, 0)));
            bar.Children.Add(BatchBtn("批量删除", BatchCategoryDelete, true).WithMargin(new Thickness(6, 0, 0, 0)));
            WpfTheme.ToolTip(bar.Children[bar.Children.Count - 1], "仅删除没有模板引用的分类");
            batch.Child = bar;
            sp.Children.Add(batch);

            _cg = NewGrid();
            _cg.Columns.Add(CheckCol());
            _cg.Columns.Add(Cell("编码", "[code]", 0.7, 90));
            _cg.Columns.Add(Cell("分类名称", "[name]", 1.4, 140));
            _cg.Columns.Add(Cell("排序", "[sort_order]", 0.5, 64));
            _cg.Columns.Add(Cell("模板数", "[template_count]", 0.5, 70));
            _cg.SelectionChanged += delegate
            {
                if (_cNewMode && _cg.SelectedItem != null) _cNewMode = false;
                RefreshCategoryCount();
            };

            var editor = new StackPanel();
            editor.Children.Add(WpfTheme.T("分类编辑", 13, WpfTheme.Text1, FontWeights.SemiBold)
                .WithMargin(new Thickness(0, 0, 0, 10)));
            editor.Children.Add(WpfTheme.T("编码", 11, WpfTheme.Text2).WithMargin(new Thickness(0, 0, 0, 3)));
            _cCode = WpfTheme.Input("").WithMargin(new Thickness(0, 0, 0, 9));
            editor.Children.Add(_cCode);
            editor.Children.Add(WpfTheme.T("名称", 11, WpfTheme.Text2).WithMargin(new Thickness(0, 0, 0, 3)));
            _cName = WpfTheme.Input("").WithMargin(new Thickness(0, 0, 0, 9));
            editor.Children.Add(_cName);
            var eb = new StackPanel { Orientation = Orientation.Horizontal };
            eb.Children.Add(WpfTheme.B("新建", WpfTheme.ButtonKind.Secondary, CategoryNew, null, null, 30));
            eb.Children.Add(WpfTheme.B("保存", WpfTheme.ButtonKind.Primary, CategorySave, null, null, 30)
                .WithMargin(new Thickness(6, 0, 0, 0)));
            eb.Children.Add(WpfTheme.B("删除", WpfTheme.ButtonKind.Danger, CategoryDelete, null, null, 30)
                .WithMargin(new Thickness(6, 0, 0, 0)));
            editor.Children.Add(eb);
            var ebView = new Border { Background = WpfTheme.Surface, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Child = editor };
            sp.Children.Add(MakeSplit(_cg, ebView));

            RefreshCategories();
            return Section("分类管理", sp);
        }

        private void RefreshCategories()
        {
            if (_cg == null) return;
            var rows = _data.Categories();
            var view = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                var d = new Dictionary<string, object>(r);
                d["_selected"] = _selCategories.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            _cg.ItemsSource = view;
            RefreshCategoryCount();
            if (view.Count > 0 && _cg.SelectedIndex < 0) _cg.SelectedIndex = 0;
        }

        private void RefreshCategoryCount()
        {
            if (_cSelCount == null) return;
            ReconcileSelection(_cg, _selCategories, _cSelCount, _cAll, _cBatch);
            // 新建模式：清空输入框后不能被表格当前行回填，否则“新建”会变成编辑原行。
            if (_cNewMode) return;
            var d = _cg.SelectedItem as Dictionary<string, object>;
            if (d == null) return;
            _cEditId = Convert.ToInt64(d["id"]);
            _cCode.Text = ManagerData.S(d["code"]);
            _cName.Text = ManagerData.S(d["name"]);
        }

        private void CategoryNew(object s, RoutedEventArgs e)
        {
            _cNewMode = true;
            _cEditId = 0;
            _cCode.Text = "";
            _cName.Text = "";
            _suppressAll = true;
            _cg.SelectedIndex = -1;
            _suppressAll = false;
            _cCode.Focus();
            Status("新建分类：填写编码与名称后点「保存」；点表格行可返回编辑");
        }

        private void CategorySave(object s, RoutedEventArgs e)
        {
            string code = _cCode.Text.Trim();
            string name = _cName.Text.Trim();
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            {
                Status("保存失败：编码与名称不能为空");
                return;
            }
            try
            {
                int sort = 1;
                if (_cEditId > 0)
                {
                    var row = _data.Categories().FirstOrDefault(c => Convert.ToInt64(c["id"]) == _cEditId);
                    if (row != null) sort = Convert.ToInt32(row["sort_order"]);
                }
                else
                {
                    var all = _data.Categories();
                    sort = all.Count == 0 ? 1 : all.Max(c => Convert.ToInt32(c["sort_order"])) + 1;
                }
                _data.SaveCategory(_cEditId, code, name, sort);
                _cNewMode = false;
                Status("已" + (_cEditId > 0 ? "更新" : "新建") + "分类：" + name);
                RefreshCategories();
            }
            catch (Exception exc) { Status("保存失败：" + exc.Message); }
        }

        private void CategoryDelete(object s, RoutedEventArgs e)
        {
            if (_cEditId <= 0) { Status("请先选择分类"); return; }
            if (!Confirm("删除分类", "将删除分类「" + _cName.Text.Trim() + "」。确定继续吗？")) return;
            try { _data.DeleteCategory(_cEditId); _cNewMode = false; Status("已删除分类"); RefreshCategories(); }
            catch (Exception exc) { Status("删除失败：" + exc.Message); }
        }

        private void BatchCategoryUp(object s, RoutedEventArgs e) { BatchMoveCategory(-1); }
        private void BatchCategoryDown(object s, RoutedEventArgs e) { BatchMoveCategory(1); }
        private void BatchMoveCategory(int delta)
        {
            if (_selCategories.Count == 0) { Status("请先勾选分类"); return; }
            foreach (long id in _selCategories) _data.MoveCategory(id, delta);
            Status("已调整 " + _selCategories.Count + " 个分类的排序"); RefreshCategories();
        }

        private void BatchCategoryDelete(object s, RoutedEventArgs e)
        {
            if (_selCategories.Count == 0) { Status("请先勾选分类"); return; }
            if (!Confirm("批量删除分类", "将删除选中的 " + _selCategories.Count + " 个分类（有模板引用的分类会被跳过）。确定继续吗？")) return;
            int n = 0;
            foreach (long id in _selCategories)
            {
                try { _data.DeleteCategory(id); n++; }
                catch (Exception) { }
            }
            Status("已删除 " + n + " 个分类"); _selCategories.Clear(); _cNewMode = false; RefreshCategories();
        }

        // ======================================================= 模板源 ==
        private DataGrid _sg;
        private TextBlock _sSelCount;
        private CheckBox _sAll;

        private UIElement SourceView()
        {
            var sp = new StackPanel();
            var batch = new Border { Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 0, 10) };
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            _sBatch = bar;
            var all = new CheckBox { Content = "全选", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _sAll = all;
            all.Checked += delegate { if (_suppressAll) return; SetGridSelection(_sg, _selSources, true, _sSelCount, _sAll, _sBatch); };
            all.Unchecked += delegate { if (_suppressAll) return; SetGridSelection(_sg, _selSources, false, _sSelCount, _sAll, _sBatch); };
            bar.Children.Add(all);
            _sSelCount = WpfTheme.T("已选 0", 11.5, WpfTheme.Text2).WithMargin(new Thickness(12, 0, 12, 0));
            bar.Children.Add(_sSelCount);
            bar.Children.Add(BatchBtn("路径校验", BatchSourceVerify, false, true));
            bar.Children.Add(BatchBtn("批量移除", BatchSourceDelete, true).WithMargin(new Thickness(6, 0, 0, 0)));
            WpfTheme.ToolTip(bar.Children[bar.Children.Count - 1], "只移除模板源登记，不删除源目录中的文件；被引用的源会被拒绝");
            batch.Child = bar;
            sp.Children.Add(batch);

            _sg = NewGrid();
            _sg.Columns.Add(CheckCol());
            _sg.Columns.Add(Cell("编码", "[code]", 0.6, 84));
            _sg.Columns.Add(Cell("源名称", "[label]", 0.9, 120));
            _sg.Columns.Add(Cell("来源路径", "[root_path]", 2.0, 190));
            _sg.Columns.Add(Cell("模板数", "[templates]", 0.5, 64));
            _sg.Columns.Add(Cell("说明", "[note]", 1.1, 110));
            _sg.SelectionChanged += delegate { RefreshSourceCount(); };
            _sg.LoadingRow += delegate(object sender, DataGridRowEventArgs e)
            {
                var d = e.Row.Item as Dictionary<string, object>;
                if (d == null) return;
                e.Row.ToolTip = ManagerData.S(d["label"]) + "\n路径：" + ManagerData.S(d["root_path"]) +
                    "\n说明：" + (string.IsNullOrEmpty(ManagerData.S(d["note"])) ? "—" : ManagerData.S(d["note"]));
            };
            sp.Children.Add(_sg);

            var addBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            addBar.Children.Add(WpfTheme.B("新增模板源", WpfTheme.ButtonKind.Primary, SourceAdd, "\uE710", null, 32));
            addBar.Children.Add(WpfTheme.B("编辑选中", WpfTheme.ButtonKind.Secondary, SourceEdit, "\uE70F", null, 32)
                .WithMargin(new Thickness(8, 0, 0, 0)));
            sp.Children.Add(addBar);

            RefreshSources();
            return Section("模板源（导入来源路径）", sp);
        }

        private void RefreshSources()
        {
            if (_sg == null) return;
            var rows = _data.Sources();
            var view = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                var d = new Dictionary<string, object>(r);
                d["_selected"] = _selSources.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            _sg.ItemsSource = view;
            RefreshSourceCount();
            if (view.Count > 0 && _sg.SelectedIndex < 0) _sg.SelectedIndex = 0;
        }

        private void RefreshSourceCount()
        {
            if (_sSelCount == null) return;
            ReconcileSelection(_sg, _selSources, _sSelCount, _sAll, _sBatch);
        }

        private void BatchSourceVerify(object s, RoutedEventArgs e)
        {
            int ok = 0, bad = 0;
            foreach (var row in _data.Sources())
            {
                string p = ManagerData.S(row["root_path"]);
                if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p)) ok++; else bad++;
            }
            Status("模板源路径校验：" + ok + " 个有效，" + bad + " 个无效");
        }

        private void BatchSourceDelete(object s, RoutedEventArgs e)
        {
            if (_selSources.Count == 0) { Status("请先勾选模板源"); return; }
            if (!Confirm("批量移除模板源",
                    "将移除选中的 " + _selSources.Count + " 个模板源登记（不删除源目录文件）。\n" +
                    "仍被模板引用的源不会移除。确定继续吗？")) return;
            int n = 0;
            foreach (long id in _selSources)
            {
                if (_data.TemplateCountForSource(id) > 0) continue;
                try { _data.DeleteSource(id); n++; }
                catch (Exception) { }
            }
            Status("已移除 " + n + " 个模板源"); _selSources.Clear(); RefreshSources();
        }

        private void SourceAdd(object s, RoutedEventArgs e)
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择模板源目录" };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            string label = Path.GetFileName(dlg.SelectedPath.TrimEnd(Path.DirectorySeparatorChar));
            try
            {
                _data.AddSource(label, dlg.SelectedPath, "");
                Status("已新增模板源：" + label); RefreshSources();
            }
            catch (Exception exc) { Status("新增失败：" + exc.Message); }
        }

        private void SourceEdit(object s, RoutedEventArgs e)
        {
            var d = _sg.SelectedItem as Dictionary<string, object>;
            if (d == null) { Status("请先选择模板源"); return; }
            var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "选择新的模板源目录" };
            string cur = ManagerData.S(d["root_path"]);
            if (Directory.Exists(cur)) dlg.SelectedPath = cur;
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            try
            {
                _data.UpdateSource(Convert.ToInt64(d["id"]), ManagerData.S(d["label"]), dlg.SelectedPath, ManagerData.S(d["note"]));
                Status("已更新模板源路径"); RefreshSources();
            }
            catch (Exception exc) { Status("更新失败：" + exc.Message); }
        }
    }
}
