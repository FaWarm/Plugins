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
        // ======================================================= 模板管理 ==
        private DataGrid _tg;
        private TextBlock _tSelCount;
        private CheckBox _tAll;
        private string _importDrawingInfo = "";

        private UIElement TemplatesView()
        {
            var sp = new StackPanel();

            // 工具条
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var search = WpfTheme.Input(_search, "按编码或名称搜索");
            search.Width = 200;
            search.TextChanged += delegate { _search = search.Text; RefreshTemplates(); };
            tools.Children.Add(search);
            var catBox = new ComboBox { Width = 120, Margin = new Thickness(8, 0, 0, 0), Height = 32,
                FontFamily = new FontFamily(WpfTheme.FontName), FontSize = 12 };
            var cats = new List<CategoryOpt> { new CategoryOpt(0, "全部分类") };
            foreach (var c in _data.Categories())
                cats.Add(new CategoryOpt(Convert.ToInt64(c["id"]), ManagerData.S(c["name"])));
            catBox.ItemsSource = cats;
            catBox.SelectedIndex = 0;
            catBox.SelectionChanged += delegate
            {
                var o = catBox.SelectedItem as CategoryOpt;
                _filterCategory = o == null ? 0 : o.Id;
                RefreshTemplates();
            };
            tools.Children.Add(catBox);
            tools.Children.Add(WpfTheme.B("导入", WpfTheme.ButtonKind.Primary, ImportTemplate, "\uE8E5", null, 32)
                .WithMargin(new Thickness(8, 0, 0, 0)));
            sp.Children.Add(tools);

            // 批量条
            var batch = new Border { Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 0, 8) };
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            _tBatch = bar;
            _tAll = new CheckBox { Content = "全选", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _tAll.Checked += delegate { if (_suppressAll) return; SetGridSelection(_tg, _selTemplates, true, _tSelCount, _tAll, _tBatch); };
            _tAll.Unchecked += delegate { if (_suppressAll) return; SetGridSelection(_tg, _selTemplates, false, _tSelCount, _tAll, _tBatch); };
            bar.Children.Add(_tAll);
            _tSelCount = WpfTheme.T("已选 0", 11.5, WpfTheme.Text2).WithMargin(new Thickness(12, 0, 12, 0));
            bar.Children.Add(_tSelCount);
            bar.Children.Add(BatchBtn("批量启用", BatchTemplateActive));
            bar.Children.Add(BatchBtn("批量停用", BatchTemplateRetired));
            bar.Children.Add(BatchBtn("校验文件", BatchTemplateVerify, false, true));
            bar.Children.Add(BatchBtn("修复 SHA", BatchTemplateRepairSha).WithMargin(new Thickness(6, 0, 0, 0)));
            bar.Children.Add(BatchBtn("批量删除", BatchTemplateDelete, true).WithMargin(new Thickness(6, 0, 0, 0)));
            WpfTheme.ToolTip(bar.Children[bar.Children.Count - 1], "只删除台账记录与参数/会话，不删除 template_lib 中的模型与图纸文件");
            batch.Child = bar;
            sp.Children.Add(batch);

            // 表 + 检查器
            _tg = NewGrid();
            _tg.Columns.Add(CheckCol());
            _tg.Columns.Add(Cell("编码", "[code]", 0.9, 100));
            _tg.Columns.Add(Cell("名称", "[name]", 1.4, 120));
            _tg.Columns.Add(Cell("分类", "[category]", 0.6, 70));
            _tg.Columns.Add(Cell("模板源", "[source]", 1.0, 90));
            _tg.Columns.Add(Cell("状态", "[statusText]", 0.5, 56));
            _tg.Columns.Add(Cell("文件", "[fileState]", 0.9, 86));
            _tg.SelectionChanged += delegate { RefreshTemplateCount(); };
            _tg.LoadingRow += delegate(object sender, DataGridRowEventArgs e)
            {
                var d = e.Row.Item as Dictionary<string, object>;
                if (d == null) return;
                e.Row.ToolTip = ManagerData.S(d["code"]) + "  " + ManagerData.S(d["name"]) + "\n" +
                    "模板源：" + ManagerData.S(d["source"]) + "；参数：" + ManagerData.S(d["params"]) + "\n" +
                    "文件：模型 " + ManagerData.S(d["modelState"]) + " / 图纸 " + ManagerData.S(d["drawingState"]) +
                    " / 缩略图 " + ManagerData.S(d["thumbState"]);
            };

            var inspector = BuildTemplateInspector();
            sp.Children.Add(MakeSplit(_tg, inspector));

            sp.Tag = "templates";
            RefreshTemplates();
            return Section("模板管理", sp);
        }

        private Button BatchBtn(string text, RoutedEventHandler onClick, bool danger = false, bool always = false)
        {
            var b = WpfTheme.B(text, danger ? WpfTheme.ButtonKind.Danger : WpfTheme.ButtonKind.Secondary,
                onClick, null, null, 28);
            b.FontSize = 11.5;
            if (always) b.Tag = "always";
            return b;
        }

        private sealed class CategoryOpt
        {
            public long Id { get; private set; }
            public string Name { get; private set; }
            public CategoryOpt(long id, string name) { Id = id; Name = name; }
            public override string ToString() { return Name; }
        }

        private sealed class StatusOpt
        {
            public string Code { get; private set; }
            public string Name { get; private set; }
            public StatusOpt(string code, string name) { Code = code; Name = name; }
            public override string ToString() { return Name; }
        }

        private void RefreshTemplates()
        {
            if (_tg == null) return;
            var rows = _data.Templates(_search, _filterCategory, _sourceMode, _filterSource);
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
                d["_selected"] = _selTemplates.Contains(Convert.ToInt64(r["id"]));
                view.Add(d);
            }
            _tg.ItemsSource = view;
            RefreshTemplateCount();
            if (view.Count > 0 && _tg.SelectedIndex < 0) _tg.SelectedIndex = 0;
        }

        /// <summary>把三类文件状态压成可扫读的短标记；完整状态在行 tooltip 与检查器中。</summary>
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

        private void RefreshTemplateCount()
        {
            if (_tSelCount == null) return;
            ReconcileSelection(_tg, _selTemplates, _tSelCount, _tAll, _tBatch);
            // 检查器跟随当前行
            var d = _tg.SelectedItem as Dictionary<string, object>;
            if (d != null) FillTemplateInspector(d);
        }

        private void BatchTemplateActive(object s, RoutedEventArgs e) { BatchSetStatus("active"); }
        private void BatchTemplateRetired(object s, RoutedEventArgs e) { BatchSetStatus("retired"); }
        private void BatchSetStatus(string status)
        {
            if (_selTemplates.Count == 0) { Status("请先勾选模板"); return; }
            int n = _selTemplates.Count;
            foreach (long id in _selTemplates) _data.SetTemplateStatus(id, status);
            RefreshTemplates();
            Status("已批量" + (status == "active" ? "启用" : "停用") + " " + n + " 个模板");
        }

        private void BatchTemplateVerify(object s, RoutedEventArgs e)
        {
            RefreshTemplates();
            Status("已重新校验 " + (_tg == null ? 0 : _tg.Items.Count) + " 个模板的文件状态");
        }

        private void BatchTemplateRepairSha(object s, RoutedEventArgs e)
        {
            if (_selTemplates.Count == 0) { Status("请先勾选模板"); return; }
            int fixedCount = 0;
            foreach (long id in _selTemplates) fixedCount += _data.RepairSha(id);
            Status("已修复 " + fixedCount + " 个 SHA256");
            RefreshTemplates();
        }

        private void BatchTemplateDelete(object s, RoutedEventArgs e)
        {
            if (_selTemplates.Count == 0) { Status("请先勾选模板"); return; }
            if (!Confirm("批量删除模板记录",
                    "将删除选中的 " + _selTemplates.Count + " 个模板的台账记录及其参数、截图、会话记录。\n" +
                    "template_lib 中的模型/图纸文件不会被删除。确定继续吗？")) return;
            foreach (long id in _selTemplates) _data.DeleteTemplate(id);
            Status("已删除 " + _selTemplates.Count + " 个模板记录（库文件保留）");
            _selTemplates.Clear(); RefreshTemplates();
        }

        private void ImportTemplate(object s, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择要导入的 SolidWorks 零件",
                Filter = "SolidWorks 零件 (*.SLDPRT)|*.SLDPRT",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (dlg.ShowDialog(this) != true) return;
            string model = dlg.FileName;
            string drawing = null;
            if (Confirm("导入模板", "是否同时导入对应的工程图（.SLDDRW）？"))
            {
                var dd = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择对应的工程图", Filter = "SolidWorks 工程图 (*.SLDDRW)|*.SLDDRW",
                    InitialDirectory = Path.GetDirectoryName(model)
                };
                if (dd.ShowDialog(this) == true) drawing = dd.FileName;
            }
            try
            {
                string code = DoImport(model, drawing);
                RefreshTemplates();
                Status("已导入模板：" + code + "；图纸：" + _importDrawingInfo +
                       "；已在台账中可查。尺寸关联可在 SolidWorks 中补齐。");
            }
            catch (Exception exc)
            {
                Status("导入失败：" + exc.Message);
                TplDialog.Show(null, "导入模板", exc);
            }
        }

        private string DoImport(string model, string drawing)
        {
            string sourceRoot = ResolveImportRoot();
            string code = Path.GetFileNameWithoutExtension(model);
            if (string.IsNullOrWhiteSpace(code))
                throw new InvalidOperationException("无法从文件名确定模板编码：" + model);
            string destDir = Path.Combine(sourceRoot, "parts", code);
            Directory.CreateDirectory(destDir);
            string destModel = Path.Combine(destDir, code + ".SLDPRT");
            File.Copy(model, destModel, true);
            string modelRel = _data.ToStoredPath(destModel);
            string modelSha = ManagerData.Sha256(destModel);

            bool drawingCopied = false;
            string drawingRel = null, drawingSha = null;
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

            string now = ManagerData.Now();
            string summary = "导入：" + Path.GetFileName(model);
            using (var db = new DirectDb(_data.Config.DbPath))
            {
                // 先插入记录，再把图纸路径写回同一行。原先在 INSERT 之前 UPDATE，影响 0 行，
                // 导致图纸被复制了但台账里 drawing_path 仍为空、图纸台账看不到该记录。
                db.Execute("INSERT OR IGNORE INTO template (code, name, category_id, kind, param_level, model_path, " +
                    "model_sha256, summary, status, source_path, created_at, updated_at, drawing_path, drawing_sha256) " +
                    "SELECT @p0, @p0, (SELECT id FROM category ORDER BY sort_order, name LIMIT 1), " +
                    "'part', 'basic', @p1, @p2, @p3, 'draft', @p4, @p5, @p5, @p6, @p7 " +
                    "WHERE NOT EXISTS (SELECT 1 FROM template WHERE code=@p0)",
                    code, modelRel, modelSha, summary, model, now, drawingRel, drawingSha);
                // 重复导入同一编码时，同步补齐图纸关联（不覆盖已有关联）。
                if (drawingCopied)
                    db.Execute("UPDATE template SET drawing_path=@p0, drawing_sha256=@p1, updated_at=@p2 " +
                        "WHERE code=@p3 AND (drawing_path IS NULL OR drawing_path='')", drawingRel, drawingSha, now, code);
            }
            _importDrawingInfo = drawingCopied ? "图纸已关联" : "未选择图纸";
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

        // ---------- 模板检查器 ----------
        private TextBox _insCode, _insName, _insSummary, _insModel, _insDrawing;
        private ComboBox _insCategory, _insStatus;
        private long _insId;

        private FrameworkElement BuildTemplateInspector()
        {
            var sp = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var headTitle = WpfTheme.T("模板资料", 13, WpfTheme.Text1, FontWeights.SemiBold);
            headTitle.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(headTitle);
            var save = WpfTheme.B("保存资料", WpfTheme.ButtonKind.Primary, SaveInspector, "\uE74E", null, 28);
            save.SetValue(Grid.ColumnProperty, 1);
            head.Children.Add(save);
            sp.Children.Add(head.WithMargin(new Thickness(0, 0, 0, 10)));
            _insCode = AddInspectorField(sp, "编码");
            _insName = AddInspectorField(sp, "名称");
            sp.Children.Add(WpfTheme.T("分类", 11, WpfTheme.Text2).WithMargin(new Thickness(0, 0, 0, 3)));
            _insCategory = new ComboBox { Height = 30, FontSize = 12,
                FontFamily = new FontFamily(WpfTheme.FontName), Margin = new Thickness(0, 0, 0, 9) };
            var catOpts = new List<CategoryOpt> { new CategoryOpt(0, "未分类") };
            foreach (var c in _data.Categories())
                catOpts.Add(new CategoryOpt(Convert.ToInt64(c["id"]), ManagerData.S(c["name"])));
            _insCategory.ItemsSource = catOpts;
            _insCategory.SelectedIndex = 0;
            sp.Children.Add(_insCategory);
            sp.Children.Add(WpfTheme.T("状态", 11, WpfTheme.Text2).WithMargin(new Thickness(0, 0, 0, 3)));
            _insStatus = new ComboBox { Height = 30, FontSize = 12,
                FontFamily = new FontFamily(WpfTheme.FontName), Margin = new Thickness(0, 0, 0, 9) };
            _insStatus.ItemsSource = new List<StatusOpt> {
                new StatusOpt("draft", "草稿"), new StatusOpt("active", "启用"), new StatusOpt("retired", "停用")
            };
            _insStatus.SelectedIndex = 0;
            sp.Children.Add(_insStatus);
            _insSummary = AddInspectorField(sp, "摘要", true);
            _insModel = AddInspectorField(sp, "模型路径", true);
            _insDrawing = AddInspectorField(sp, "图纸路径", true);
            return new Border { Background = WpfTheme.Surface, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12), Child = new ScrollViewer { Content = sp } };
        }

        private TextBox AddInspectorField(StackPanel sp, string label, bool multiLine = false)
        {
            sp.Children.Add(WpfTheme.T(label, 11, WpfTheme.Text2).WithMargin(new Thickness(0, 0, 0, 3)));
            var box = WpfTheme.Input("", null).WithMargin(new Thickness(0, 0, 0, 9));
            if (multiLine)
            {
                box.AcceptsReturn = true;
                box.TextWrapping = TextWrapping.Wrap;
                box.VerticalContentAlignment = VerticalAlignment.Top;
                box.Height = 52;
            }
            sp.Children.Add(box);
            return box;
        }

        private void FillTemplateInspector(Dictionary<string, object> d)
        {
            if (_insCode == null || d == null) return;
            _insId = Convert.ToInt64(d["id"]);
            _insCode.Text = ManagerData.S(d["code"]);
            _insName.Text = ManagerData.S(d["name"]);
            _insSummary.Text = ManagerData.S(d["summary"]);
            _insModel.Text = ManagerData.S(d["model_path"]);
            _insDrawing.Text = ManagerData.S(d["drawing_path"]);
            long catId = d.ContainsKey("category_id") && d["category_id"] != null && d["category_id"] != DBNull.Value
                ? Convert.ToInt64(d["category_id"]) : 0;
            SelectComboById(_insCategory, catId);
            string status = ManagerData.S(d["status"]);
            SelectComboByCode(_insStatus, status);
            WpfTheme.ToolTip(_insSummary, string.IsNullOrEmpty(_insSummary.Text) ? "摘要" : _insSummary.Text);
            WpfTheme.ToolTip(_insModel, string.IsNullOrEmpty(_insModel.Text) ? "模型路径" : _insModel.Text);
            WpfTheme.ToolTip(_insDrawing, string.IsNullOrEmpty(_insDrawing.Text) ? "图纸路径" : _insDrawing.Text);
        }

        private static void SelectComboById(ComboBox cb, long id)
        {
            if (cb == null) return;
            for (int i = 0; i < cb.Items.Count; i++)
            {
                var o = cb.Items[i] as CategoryOpt;
                if (o != null && o.Id == id) { cb.SelectedIndex = i; return; }
            }
        }

        private static void SelectComboByCode(ComboBox cb, string code)
        {
            if (cb == null) return;
            for (int i = 0; i < cb.Items.Count; i++)
            {
                var o = cb.Items[i] as StatusOpt;
                if (o != null && o.Code == code) { cb.SelectedIndex = i; return; }
            }
        }

        private void SaveInspector(object s, RoutedEventArgs e)
        {
            if (_insId <= 0) { Status("请先选择模板"); return; }
            try
            {
                string modelRel, drawingRel, error;
                if (!_data.TryRelative(_insModel.Text.Trim(), out modelRel, out error))
                    throw new InvalidOperationException("模型路径无效：" + error);
                if (!_data.TryRelative(_insDrawing.Text.Trim(), out drawingRel, out error))
                    throw new InvalidOperationException("图纸路径无效：" + error);
                var cat = _insCategory.SelectedItem as CategoryOpt;
                long catId = cat == null ? 0 : cat.Id;
                var st = _insStatus.SelectedItem as StatusOpt;
                string status = st == null ? "draft" : st.Code;
                using (var db = new DirectDb(_data.Config.DbPath))
                {
                    db.Execute("UPDATE template SET code=@p0, name=@p1, summary=@p2, model_path=@p3, drawing_path=@p4, " +
                        "category_id=@p5, status=@p6, updated_at=@p7 WHERE id=@p8",
                        _insCode.Text.Trim(), _insName.Text.Trim(),
                        string.IsNullOrEmpty(_insSummary.Text) ? null : _insSummary.Text.Trim(),
                        modelRel, string.IsNullOrEmpty(drawingRel) ? null : drawingRel,
                        catId, status, ManagerData.Now(), _insId);
                }
                Status("已保存模板资料：" + _insCode.Text.Trim() +
                       "；分类：" + (cat == null ? "未分类" : cat.Name) + "；状态：" + status);
                RefreshTemplates();
            }
            catch (Exception exc) { Status("保存失败：" + exc.Message); }
        }
    }
}
