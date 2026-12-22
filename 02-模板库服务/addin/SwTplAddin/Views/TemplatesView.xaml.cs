using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SwTplAddin
{
    /// <summary>
    /// 模板管理分区：布局在 TemplatesView.xaml，这里只做数据填充与交互。
    /// 通过构造函数注入 ManagerData、状态回调与共享选择集，保持与主窗口的 smoke 契约。
    /// </summary>
    public partial class TemplatesView : UserControl
    {
        private readonly ManagerData _data;
        private readonly Action<string> _status;
        private readonly HashSet<long> _sel;
        private string _search = "";
        private long _filterCategory;
        private string _importDrawingInfo = "";
        private string _importLinkInfo = "";
        private bool _suppressAll;

        public TemplatesView(ManagerData data, Action<string> status, HashSet<long> selection)
        {
            _data = data;
            _status = status;
            _sel = selection ?? new HashSet<long>();
            InitializeComponent();

            var cats = new List<CategoryOpt> { new CategoryOpt(0, "全部分类") };
            foreach (var c in _data.Categories())
                cats.Add(new CategoryOpt(Convert.ToInt64(c["id"]), ManagerData.S(c["name"])));
            CategoryFilter.ItemsSource = cats;
            CategoryFilter.SelectedIndex = 0;

            InsCategory.ItemsSource = BuildCategoryOptionsForInspector();
            InsCategory.SelectedIndex = 0;
            InsStatus.ItemsSource = new List<StatusOpt> {
                new StatusOpt("draft", "草稿"), new StatusOpt("active", "启用"), new StatusOpt("retired", "停用")
            };
            InsStatus.SelectedIndex = 0;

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
            var table = TemplateGrid;
            var inspector = (FrameworkElement)Split.Children[1];
            if (wide)
            {
                Split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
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

        private List<CategoryOpt> BuildCategoryOptionsForInspector()
        {
            var opts = new List<CategoryOpt> { new CategoryOpt(0, "未分类") };
            foreach (var c in _data.Categories())
                opts.Add(new CategoryOpt(Convert.ToInt64(c["id"]), ManagerData.S(c["name"])));
            return opts;
        }

        // ---------- smoke / 对外驱动面 ----------
        public DataGrid GridView { get { return TemplateGrid; } }
        public ComboBox InspectorCategory { get { return InsCategory; } }
        public ComboBox InspectorStatus { get { return InsStatus; } }
        public bool HasCheckColumn { get { return TemplateGrid.Columns.Count > 0 && TemplateGrid.Columns[0] is DataGridTemplateColumn; } }
        public int SelectedCount { get { return _sel.Count; } }
        public string TopSummary
        {
            get { return (SelCount == null ? "" : SelCount.Text) + "|" + (AllCheck != null && AllCheck.IsChecked == true ? "1" : "0"); }
        }

        public void SelectAll() { SetGridSelection(true); }
        public string ImportWithDrawing(string model, string drawing) { return DoImport(model, drawing); }
        public string LastImportLinkInfo { get { return _importLinkInfo; } }
        public void Refresh() { RefreshTemplates(); }

        /// <summary>导入后定位到新模板行，右侧检查器随之显示该模板资料。</summary>
        public bool SelectTemplateByCode(string code)
        {
            for (int i = 0; i < TemplateGrid.Items.Count; i++)
            {
                var d = TemplateGrid.Items[i] as Dictionary<string, object>;
                if (d == null || ManagerData.S(d["code"]) != code) continue;
                TemplateGrid.SelectedIndex = i;
                TemplateGrid.ScrollIntoView(d);
                return true;
            }
            return false;
        }

        // ---------- 数据 ----------
        private void RefreshTemplates()
        {
            var rows = _data.Templates(_search, _filterCategory, 0, 0);
            var view = new List<Dictionary<string, object>>();
            foreach (var r in rows)
            {
                var d = new Dictionary<string, object>(r);
                d["source"] = ManagerData.SourceDisplay(r);
                d["statusText"] = ManagerData.StatusText(ManagerData.S(r["status"]));
                d["params"] = ManagerData.S(r["params"]);
                d["modelState"] = _data.FileState(ManagerData.S(r["model_path"]), ManagerData.S(r["model_sha256"]));
                d["drawingState"] = _data.FileState(ManagerData.S(r["drawing_path"]), ManagerData.S(r["drawing_sha256"]));
                d["thumbState"] = _data.ThumbState(ManagerData.S(r["thumbnail_path"]));
                d["fileState"] = CompactFileState(ManagerData.S(d["modelState"]), ManagerData.S(d["drawingState"]), ManagerData.S(d["thumbState"]));
                d["_selected"] = _sel.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            TemplateGrid.ItemsSource = view;
            ReconcileSelection();
            if (view.Count > 0 && TemplateGrid.SelectedIndex < 0) TemplateGrid.SelectedIndex = 0;
        }

        private static string CompactFileState(string model, string drawing, string thumb)
        {
            Func<string, string> mark = delegate(string s)
            {
                if (s == "有效" || s == "有") return "✓";
                if (s == "无") return "—";
                return "!";
            };
            string result = "模" + mark(model) + " 图" + mark(drawing) + " 缩" + mark(thumb);
            return (model == "有效" && drawing == "有效") ? "模✓ 图✓ 缩" + mark(thumb) : result;
        }

        private void ReconcileSelection()
        {
            _sel.Clear();
            foreach (object item in TemplateGrid.Items)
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
            SelCount.Text = "已选 " + _sel.Count + " / " + TemplateGrid.Items.Count;
            if (!_suppressAll)
            {
                _suppressAll = true;
                AllCheck.IsChecked = TemplateGrid.Items.Count > 0 && _sel.Count == TemplateGrid.Items.Count;
                _suppressAll = false;
            }
            SetBatchEnabled(_sel.Count > 0);
        }

        private void SetGridSelection(bool value)
        {
            foreach (object item in TemplateGrid.Items)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                d["_selected"] = value;
                long id = RowId(item);
                if (id <= 0) continue;
                if (value) _sel.Add(id); else _sel.Remove(id);
            }
            TemplateGrid.Items.Refresh();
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
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        { _search = SearchBox.Text; RefreshTemplates(); }

        private void CategoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var o = CategoryFilter.SelectedItem as CategoryOpt;
            _filterCategory = o == null ? 0 : o.Id;
            RefreshTemplates();
        }

        private void AllCheck_Checked(object sender, RoutedEventArgs e)
        { if (!_suppressAll) SetGridSelection(true); }
        private void AllCheck_Unchecked(object sender, RoutedEventArgs e)
        { if (!_suppressAll) SetGridSelection(false); }

        /// <summary>行首勾选框绑定写回字典后，同步上方批量条的已选计数、全选状态与按钮可用性。</summary>
        private void RowCheck_Toggled(object sender, RoutedEventArgs e) { ReconcileSelection(); }

        private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ReconcileSelection();
            var d = TemplateGrid.SelectedItem as Dictionary<string, object>;
            if (d != null) FillInspector(d);
        }

        private void Grid_LoadingRow(object sender, DataGridRowEventArgs e)
        {
            var d = e.Row.Item as Dictionary<string, object>;
            if (d == null) return;
            e.Row.ToolTip = ManagerData.S(d["code"]) + "  " + ManagerData.S(d["name"]) + "\n" +
                "模板源：" + ManagerData.S(d["source"]) + "；参数：" + ManagerData.S(d["params"]) + "\n" +
                "文件：模型 " + ManagerData.S(d["modelState"]) + " / 图纸 " + ManagerData.S(d["drawingState"]) +
                " / 缩略图 " + ManagerData.S(d["thumbState"]);
        }

        private void BatchActive_Click(object sender, RoutedEventArgs e) { BatchSetStatus("active"); }
        private void BatchRetired_Click(object sender, RoutedEventArgs e) { BatchSetStatus("retired"); }
        private void BatchSetStatus(string status)
        {
            if (_sel.Count == 0) { _status("请先勾选模板"); return; }
            int n = _sel.Count;
            foreach (long id in _sel) _data.SetTemplateStatus(id, status);
            RefreshTemplates();
            _status("已批量" + (status == "active" ? "启用" : "停用") + " " + n + " 个模板");
        }

        private void BatchVerify_Click(object sender, RoutedEventArgs e)
        { RefreshTemplates(); _status("已重新校验 " + TemplateGrid.Items.Count + " 个模板的文件状态"); }

        private void BatchRepairSha_Click(object sender, RoutedEventArgs e)
        {
            if (_sel.Count == 0) { _status("请先勾选模板"); return; }
            int n = 0;
            foreach (long id in _sel) n += _data.RepairSha(id);
            _status("已修复 " + n + " 个 SHA256");
            RefreshTemplates();
        }

        private void BatchDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_sel.Count == 0) { _status("请先勾选模板"); return; }
            var box = new TplMessageWindowProxy();
            if (!box.Confirm("批量删除模板记录",
                    "将删除选中的 " + _sel.Count + " 个模板的台账记录及其参数、截图、会话记录。\n" +
                    "template_lib 中的模型/图纸文件不会被删除。确定继续吗？")) return;
            int n = _sel.Count;
            foreach (long id in _sel) _data.DeleteTemplate(id);
            _status("已删除 " + n + " 个模板记录（库文件保留）");
            _sel.Clear(); RefreshTemplates();
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择要导入的 SolidWorks 零件",
                Filter = "SolidWorks 零件 (*.SLDPRT)|*.SLDPRT",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (dlg.ShowDialog() != true) return;
            string model = dlg.FileName;
            string drawing = null;
            var box = new TplMessageWindowProxy();
            if (box.Confirm("导入模板", "是否同时导入对应的工程图（.SLDDRW）？"))
            {
                var dd = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择对应的工程图", Filter = "SolidWorks 工程图 (*.SLDDRW)|*.SLDDRW",
                    InitialDirectory = Path.GetDirectoryName(model)
                };
                if (dd.ShowDialog() == true) drawing = dd.FileName;
            }
            try
            {
                string code = DoImport(model, drawing);
                RefreshTemplates();
                bool located = SelectTemplateByCode(code);
                _status("已导入模板：" + code + "；图纸：" + _importDrawingInfo +
                        "；" + _importLinkInfo + (located ? "" : "；当前搜索/分类筛选未显示该模板"));
            }
            catch (Exception exc)
            {
                _status("导入失败：" + exc.Message);
                TplDialog.Show(null, "导入模板", exc);
            }
        }

        private void LinkDimensions_Click(object sender, RoutedEventArgs e)
        {
            var row = TemplateGrid.SelectedItem as Dictionary<string, object>;
            if (row == null) { _status("请先选择要关联尺寸的模板"); return; }
            string code = ManagerData.S(row["code"]);
            try
            {
                _status("正在分析尺寸：" + code + "…（SolidWorks 可能短暂无响应）");
                using (var service = new TplDirectService())
                {
                    var result = service.LinkTemplateParams(code);
                    _status("尺寸分析完成：" + code + " · " +
                            Convert.ToString(result["dimensions"], CultureInfo.InvariantCulture) + " 项尺寸，关键参数 " +
                            Convert.ToString(result["key_params"], CultureInfo.InvariantCulture) + " 个");
                }
                RefreshTemplates();
            }
            catch (Exception exc)
            {
                _status("尺寸分析失败：" + code + "：" + exc.Message);
                TplDialog.Show(null, "关联尺寸", exc);
            }
        }

        private string DoImport(string model, string drawing)
        {
            string sourceRoot = ResolveImportRoot();
            string code = Path.GetFileNameWithoutExtension(model);
            if (string.IsNullOrWhiteSpace(code))
                throw new InvalidOperationException("无法从文件名确定模板编码：" + model);

            bool drawingCopied = false;
            string drawingRel = null, drawingSha = null;
            string now = ManagerData.Now();
            string summary = "导入：" + Path.GetFileName(model);
            using (var db = new DirectDb(_data.Config.DbPath))
            {
                // 同名模板已存在时追加时间戳，保证每次导入都生成新记录，不能静默忽略。
                if (db.One("SELECT id FROM template WHERE code=@p0", code) != null)
                    code = code + "_" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

                string destDir = Path.Combine(sourceRoot, "parts", code);
                Directory.CreateDirectory(destDir);
                string destModel = Path.Combine(destDir, code + ".SLDPRT");
                File.Copy(model, destModel, true);
                string modelRel = _data.ToStoredPath(destModel);
                string modelSha = ManagerData.Sha256(destModel);

                if (!string.IsNullOrEmpty(drawing))
                {
                    if (!File.Exists(drawing))
                        throw new FileNotFoundException("所选图纸文件不存在：" + drawing, drawing);
                    string destDrawing = Path.Combine(destDir, code + ".SLDDRW");
                    File.Copy(drawing, destDrawing, true);
                    drawingRel = _data.ToStoredPath(destDrawing);
                    drawingSha = ManagerData.Sha256(destDrawing);
                    drawingCopied = true;
                }

                db.Execute("INSERT INTO template (code, name, category_id, kind, param_level, model_path, " +
                    "model_sha256, summary, status, source_path, created_at, updated_at, drawing_path, drawing_sha256) " +
                    "VALUES (@p0, @p0, (SELECT id FROM category ORDER BY sort_order, name LIMIT 1), " +
                    "'part', 'basic', @p1, @p2, @p3, @p4, @p5, @p6, @p6, @p7, @p8)",
                    code, modelRel, modelSha, summary, "draft", model, now, drawingRel, drawingSha);
            }
            _importDrawingInfo = drawingCopied ? "图纸已关联" : "未选择图纸";
            // 导入后自动分析模型尺寸并建立参数关联（步骤2 改尺寸直接有参数）。
            // 无 SolidWorks 或零件打不开时降级保留 basic，状态栏提示可重试。
            _importLinkInfo = "";
            _status("已导入模板：" + code + "，正在自动关联尺寸…");
            Cursor previousCursor = Mouse.OverrideCursor;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
                using (var service = new TplDirectService())
                {
                    var linked = service.LinkTemplateParams(code);
                    int dims = DirectJson.Int(linked, "dimensions", 0);
                    int keys = DirectJson.Int(linked, "key_params", 0);
                    _importLinkInfo = dims > 0
                        ? "尺寸已自动关联 " + dims + " 项（关键参数 " + keys + " 个）"
                        : "尺寸分析 0 项（未识别到可驱动尺寸，保留基础模式）";
                }
            }
            catch (Exception exc)
            {
                _importLinkInfo = "尺寸关联未完成（" + exc.Message + "）；可在列表选中该模板后点「关联尺寸」重试";
            }
            finally
            {
                Mouse.OverrideCursor = previousCursor;
            }
            return code;
        }

        private string ResolveImportRoot()
        {
            var sources = _data.Sources();
            if (sources.Count == 0) throw new InvalidOperationException("没有可用的模板源，请先在「模板源」添加。");
            Dictionary<string, object> target = null;
            foreach (var s in sources)
                if (ManagerData.S(s["code"]) == "DEFAULT") { target = s; break; }
            if (target == null) target = sources[0];
            string sourceRoot = ManagerData.S(target["root_path"]);
            if (string.IsNullOrWhiteSpace(sourceRoot) || !Directory.Exists(sourceRoot))
                throw new InvalidOperationException("模板源目录不存在：" + sourceRoot);
            return Path.GetFullPath(sourceRoot);
        }

        // ---------- 检查器 ----------
        private long _insId;

        private void FillInspector(Dictionary<string, object> d)
        {
            _insId = Convert.ToInt64(d["id"]);
            InsCode.Text = ManagerData.S(d["code"]);
            InsName.Text = ManagerData.S(d["name"]);
            InsSummary.Text = ManagerData.S(d["summary"]);
            InsModel.Text = ManagerData.S(d["model_path"]);
            InsDrawing.Text = ManagerData.S(d["drawing_path"]);
            long catId = d.ContainsKey("category_id") && d["category_id"] != null && d["category_id"] != DBNull.Value
                ? Convert.ToInt64(d["category_id"]) : 0;
            SelectComboById(InsCategory, catId);
            SelectComboByCode(InsStatus, ManagerData.S(d["status"]));
            WpfTheme.ToolTip(InsSummary, string.IsNullOrEmpty(InsSummary.Text) ? "摘要" : InsSummary.Text);
            WpfTheme.ToolTip(InsModel, string.IsNullOrEmpty(InsModel.Text) ? "模型路径" : InsModel.Text);
            WpfTheme.ToolTip(InsDrawing, string.IsNullOrEmpty(InsDrawing.Text) ? "图纸路径" : InsDrawing.Text);
        }

        private static void SelectComboById(ComboBox cb, long id)
        {
            for (int i = 0; i < cb.Items.Count; i++)
            {
                var o = cb.Items[i] as CategoryOpt;
                if (o != null && o.Id == id) { cb.SelectedIndex = i; return; }
            }
        }

        private static void SelectComboByCode(ComboBox cb, string code)
        {
            for (int i = 0; i < cb.Items.Count; i++)
            {
                var o = cb.Items[i] as StatusOpt;
                if (o != null && o.Code == code) { cb.SelectedIndex = i; return; }
            }
        }

        private void SaveInspector_Click(object sender, RoutedEventArgs e)
        {
            if (_insId <= 0) { _status("请先选择模板"); return; }
            try
            {
                string modelRel, drawingRel, error;
                if (!_data.TryRelative(InsModel.Text.Trim(), out modelRel, out error))
                    throw new InvalidOperationException("模型路径无效：" + error);
                if (!_data.TryRelative(InsDrawing.Text.Trim(), out drawingRel, out error))
                    throw new InvalidOperationException("图纸路径无效：" + error);
                var cat = InsCategory.SelectedItem as CategoryOpt;
                long catId = cat == null ? 0 : cat.Id;
                var st = InsStatus.SelectedItem as StatusOpt;
                string status = st == null ? "draft" : st.Code;
                using (var db = new DirectDb(_data.Config.DbPath))
                {
                    db.Execute("UPDATE template SET code=@p0, name=@p1, summary=@p2, model_path=@p3, drawing_path=@p4, " +
                        "category_id=@p5, status=@p6, updated_at=@p7 WHERE id=@p8",
                        InsCode.Text.Trim(), InsName.Text.Trim(),
                        string.IsNullOrEmpty(InsSummary.Text) ? null : InsSummary.Text.Trim(),
                        modelRel, string.IsNullOrEmpty(drawingRel) ? null : drawingRel,
                        catId, status, ManagerData.Now(), _insId);
                }
                _status("已保存模板资料：" + InsCode.Text.Trim() +
                        "；分类：" + (cat == null ? "未分类" : cat.Name) + "；状态：" + status);
                RefreshTemplates();
            }
            catch (Exception exc) { _status("保存失败：" + exc.Message); }
        }
    }

    /// <summary>确认窗代理：转发到 XAML 弹窗，供分区 code-behind 复用。</summary>
    internal sealed class TplMessageWindowProxy
    {
        public bool Confirm(string title, string message)
        {
            return TplMessageWindow.Confirm(null, title, message);
        }
    }
}
