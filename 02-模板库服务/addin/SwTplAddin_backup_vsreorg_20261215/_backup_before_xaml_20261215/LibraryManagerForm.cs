using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace SwTplAddin
{
    /// <summary>
    /// 独立的模板与图纸管理弹窗：只读写模板库台账和 template_lib 内的副本文件，
    /// 不触碰源样本目录，也不调用 SolidWorks COM，可在 TaskPane 中安全打开。
    /// </summary>
    public sealed class LibraryManagerForm : Form
    {
        private sealed class CategoryItem
        {
            public long Id { get; private set; }
            public string Name { get; private set; }
            public CategoryItem(long id, string name) { Id = id; Name = name; }
            public override string ToString() { return Name; }
        }

        private sealed class ValueItem
        {
            public string Value { get; private set; }
            public string Text { get; private set; }
            public ValueItem(string value, string text) { Value = value; Text = text; }
            public override string ToString() { return Text; }
        }

        private sealed class SourceItem
        {
            public long Id { get; private set; }
            public string Label { get; private set; }
            public string RootPath { get; private set; }
            public object Tag { get; set; }
            public SourceItem(long id, string label, string rootPath)
            { Id = id; Label = label; RootPath = rootPath; }
            public override string ToString() { return Label; }
        }

        private readonly TplDirectConfig _config;
        private readonly DirectDb _db;
        private readonly ToolTip _tips = new ToolTip
        {
            AutoPopDelay = 8000,
            InitialDelay = 350,
            ShowAlways = true
        };
        private readonly Dictionary<string, string> _fileStateCache = new Dictionary<string, string>();
        private static readonly Dictionary<string, Image> IconCache = new Dictionary<string, Image>();

        /// <summary>导入时选择目标源目录（零件与图纸一起复制到该源下）。</summary>
        private sealed class PickSourceForm : Form
        {
            private readonly ComboBox _combo = new ComboBox
            { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            public SourceItem Selected { get { return _combo.SelectedItem as SourceItem; } }

            public PickSourceForm(IEnumerable<SourceItem> sources, long preferredId)
            {
                Text = "选择导入到的模板源";
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MinimizeBox = false;
                MaximizeBox = false;
                ShowInTaskbar = false;
                Size = new Size(460, 160);
                Font = new Font("Microsoft YaHei UI", 9F);
                foreach (var item in sources)
                    _combo.Items.Add(item);
                int preferred = 0;
                for (int i = 0; i < _combo.Items.Count; i++)
                    if (((SourceItem)_combo.Items[i]).Id == preferredId)
                    { preferred = i; break; }
                _combo.SelectedIndex = preferred;
                var root = new TableLayoutPanel
                { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(12) };
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70F));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                root.Controls.Add(new Label
                { Text = "模板源", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
                root.Controls.Add(_combo, 1, 0);
                var hint = new Label
                {
                    Text = "零件与工程图会复制到所选源目录下；路径在台账中登记为该源的子目录。",
                    Dock = DockStyle.Fill, ForeColor = Color.FromArgb(100, 116, 139)
                };
                root.SetColumnSpan(hint, 2);
                root.Controls.Add(hint, 0, 1);
                var buttons = new FlowLayoutPanel
                { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
                var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 76 };
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 76 };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                root.SetColumnSpan(buttons, 2);
                root.Controls.Add(buttons, 0, 2);
                Controls.Add(root);
                AcceptButton = ok;
                CancelButton = cancel;
            }
        }

        private sealed class TextInputForm : Form
        {
            private readonly TextBox _box = new TextBox { Dock = DockStyle.Fill };
            public string Value { get { return _box.Text.Trim(); } }

            public TextInputForm(string title, string label, string initial)
            {
                Text = title;
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MinimizeBox = false;
                MaximizeBox = false;
                ShowInTaskbar = false;
                Size = new Size(400, 150);
                Font = new Font("Microsoft YaHei UI", 9F);
                var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
                root.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill }, 0, 0);
                _box.Text = initial;
                root.Controls.Add(_box, 0, 1);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
                var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 76, Height = 26 };
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 76, Height = 26 };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                root.Controls.Add(buttons, 0, 2);
                Controls.Add(root);
                AcceptButton = ok;
                CancelButton = cancel;
            }

            public static string Ask(IWin32Window owner, string title, string label, string initial)
            {
                using (var form = new TextInputForm(title, label, initial))
                    return form.ShowDialog(owner) == DialogResult.OK ? form.Value : null;
            }
        }

        private TabControl _tabs;
        private DataGridView _templateGrid;
        private DataGridView _drawingGrid;
        private DataGridView _categoryGrid;
        private TextBox _catCode;
        private TextBox _catName;
        private NumericUpDown _catSort;
        private Label _catTemplateCount;
        private bool _newCategory;
        private TextBox _search;
        private ComboBox _categoryFilter;
        private ComboBox _category;
        private ComboBox _status;
        private ComboBox _sourceFilter;
        private ComboBox _source;
        private TextBox _code;
        private TextBox _name;
        private TextBox _summary;
        private TextBox _modelPath;
        private TextBox _drawingPath;
        private TextBox _syncDetail;
        private Label _detailTitle;
        private Label _statusLabel;
        private Dictionary<string, object> _selectedTemplate;

        public int TabCount { get { return _tabs == null ? 0 : _tabs.TabPages.Count; } }

        public LibraryManagerForm()
        {
            _config = TplDirectConfig.Load();
            _db = new DirectDb(_config.DbPath);
            Text = "模板与图纸管理";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1000, 640);
            Size = new Size(1160, 740);
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;
            BuildUi();
            LoadCategories();
            LoadSources();
            RefreshAll();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _tips.Dispose();
            _db.Dispose();
            base.OnFormClosed(e);
        }

        // ---------------------------------------------------------------- UI --

        private void BuildUi()
        {
            _tabs = new TabControl { Dock = DockStyle.Fill };
            _tabs.TabPages.Add(BuildTemplateTab());
            _tabs.TabPages.Add(BuildDrawingTab());
            _tabs.TabPages.Add(BuildCategoryTab());

            _statusLabel = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                Padding = new Padding(10, 5, 10, 0),
                Text = "就绪",
                ForeColor = Color.FromArgb(51, 65, 85),
                BackColor = Color.FromArgb(246, 248, 251)
            };
            Controls.Add(_tabs);
            Controls.Add(_statusLabel);
        }

        private TabPage BuildTemplateTab()
        {
            var page = new TabPage("模板管理") { BackColor = Color.White };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(6) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Margin = new Padding(1),
                Padding = new Padding(2),
                BackColor = Color.FromArgb(247, 250, 255)
            };
            _search = new TextBox { Width = 150, Margin = new Padding(3, 4, 3, 3) };
            _tips.SetToolTip(_search, "按编码或名称筛选模板，留空显示全部");
            _search.TextChanged += delegate { LoadTemplates(); };
            _categoryFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, Margin = new Padding(3, 3, 3, 3) };
            _tips.SetToolTip(_categoryFilter, "按模板分类筛选");
            _categoryFilter.SelectedIndexChanged += delegate { LoadTemplates(); };
            _sourceFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Margin = new Padding(3, 3, 3, 3) };
            _tips.SetToolTip(_sourceFilter, "按模板源筛选");
            _sourceFilter.SelectedIndexChanged += delegate { LoadTemplates(); };
            // 按“筛选 / 源管理 / 模板操作 / 校验修复 / 路径关联”分组，按钮按操作与类型分列。
            toolbar.Controls.Add(GroupCaption("筛选"));
            toolbar.Controls.Add(_search);
            toolbar.Controls.Add(_categoryFilter);
            toolbar.Controls.Add(_sourceFilter);
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("源管理"));
            toolbar.Controls.Add(ToolButton("btn_folder", "模板源", "管理模板源地址：选择导入目标源、添加/编辑/删除来源；默认根目录也是其中一个源", ManageSources));
            toolbar.Controls.Add(ToolButton("btn_folder", "库目录", "打开模板库根目录", OpenLibraryFolder));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("新增 / 导入"));
            toolbar.Controls.Add(ToolButton("btn_manage", "新增", "选择零件/图纸并指定目标模板源，把文件复制到该源目录下；导入后自动校验关联尺寸并获取缩略图", ImportTemplate));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("模板操作"));
            toolbar.Controls.Add(ToolButton("btn_save", "保存", "保存左侧选中模板的编码、名称、分类、状态和路径", SaveEditor));
            toolbar.Controls.Add(ToolButton("btn_undo", "停用/启用", "在启用（主页面可见）与停用之间切换模板状态", ToggleStatus));
            toolbar.Controls.Add(ToolButton("btn_close", "删除", "删除模板台账及其参数/截图/会话记录（库文件不删除）", DeleteTemplate));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("参数与缩略图"));
            toolbar.Controls.Add(ToolButton("btn_sync", "关联尺寸", "校验选中模板的关联尺寸并重建参数关联（提升为参数关联状态）", LinkSelectedDimensions));
            toolbar.Controls.Add(ToolButton("btn_thumb", "缩略图", "从 SolidWorks 读取选中零件的预览视图，生成/覆盖模板缩略图 PNG", CaptureSelectedThumbnail));
            toolbar.Controls.Add(ToolButton("btn_thumb", "补全缩略图", "为所有没有缩略图的模板批量从 SolidWorks 获取视图图片", CaptureMissingThumbnails));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("校验与修复"));
            toolbar.Controls.Add(ToolButton("btn_diff", "校验", "重新计算所有模型/图纸 SHA256 并显示有效性", VerifyAll));
            toolbar.Controls.Add(ToolButton("btn_apply", "修复SHA", "用当前库文件重新写入选中模板的模型/图纸 SHA256", RepairSha));
            toolbar.Controls.Add(ToolButton("btn_locate", "关联模型", "把选中模板的模型路径指向库内或源目录下的另一个文件", delegate { Relink(true); }));
            toolbar.Controls.Add(ToolButton("btn_drawing", "关联图纸", "把选中模板的图纸路径指向库内或源目录下的另一个文件", delegate { Relink(false); }));

            // 固定右侧编辑区宽度，避免 SplitContainer 在窄窗口里把路径输入框挤没。
            var content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = Padding.Empty
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380F));
            content.Controls.Add(BuildTemplateGrid(), 0, 0);
            content.Controls.Add(BuildTemplateEditor(), 1, 0);

            root.Controls.Add(toolbar, 0, 0);
            root.Controls.Add(content, 0, 1);
            page.Controls.Add(root);
            return page;
        }

        private Control BuildTemplateGrid()
        {
            _templateGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                RowHeadersVisible = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                MinimumSize = new Size(400, 200)
            };
            AddColumn(_templateGrid, "id", "", 0, false);
            AddColumn(_templateGrid, "code", "编码", 170);
            AddColumn(_templateGrid, "name", "名称", 170);
            AddColumn(_templateGrid, "category", "分类", 80);
            AddColumn(_templateGrid, "source_label", "模板源", 110);
            AddColumn(_templateGrid, "status", "状态", 66);
            AddColumn(_templateGrid, "params", "参数", 52);
            AddColumn(_templateGrid, "model_ok", "模型", 70);
            AddColumn(_templateGrid, "drawing_ok", "图纸", 70);
            AddColumn(_templateGrid, "thumb_ok", "缩略图", 60);
            AddColumn(_templateGrid, "updated_at", "更新时间", 126);
            _templateGrid.SelectionChanged += delegate { OnTemplateSelected(); };
            return _templateGrid;
        }

        private Control BuildTemplateEditor()
        {
            var editor = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 9,
                AutoScroll = true,
                BackColor = Color.FromArgb(250, 252, 255),
                Padding = new Padding(8)
            };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66F));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            // 固定每行高度：AutoSize + Fill 组合会让路径框被撑成大片空白。
            for (int i = 0; i < 9; i++)
                editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            editor.RowStyles[4].Height = 56;
            editor.RowStyles[5].Height = 28;
            editor.RowStyles[6].Height = 28;
            editor.RowStyles[7].Height = 28;
            editor.RowStyles[8].Height = 34;

            _code = new TextBox();
            _name = new TextBox();
            _category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            _status = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            _status.Items.Add(new ValueItem("draft", "草稿"));
            _status.Items.Add(new ValueItem("active", "启用"));
            _status.Items.Add(new ValueItem("retired", "停用"));
            _status.SelectedIndex = 0;
            _summary = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical };

            _modelPath = new TextBox();
            _drawingPath = new TextBox();
            _source = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            var modelField = PathField(_modelPath, "选择库内的零件文件", delegate { PickPath(true); });
            var drawingField = PathField(_drawingPath, "选择库内的工程图文件", delegate { PickPath(false); });

            var categoryField = ComboWithAdd(_category, "新建分类（当前分类可直接添加）", QuickAddCategory);

            AddField(editor, 0, "编码", _code);
            AddField(editor, 1, "名称", _name);
            AddField(editor, 2, "分类", categoryField);
            AddField(editor, 3, "状态", _status);
            AddField(editor, 4, "摘要", _summary);
            AddField(editor, 5, "模型", modelField);
            AddField(editor, 6, "图纸", drawingField);
            AddField(editor, 7, "模板源", _source);

            var saveHost = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = Padding.Empty,
                Padding = new Padding(6, 3, 2, 2),
                BackColor = Color.FromArgb(240, 245, 252)
            };
            var save = ToolButton("btn_save", "保存资料", "保存当前编辑内容（含模板源归属）到模板台账", SaveEditor);
            saveHost.Controls.Add(save);
            editor.Controls.Add(saveHost, 1, 8);

            _detailTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                ForeColor = Color.FromArgb(71, 85, 105),
                Text = "未选择模板"
            };
            var host = new Panel { Dock = DockStyle.Fill };
            host.Controls.Add(editor);
            host.Controls.Add(_detailTitle);
            return host;
        }

        private TabPage BuildDrawingTab()
        {
            var page = new TabPage("图纸台账") { BackColor = Color.White };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(6) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 150F));

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Margin = new Padding(1),
                Padding = new Padding(2),
                BackColor = Color.FromArgb(246, 252, 252)
            };
            toolbar.Controls.Add(GroupCaption("图纸操作"));
            toolbar.Controls.Add(ToolButton("btn_drawing", "关联图纸", "为选中模板指定库内或源目录下的工程图并重算 SHA256", delegate { Relink(false); }));
            toolbar.Controls.Add(ToolButton("btn_close", "清理失效路径", "清空选中模板中指向不存在文件的图纸路径", ClearDrawingPath));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("校验与修复"));
            toolbar.Controls.Add(ToolButton("btn_diff", "校验图纸", "重新校验所有图纸文件与 SHA256", VerifyAll));
            toolbar.Controls.Add(ToolButton("btn_apply", "修复图纸 SHA", "用当前工程图重新写入图纸 SHA256", RepairSha));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("浏览"));
            toolbar.Controls.Add(ToolButton("btn_folder", "打开图纸目录", "在资源管理器中定位选中图纸", OpenDrawingFolder));
            toolbar.Controls.Add(ToolButton("btn_refresh", "刷新", "重新读取模板与图纸台账", RefreshAll));

            _drawingGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                RowHeadersVisible = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false
            };
            AddColumn(_drawingGrid, "id", "", 0, false);
            AddColumn(_drawingGrid, "code", "模板编码", 170);
            AddColumn(_drawingGrid, "name", "模板名称", 170);
            AddColumn(_drawingGrid, "drawing_path", "图纸路径", 300);
            AddColumn(_drawingGrid, "drawing_ok", "文件状态", 76);
            AddColumn(_drawingGrid, "last_no", "最近图号", 110);
            AddColumn(_drawingGrid, "last_sync", "最近同步", 126);
            AddColumn(_drawingGrid, "sync_state", "同步结果", 90);
            _drawingGrid.SelectionChanged += delegate { OnDrawingSelected(); };

            _syncDetail = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                BackColor = Color.FromArgb(250, 250, 250),
                Text = "选择一行查看最近一次同步记录"
            };
            _tips.SetToolTip(_syncDetail, "来自 edit_session.drawing_sync_json 的最近一次同步记录");

            root.Controls.Add(toolbar, 0, 0);
            root.Controls.Add(_drawingGrid, 0, 1);
            root.Controls.Add(_syncDetail, 0, 2);
            page.Controls.Add(root);
            return page;
        }

        private TabPage BuildCategoryTab()
        {
            var page = new TabPage("分类管理") { BackColor = Color.White };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(6) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                Margin = new Padding(1),
                Padding = new Padding(2),
                BackColor = Color.FromArgb(247, 250, 255)
            };
            toolbar.Controls.Add(GroupCaption("分类操作"));
            toolbar.Controls.Add(ToolButton("btn_manage", "新增分类", "新增一个分类标签", AddCategory));
            toolbar.Controls.Add(ToolButton("btn_save", "保存", "保存选中分类的名称与编码", SaveCategory));
            toolbar.Controls.Add(ToolButton("btn_close", "删除", "删除选中分类（已有模板引用的分类不能删除）", DeleteCategory));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("排序"));
            toolbar.Controls.Add(ToolButton("btn_locate", "上移", "把选中分类排到前面（调整显示顺序）", delegate { MoveCategory(-1); }));
            toolbar.Controls.Add(ToolButton("btn_undo", "下移", "把选中分类排到后面（调整显示顺序）", delegate { MoveCategory(1); }));
            toolbar.Controls.Add(MakeSeparator());
            toolbar.Controls.Add(GroupCaption("刷新"));
            toolbar.Controls.Add(ToolButton("btn_refresh", "刷新", "重新读取分类台账", delegate { LoadCategories(); }));

            var content = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = Padding.Empty
            };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340F));

            _categoryGrid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White,
                RowHeadersVisible = false,
                ReadOnly = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false
            };
            AddColumn(_categoryGrid, "id", "", 0, false);
            AddColumn(_categoryGrid, "code", "编码", 120);
            AddColumn(_categoryGrid, "name", "分类名称", 240);
            AddColumn(_categoryGrid, "sort_order", "排序", 90);
            AddColumn(_categoryGrid, "template_count", "模板数", 90);
            _categoryGrid.SelectionChanged += delegate { OnCategorySelected(); };

            var editor = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                AutoScroll = true,
                BackColor = Color.FromArgb(250, 252, 255),
                Padding = new Padding(8)
            };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66F));
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 5; i++)
                editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));

            _catCode = new TextBox();
            _catName = new TextBox();
            _catSort = new NumericUpDown { Minimum = 0, Maximum = 9999, DecimalPlaces = 0 };
            _catTemplateCount = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(71, 85, 105)
            };
            AddField(editor, 0, "编码", _catCode);
            AddField(editor, 1, "名称", _catName);
            AddField(editor, 2, "排序", _catSort);
            AddField(editor, 3, "模板数", _catTemplateCount);
            var catSaveHost = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                Margin = Padding.Empty,
                Padding = new Padding(6, 3, 2, 2),
                BackColor = Color.FromArgb(240, 245, 252)
            };
            catSaveHost.Controls.Add(ToolButton("btn_save", "保存分类", "保存当前分类到台账", SaveCategory));
            editor.Controls.Add(catSaveHost, 1, 4);

            var detailTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                ForeColor = Color.FromArgb(71, 85, 105),
                Text = "分类资料（编码唯一、名称唯一）"
            };
            var editorHost = new Panel { Dock = DockStyle.Fill };
            editorHost.Controls.Add(editor);
            editorHost.Controls.Add(detailTitle);

            content.Controls.Add(_categoryGrid, 0, 0);
            content.Controls.Add(editorHost, 1, 0);
            root.Controls.Add(toolbar, 0, 0);
            root.Controls.Add(content, 0, 1);
            page.Controls.Add(root);
            return page;
        }

        private static void AddColumn(DataGridView grid, string name, string header, int width, bool visible = true)
        {
            var column = new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                Visible = visible,
                ReadOnly = true
            };
            if (visible)
            {
                // Fill 模式下按权重分配宽度，避免列宽总和把 SplitContainer 挤成窄编辑区。
                column.FillWeight = width;
                column.MinimumWidth = 2;
            }
            else
            {
                column.Width = 0;
            }
            grid.Columns.Add(column);
        }

        private static void AddField(TableLayoutPanel panel, int row, string labelText, Control control)
        {
            var label = new Label
            {
                Dock = DockStyle.Fill,
                Text = labelText,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(71, 85, 105)
            };
            control.Dock = DockStyle.Fill;
            control.Margin = new Padding(2, 2, 3, 2);
            panel.Controls.Add(label, 0, row);
            panel.Controls.Add(control, 1, row);
        }

        private Control PathField(TextBox box, string tip, EventHandler onBrowse)
        {
            var host = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(2, 2, 3, 2),
                Padding = Padding.Empty
            };
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46F));
            // 单行固定高度，防止 TableLayoutPanel 的 PreferredSize 把父行撑高。
            host.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            var button = new Button { Text = "浏览", Dock = DockStyle.Fill, Margin = new Padding(2, 0, 0, 0) };
            _tips.SetToolTip(button, tip);
            button.Click += onBrowse;
            box.Dock = DockStyle.Fill;
            box.Margin = Padding.Empty;
            _tips.SetToolTip(box, "模板库内的相对路径；留空表示无文件");
            host.Controls.Add(box, 0, 0);
            host.Controls.Add(button, 1, 0);
            return host;
        }

        private Control ComboWithAdd(ComboBox combo, string tip, EventHandler onAdd)
        {
            var host = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(2, 2, 3, 2),
                Padding = Padding.Empty
            };
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46F));
            host.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            var add = new Button { Text = "新建", Dock = DockStyle.Fill, Margin = new Padding(2, 0, 0, 0) };
            _tips.SetToolTip(add, tip);
            add.Click += onAdd;
            combo.Dock = DockStyle.Fill;
            combo.Margin = Padding.Empty;
            _tips.SetToolTip(combo, "选择模板分类；可点右侧“新建”直接添加");
            host.Controls.Add(combo, 0, 0);
            host.Controls.Add(add, 1, 0);
            return host;
        }

        private static Control MakeSeparator()
        {
            return new Label
            {
                Width = 1,
                Height = 22,
                BackColor = Color.LightGray,
                Margin = new Padding(4, 4, 4, 2)
            };
        }

        /// <summary>工具栏分组标题：按操作/类型把按钮分割开，便于定位。</summary>
        private static Control GroupCaption(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                ForeColor = Color.FromArgb(71, 85, 105),
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
                BackColor = Color.FromArgb(226, 232, 240),
                Padding = new Padding(6, 4, 6, 4),
                Margin = new Padding(6, 3, 2, 3)
            };
        }

        private Button ToolButton(string iconName, string text, string tip, EventHandler onClick)
        {
            var button = new Button
            {
                Text = text,
                Image = LoadIcon(iconName),
                ImageAlign = ContentAlignment.MiddleLeft,
                TextAlign = ContentAlignment.MiddleLeft,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Height = 28,
                Padding = new Padding(3, 0, 3, 0),
                Margin = new Padding(2, 2, 2, 2),
                UseVisualStyleBackColor = true
            };
            _tips.SetToolTip(button, tip);
            button.Click += onClick;
            return button;
        }

        private static Image LoadIcon(string name)
        {
            Image cached;
            if (IconCache.TryGetValue(name, out cached))
                return cached;
            string dir = Path.GetDirectoryName(typeof(LibraryManagerForm).Assembly.Location);
            string path = Path.Combine(dir ?? ".", "icons", name + ".png");
            if (!File.Exists(path))
            {
                path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SwTplAddin", "icons", name + ".png");
            }
            if (!File.Exists(path))
                return null;
            try
            {
                Image source;
                using (var stream = new MemoryStream(File.ReadAllBytes(path)))
                    source = new Bitmap(stream);
                var small = new Bitmap(16, 16);
                using (var g = Graphics.FromImage(small))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(source, new Rectangle(0, 0, 16, 16));
                }
                source.Dispose();
                IconCache[name] = small;
                return small;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // -------------------------------------------------------------- data --

        private void LoadCategories()
        {
            // 记住当前选中，刷新后尽量恢复，避免编辑中的分类被重置。
            long keepFilter = _categoryFilter != null && _categoryFilter.SelectedItem is CategoryItem
                ? ((CategoryItem)_categoryFilter.SelectedItem).Id : 0L;
            long keepEdit = _category != null && _category.SelectedItem is CategoryItem
                ? ((CategoryItem)_category.SelectedItem).Id : 0L;
            long keepCat = SelectedId(_categoryGrid);

            var rows = _db.Query(
                "SELECT c.id, c.code, c.name, c.sort_order, " +
                "(SELECT COUNT(*) FROM template t WHERE t.category_id = c.id) AS template_count " +
                "FROM category c ORDER BY c.sort_order, c.name");
            _categoryFilter.Items.Clear();
            _categoryFilter.Items.Add(new CategoryItem(0, "全部分类"));
            _category.Items.Clear();
            foreach (var row in rows)
            {
                var item = new CategoryItem(Convert.ToInt64(row["id"]), S(row["name"]));
                _categoryFilter.Items.Add(item);
                _category.Items.Add(item);
            }
            SelectComboValue(_categoryFilter, keepFilter == 0 ? "0" : keepFilter.ToString());
            if (_category.Items.Count > 0)
                SelectComboValue(_category, keepEdit == 0 ? "" : keepEdit.ToString());

            if (_categoryGrid != null)
            {
                _categoryGrid.Rows.Clear();
                foreach (var row in rows)
                {
                    int n = _categoryGrid.Rows.Add(
                        row["id"], S(row["code"]), S(row["name"]),
                        S(row["sort_order"]), S(row["template_count"]));
                    _categoryGrid.Rows[n].Tag = new Dictionary<string, object>(row);
                }
                SelectRowById(_categoryGrid, keepCat > 0 ? keepCat : (keepEdit > 0 ? keepEdit : 0L));
                OnCategorySelected();
            }
        }

        private static long SelectedId(DataGridView grid)
        {
            var row = Selected(grid);
            if (row == null || !row.ContainsKey("id") || row["id"] == null)
                return 0L;
            return Convert.ToInt64(row["id"]);
        }

        private static bool SelectRowById(DataGridView grid, long id)
        {
            if (grid == null || id <= 0)
                return false;
            // DataGridView forbids setting CurrentCell to a hidden column. The id column is
            // intentionally hidden in every grid, so pick the first visible cell instead.
            int cellIndex = -1;
            for (int c = 0; c < grid.Columns.Count; c++)
            {
                if (grid.Columns[c].Visible)
                {
                    cellIndex = c;
                    break;
                }
            }
            if (cellIndex < 0)
                return false;
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                var tag = grid.Rows[i].Tag as Dictionary<string, object>;
                if (tag != null && tag.ContainsKey("id") && tag["id"] != null &&
                    Convert.ToInt64(tag["id"]) == id)
                {
                    grid.CurrentCell = grid.Rows[i].Cells[cellIndex];
                    grid.Rows[i].Selected = true;
                    // 设置 CurrentCell 通常会滚动到目标行；显式兜底，保证焦点真正可见。
                    grid.FirstDisplayedScrollingRowIndex = i;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 新增/导入模板后把焦点落到刚添加的行：选中、滚动可见，并同步右侧编辑区。
        /// 若当前搜索或分类/模板源筛选把新行排除，先恢复默认筛选再定位。
        /// </summary>
        private bool FocusTemplate(long id)
        {
            if (id <= 0)
                return false;
            if (!SelectRowById(_templateGrid, id))
            {
                bool reset = false;
                if (_search != null && _search.Text.Length > 0)
                { _search.Text = ""; reset = true; }
                if (_categoryFilter != null && _categoryFilter.Items.Count > 0 &&
                    (_categoryFilter.SelectedIndex != 0))
                { _categoryFilter.SelectedIndex = 0; reset = true; }
                if (_sourceFilter != null && _sourceFilter.Items.Count > 0 &&
                    _sourceFilter.SelectedIndex != 0)
                { _sourceFilter.SelectedIndex = 0; reset = true; }
                if (reset)
                    LoadTemplates();
                if (!SelectRowById(_templateGrid, id))
                    return false;
            }
            OnTemplateSelected();
            _templateGrid.Focus();
            return true;
        }

        private void OnCategorySelected()
        {
            var row = Selected(_categoryGrid);
            _newCategory = false;
            _catCode.Text = row == null ? "" : S(row["code"]);
            _catName.Text = row == null ? "" : S(row["name"]);
            _catSort.Value = row == null || row["sort_order"] == null
                ? 0 : Math.Min(9999, Math.Max(0, Convert.ToInt32(row["sort_order"])));
            _catTemplateCount.Text = row == null ? "—" : S(row["template_count"]) + " 个模板";
        }

        private void AddCategory(object sender, EventArgs e)
        {
            string name = TextInputForm.Ask(this, "新增分类", "分类名称：", "");
            if (string.IsNullOrEmpty(name))
                return;
            if (_db.One("SELECT id FROM category WHERE name = @p0", name) != null)
            {
                MessageBox.Show(this, "分类名称已存在：" + name, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string code = NextCategoryCode();
            int sort = NextCategorySort();
            long id = _db.Execute("INSERT INTO category (code, name, sort_order) VALUES (@p0, @p1, @p2)",
                code, name, sort);
            Status("已新增分类：" + name + "（" + code + "）");
            LoadCategories();
            SelectRowById(_categoryGrid, id);
        }

        /// <summary>编辑区分类框旁“新建”按钮：直接按输入名称创建分类并选中。</summary>
        private void QuickAddCategory(object sender, EventArgs e)
        {
            string name = TextInputForm.Ask(this, "新建分类", "输入新分类名称：", _category.Text.Trim());
            if (string.IsNullOrEmpty(name))
                return;
            CreateCategoryByName(name, true);
        }

        /// <summary>若分类名不存在则创建；存在则只选中。返回分类 id。</summary>
        private long CreateCategoryByName(string name, bool selectInEditor)
        {
            var existing = _db.One("SELECT id FROM category WHERE name = @p0", name);
            if (existing != null)
            {
                long id = Convert.ToInt64(existing["id"]);
                if (selectInEditor)
                    SelectComboValue(_category, id.ToString());
                Status("分类已存在：" + name);
                return id;
            }
            string code = NextCategoryCode();
            long newId = _db.Execute("INSERT INTO category (code, name, sort_order) VALUES (@p0, @p1, @p2)",
                code, name, NextCategorySort());
            LoadCategories();
            if (selectInEditor)
                SelectComboValue(_category, newId.ToString());
            Status("已新建分类：" + name + "（" + code + "）");
            return newId;
        }

        private string NextCategoryCode()
        {
            int max = 0;
            foreach (var row in _db.Query("SELECT code FROM category"))
            {
                int value;
                if (int.TryParse(S(row["code"]), out value) && value > max)
                    max = value;
            }
            return (max + 1).ToString("00");
        }

        private int NextCategorySort()
        {
            var row = _db.One("SELECT COALESCE(MAX(sort_order), 0) AS m FROM category");
            return row == null || row["m"] == null ? 0 : Convert.ToInt32(row["m"]) + 10;
        }

        private void SaveCategory(object sender, EventArgs e)
        {
            string code = _catCode.Text.Trim();
            string name = _catName.Text.Trim();
            if (code.Length == 0 || name.Length == 0)
            {
                MessageBox.Show(this, "编码和名称不能为空。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var dup = _db.One("SELECT id FROM category WHERE (code = @p0 OR name = @p1) AND id <> @p2",
                code, name, _newCategory ? -1L : SelectedId(_categoryGrid));
            if (dup != null)
            {
                MessageBox.Show(this, "编码或名称已存在，请换一个。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_newCategory)
            {
                long id = _db.Execute("INSERT INTO category (code, name, sort_order) VALUES (@p0, @p1, @p2)",
                    code, name, (int)_catSort.Value);
                Status("已新增分类：" + name);
                LoadCategories();
                SelectRowById(_categoryGrid, id);
            }
            else
            {
                long id = SelectedId(_categoryGrid);
                if (id <= 0)
                    return;
                _db.Execute("UPDATE category SET code=@p0, name=@p1, sort_order=@p2 WHERE id=@p3",
                    code, name, (int)_catSort.Value, id);
                Status("已保存分类：" + name);
                LoadCategories();
                SelectRowById(_categoryGrid, id);
            }
        }

        private void DeleteCategory(object sender, EventArgs e)
        {
            long id = SelectedId(_categoryGrid);
            if (id <= 0)
            {
                MessageBox.Show(this, "请先在分类列表中选择一个分类。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var used = _db.One("SELECT COUNT(*) AS n FROM template WHERE category_id = @p0", id);
            long count = used == null || used["n"] == null ? 0L : Convert.ToInt64(used["n"]);
            if (count > 0)
            {
                MessageBox.Show(this, "该分类下仍有 " + count + " 个模板，请先把这些模板改到其他分类后再删除。",
                    "不能删除", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this, "确认删除该分类？", "删除分类",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            _db.Execute("DELETE FROM category WHERE id = @p0", id);
            Status("已删除分类");
            LoadCategories();
        }

        private void MoveCategory(int delta)
        {
            long id = SelectedId(_categoryGrid);
            if (id <= 0 || _categoryGrid.CurrentRow == null)
                return;
            int from = _categoryGrid.CurrentRow.Index;
            int to = from + delta;
            if (to < 0 || to >= _categoryGrid.Rows.Count)
                return;
            long otherId = SelectedIdAt(_categoryGrid, to);
            if (otherId <= 0)
                return;
            int fromSort = SortAt(_categoryGrid, from);
            int toSort = SortAt(_categoryGrid, to);
            _db.Execute("UPDATE category SET sort_order=@p0 WHERE id=@p1", toSort, id);
            _db.Execute("UPDATE category SET sort_order=@p0 WHERE id=@p1", fromSort, otherId);
            Status("已调整分类顺序");
            LoadCategories();
            SelectRowById(_categoryGrid, id);
        }

        private static long SelectedIdAt(DataGridView grid, int rowIndex)
        {
            var tag = grid.Rows[rowIndex].Tag as Dictionary<string, object>;
            return tag == null || tag["id"] == null ? 0L : Convert.ToInt64(tag["id"]);
        }

        private static int SortAt(DataGridView grid, int rowIndex)
        {
            var tag = grid.Rows[rowIndex].Tag as Dictionary<string, object>;
            return tag == null || tag["sort_order"] == null ? 0 : Convert.ToInt32(tag["sort_order"]);
        }

        private void RefreshAll(object sender, EventArgs e)
        {
            RefreshAll();
        }

        private void RefreshAll()
        {
            _fileStateCache.Clear();
            LoadTemplates();
            LoadDrawings();
            Status("台账已刷新");
        }

        /// <summary>读取全部模板源（默认根目录排在最前）。</summary>
        private List<SourceItem> LoadSourceItems()
        {
            var items = new List<SourceItem>();
            var rows = _db.Query(
                "SELECT s.id, s.label, s.root_path, s.code FROM template_source s " +
                "ORDER BY (CASE WHEN s.code = 'DEFAULT' THEN 0 ELSE 1 END), s.code");
            foreach (var row in rows)
                items.Add(new SourceItem(Convert.ToInt64(row["id"]), S(row["label"]), S(row["root_path"]))
                { Tag = row });
            return items;
        }

        /// <summary>把模板源注册表载入筛选框与编辑下拉；保留当前选择。</summary>
        private void LoadSources()
        {
            var items = LoadSourceItems();
            long previous = -1; // 默认“全部源”
            if (_sourceFilter != null && _sourceFilter.SelectedItem is SourceItem)
                previous = ((SourceItem)_sourceFilter.SelectedItem).Id;
            _sourceFilter.Items.Clear();
            // -1 表示不过滤（默认显示所有源）；0 表示只看未指定源的模板。
            _sourceFilter.Items.Add(new SourceItem(-1, "（全部源）", null));
            _sourceFilter.Items.Add(new SourceItem(0, "（未指定源）", null));
            foreach (var item in items)
                _sourceFilter.Items.Add(item);
            if (_sourceFilter.Items.Count > 0)
                _sourceFilter.SelectedIndex = 0;
            for (int i = 0; i < _sourceFilter.Items.Count; i++)
                if (((SourceItem)_sourceFilter.Items[i]).Id == previous)
                { _sourceFilter.SelectedIndex = i; break; }

            if (_source != null)
                _source.Items.Clear();
            foreach (var item in items)
                _source.Items.Add(new SourceItem(item.Id, item.Label, item.RootPath) { Tag = item.Tag });
        }

        private static string SourceDisplay(Dictionary<string, object> row)
        {
            string label = row.ContainsKey("source_label") ? S(row["source_label"]) : null;
            if (!string.IsNullOrEmpty(label))
                return label;
            // 未指定源时，展示原始导入路径里的父目录名，便于识别来源。
            string original = row.ContainsKey("source_path") ? S(row["source_path"]) : null;
            if (string.IsNullOrEmpty(original))
                return "—";
            try
            {
                string dir = Path.GetDirectoryName(original);
                return string.IsNullOrEmpty(dir) ? original : Path.GetFileName(dir);
            }
            catch (Exception) { return original; }
        }

        private void LoadTemplates()
        {
            string search = _search == null ? "" : _search.Text.Trim();
            var args = new List<object>();
            string sql =
                "SELECT t.*, c.name AS category, s.label AS source_label, s.root_path AS source_root, " +
                "(SELECT COUNT(*) FROM template_param p WHERE p.template_id = t.id) AS params " +
                "FROM template t LEFT JOIN category c ON c.id = t.category_id " +
                "LEFT JOIN template_source s ON s.id = t.source_id WHERE 1=1";
            if (!string.IsNullOrEmpty(search))
            {
                // 参数名按 args.Count 动态生成：搜索为空时分类条件必须落在 @p0，
                // 否则 SQL 引用 @p1 而参数列表只有一个，触发“参数不足”。
                sql += " AND (t.code LIKE @p0 OR t.name LIKE @p0)";
                args.Add("%" + search + "%");
            }
            if (_categoryFilter != null && _categoryFilter.SelectedItem is CategoryItem)
            {
                long catId = ((CategoryItem)_categoryFilter.SelectedItem).Id;
                if (catId > 0)
                {
                    string param = "@p" + args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    sql += " AND t.category_id = " + param;
                    args.Add(catId);
                }
            }
            if (_sourceFilter != null && _sourceFilter.SelectedItem is SourceItem)
            {
                long sourceId = ((SourceItem)_sourceFilter.SelectedItem).Id;
                string param = "@p" + args.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (sourceId > 0)
                {
                    sql += " AND t.source_id = " + param;
                    args.Add(sourceId);
                }
                else if (sourceId == 0)
                {
                    sql += " AND t.source_id IS NULL";
                }
                // sourceId == -1（全部源）时不追加过滤条件。
            }
            sql += " ORDER BY t.code";
            var rows = _db.Query(sql, args.ToArray());
            _templateGrid.Rows.Clear();
            foreach (var row in rows)
            {
                _templateGrid.Rows.Add(new object[]
                {
                    row["id"],
                    S(row["code"]),
                    S(row["name"]),
                    S(row["category"]),
                    SourceDisplay(row),
                    StatusText(S(row["status"])),
                    Convert.ToString(row["params"]),
                    FileState(S(row["model_path"]), S(row["model_sha256"])),
                    FileState(S(row["drawing_path"]), S(row["drawing_sha256"])),
                    ThumbState(S(row["thumbnail_path"])),
                    S(row["updated_at"])
                });
                _templateGrid.Rows[_templateGrid.Rows.Count - 1].Tag = row;
            }
            OnTemplateSelected();
        }

        private void LoadDrawings()
        {
            var rows = _db.Query(
                "SELECT t.*, c.name AS category FROM template t " +
                "LEFT JOIN category c ON c.id = t.category_id " +
                "WHERE t.drawing_path IS NOT NULL AND t.drawing_path <> '' ORDER BY t.code");
            _drawingGrid.Rows.Clear();
            foreach (var row in rows)
            {
                long id = Convert.ToInt64(row["id"]);
                var session = _db.One(
                    "SELECT drawing_no, ended_at, drawing_sync_json, sync_result_json " +
                    "FROM edit_session WHERE template_id = @p0 " +
                    "AND (drawing_no IS NOT NULL OR drawing_sync_json IS NOT NULL) " +
                    "ORDER BY id DESC LIMIT 1", id);
                string lastNo = session == null ? "" : S(session["drawing_no"]);
                string lastTime = session == null ? "" : S(session["ended_at"]);
                string syncState = "未同步";
                if (session != null)
                {
                    var sync = DirectJson.Parse(S(session["drawing_sync_json"]));
                    var actions = DirectJson.AsDict(DirectJson.Get(sync, "actions"));
                    bool insertOk = actions == null || DirectJson.Bool(actions, "insert_ok");
                    syncState = string.IsNullOrEmpty(lastTime) ? "进行中"
                        : (insertOk ? "已同步" : "部分失败");
                }
                var tag = new Dictionary<string, object>(row);
                tag["session"] = session;
                _drawingGrid.Rows.Add(new object[]
                {
                    row["id"], S(row["code"]), S(row["name"]), S(row["drawing_path"]),
                    FileState(S(row["drawing_path"]), S(row["drawing_sha256"])),
                    lastNo, lastTime, syncState
                });
                _drawingGrid.Rows[_drawingGrid.Rows.Count - 1].Tag = tag;
            }
            OnDrawingSelected();
        }

        private void OnTemplateSelected()
        {
            var row = Selected(_templateGrid);
            _selectedTemplate = row;
            _code.Text = row == null ? "" : S(row["code"]);
            _name.Text = row == null ? "" : S(row["name"]);
            _summary.Text = row == null ? "" : S(row["summary"]);
            _modelPath.Text = row == null ? "" : S(row["model_path"]);
            _drawingPath.Text = row == null ? "" : S(row["drawing_path"]);
            // 路径可能很长，悬停显示完整值，避免窄编辑区里只能看到半截。
            _tips.SetToolTip(_modelPath, "模型：" + (_modelPath.Text.Length == 0 ? "（未关联）" : _modelPath.Text));
            _tips.SetToolTip(_drawingPath, "图纸：" + (_drawingPath.Text.Length == 0 ? "（未关联）" : _drawingPath.Text));
            _detailTitle.Text = row == null ? "未选择模板" : "正在编辑：" + S(row["code"]);
            SelectComboValue(_category, row == null ? null : row["category_id"]);
            SelectComboValue(_status, row == null ? "draft" : S(row["status"]));
            SelectSourceValue(row == null ? null : row["source_id"]);
        }

        private void SelectSourceValue(object sourceId)
        {
            if (_source == null) return;
            string text = sourceId == null || sourceId == DBNull.Value ? "0" : Convert.ToString(sourceId);
            for (int i = 0; i < _source.Items.Count; i++)
            {
                var item = _source.Items[i] as SourceItem;
                if (item != null && string.Equals(Convert.ToString(item.Id), text))
                { _source.SelectedIndex = i; return; }
            }
            if (_source.Items.Count > 0) _source.SelectedIndex = 0;
            else _source.SelectedIndex = -1;
            _tips.SetToolTip(_source, _source.SelectedItem is SourceItem
                ? "归属源：" + ((SourceItem)_source.SelectedItem).Label +
                  "（" + (((SourceItem)_source.SelectedItem).RootPath ?? "原导入路径") + "）"
                : "暂无模板源，请点工具栏“模板源”添加");
        }

        private void OnDrawingSelected()
        {
            var row = Selected(_drawingGrid);
            if (row == null)
            {
                _syncDetail.Text = "选择一行查看最近一次同步记录";
                return;
            }
            var session = DirectJson.AsDict(row["session"]);
            if (session == null)
            {
                _syncDetail.Text = "模板：" + S(row["code"]) + "\r\n该模板暂无图纸同步记录。";
                return;
            }
            _syncDetail.Text =
                "模板：" + S(row["code"]) + "    图号：" + (S(session["drawing_no"]) ?? "") +
                "    时间：" + (S(session["ended_at"]) ?? "") + "\r\n" +
                DirectJson.Stringify(DirectJson.Parse(S(session["drawing_sync_json"])));
        }

        private static Dictionary<string, object> Selected(DataGridView grid)
        {
            if (grid == null || grid.CurrentRow == null || grid.CurrentRow.Tag == null)
                return null;
            return grid.CurrentRow.Tag as Dictionary<string, object>;
        }

        private static void SelectComboValue(ComboBox combo, object value)
        {
            if (combo == null)
                return;
            string text = value == null || value == DBNull.Value ? "" : Convert.ToString(value);
            for (int i = 0; i < combo.Items.Count; i++)
            {
                object item = combo.Items[i];
                string itemValue = item is CategoryItem
                    ? Convert.ToString(((CategoryItem)item).Id)
                    : (item is ValueItem ? ((ValueItem)item).Value : Convert.ToString(item));
                if (string.Equals(itemValue, text, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0)
                combo.SelectedIndex = 0;
        }

        // ----------------------------------------------------------- actions --

        private void SaveEditor(object sender, EventArgs e)
        {
            var row = Selected(_templateGrid);
            if (row == null)
            {
                MessageBox.Show(this, "请先在左侧选择一个模板。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string code = _code.Text.Trim();
            string name = _name.Text.Trim();
            if (code.Length == 0 || name.Length == 0)
            {
                MessageBox.Show(this, "编码和名称不能为空。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            long id = Convert.ToInt64(row["id"]);
            var dup = _db.One("SELECT id FROM template WHERE code = @p0 AND id <> @p1", code, id);
            if (dup != null)
            {
                MessageBox.Show(this, "编码已被其他模板占用：" + code, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string modelRel;
            string drawingRel;
            string error;
            if (!TryRelative(_modelPath.Text.Trim(), out modelRel, out error))
            {
                MessageBox.Show(this, "模型路径无效：" + error, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!TryRelative(_drawingPath.Text.Trim(), out drawingRel, out error))
            {
                MessageBox.Show(this, "图纸路径无效：" + error, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrEmpty(modelRel))
            {
                MessageBox.Show(this, "模型路径不能为空。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            long categoryId = _category.SelectedItem is CategoryItem ? ((CategoryItem)_category.SelectedItem).Id : 0L;
            string statusCode = _status.SelectedItem is ValueItem ? ((ValueItem)_status.SelectedItem).Value : "draft";
            long sourceId = _source != null && _source.SelectedItem is SourceItem
                ? ((SourceItem)_source.SelectedItem).Id : 0L;
            _db.Execute(
                "UPDATE template SET code=@p0, name=@p1, category_id=@p2, status=@p3, " +
                "model_path=@p4, drawing_path=@p5, summary=@p6, updated_at=@p7, " +
                "source_id=@p8 WHERE id=@p9",
                code, name, categoryId, statusCode, modelRel,
                string.IsNullOrEmpty(drawingRel) ? null : drawingRel,
                string.IsNullOrEmpty(_summary.Text) ? null : _summary.Text.Trim(),
                Now(), sourceId > 0 ? (object)sourceId : null, id);
            Status("已保存模板资料：" + code +
                " · 模板源：" + (sourceId > 0 ? ((SourceItem)_source.SelectedItem).Label : "未指定"));
            RefreshAll();
        }

        private void ImportTemplate(object sender, EventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择要导入的 SolidWorks 零件",
                Filter = "SolidWorks 零件 (*.SLDPRT)|*.SLDPRT",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;
            string model = dlg.FileName;
            string drawing = null;
            if (MessageBox.Show(this, "是否同时导入对应的工程图（.SLDDRW）？", "导入模板",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                var dlgDrawing = new OpenFileDialog
                {
                    Title = "选择对应的工程图",
                    Filter = "SolidWorks 工程图 (*.SLDDRW)|*.SLDDRW",
                    InitialDirectory = Path.GetDirectoryName(model)
                };
                if (dlgDrawing.ShowDialog(this) == DialogResult.OK)
                    drawing = dlgDrawing.FileName;
            }

            // 选择导入到的模板源：零件与图纸一起复制到所选源目录下。
            var sources = LoadSourceItems();
            if (sources.Count == 0)
            {
                MessageBox.Show(this, "没有可用的模板源，请先点工具栏“模板源”添加。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            long defaultSourceId = 0;
            foreach (var item in sources)
            {
                var tag = item.Tag as Dictionary<string, object>;
                if (tag != null && S(tag["code"]) == "DEFAULT") { defaultSourceId = item.Id; break; }
            }
            SourceItem targetSource;
            using (var pick = new PickSourceForm(sources, defaultSourceId))
            {
                if (pick.ShowDialog(this) != DialogResult.OK) return;
                targetSource = pick.Selected;
            }
            if (targetSource == null || string.IsNullOrWhiteSpace(targetSource.RootPath))
            {
                MessageBox.Show(this, "所选模板源没有有效目录，请先在“模板源”里设置源地址。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string sourceRoot;
            try { sourceRoot = Path.GetFullPath(targetSource.RootPath); }
            catch (Exception exc)
            {
                MessageBox.Show(this, "模板源目录无效：" + exc.Message, "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!Directory.Exists(sourceRoot))
            {
                MessageBox.Show(this, "模板源目录不存在：" + sourceRoot, "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string code = Path.GetFileNameWithoutExtension(model);
            if (_db.One("SELECT id FROM template WHERE code = @p0", code) != null)
                code = code + "_" + DateTime.Now.ToString("yyyyMMddHHmmss");
            string destDir = Path.Combine(sourceRoot, "parts", code);
            Directory.CreateDirectory(destDir);
            string destModel = Path.Combine(destDir, code + ".SLDPRT");
            File.Copy(model, destModel, true);
            string modelRel = ToStoredPath(destModel);
            string modelSha = Sha256(destModel);
            string drawingRel = null;
            string drawingSha = null;
            if (!string.IsNullOrEmpty(drawing) && File.Exists(drawing))
            {
                string destDrawing = Path.Combine(destDir, code + ".SLDDRW");
                File.Copy(drawing, destDrawing, true);
                drawingRel = ToStoredPath(destDrawing);
                drawingSha = Sha256(destDrawing);
            }
            long categoryId = _category.SelectedItem is CategoryItem ? ((CategoryItem)_category.SelectedItem).Id : 0L;
            if (categoryId <= 0)
            {
                var first = _db.One("SELECT id FROM category ORDER BY sort_order, name LIMIT 1");
                categoryId = first == null ? 0L : Convert.ToInt64(first["id"]);
            }
            long newId = _db.Execute(
                "INSERT INTO template (code, name, category_id, kind, param_level, model_path, " +
                "drawing_path, model_sha256, drawing_sha256, thumbnail_path, summary, status, " +
                "source_path, source_drawing_path, source_id, created_at, updated_at) " +
                "VALUES (@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14,@p15,@p16)",
                code, code, categoryId, "part", "basic", modelRel,
                drawingRel, modelSha, drawingSha, null,
                "导入：" + Path.GetFileName(model), "draft", model, drawing, targetSource.Id, Now(), Now());
            Status("已导入模板：" + code + "，正在校验关联尺寸…");
            // 导入后自动校验尺寸、建立参数关联；无 SolidWorks 或零件打不开时降级，保留 basic。
            Dictionary<string, object> linkResult;
            try
            {
                using (var service = new TplDirectService())
                    linkResult = service.LinkTemplateParams(code);
                Status("已导入并关联：" + code + " · " + LinkSummary(linkResult));
            }
            catch (Exception exc)
            {
                Status("已导入模板：" + code + "，但尺寸关联未完成（" + exc.Message +
                       "）。可在 SolidWorks 中选中该模板点“关联尺寸”重试。");
                TplDialog.Show(this, "导入后关联尺寸", exc);
            }
            RefreshAll();
            if (!FocusTemplate(newId))
                Status("已导入模板：" + code + "，但当前筛选未显示该模板；请清除筛选后查看。");
        }

        private void LinkSelectedDimensions(object sender, EventArgs e)
        {
            var row = Selected(_templateGrid);
            if (row == null)
            {
                MessageBox.Show(this, "请先在模板管理页选择一个模板。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string code = S(row["code"]);
            Status("正在校验并关联尺寸：" + code + "…（SolidWorks 可能短暂无响应）");
            try
            {
                using (var service = new TplDirectService())
                {
                    var result = service.LinkTemplateParams(code);
                    Status("关联完成：" + code + " · " + LinkSummary(result));
                }
                RefreshAll();
            }
            catch (Exception exc)
            {
                Status("关联尺寸失败：" + exc.Message);
                TplDialog.Show(this, "校验关联尺寸", exc);
            }
        }

        private void CaptureSelectedThumbnail(object sender, EventArgs e)
        {
            var row = Selected(_templateGrid);
            if (row == null)
            {
                MessageBox.Show(this, "请先在模板管理页选择一个模板。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string code = S(row["code"]);
            Status("正在从 SolidWorks 获取零件视图：" + code + "…");
            try
            {
                using (var service = new TplDirectService())
                {
                    var result = service.CaptureTemplateThumbnail(code);
                    Status("缩略图已生成：" + code + " · " + DirectJson.Str(result, "source") +
                           " " + Convert.ToString(result["width"]) + "x" +
                           Convert.ToString(result["height"]));
                }
                RefreshAll();
            }
            catch (Exception exc)
            {
                Status("生成缩略图失败：" + exc.Message);
                TplDialog.Show(this, "生成缩略图", exc);
            }
        }

        private void CaptureMissingThumbnails(object sender, EventArgs e)
        {
            Status("正在批量补全零件缩略图…（SolidWorks 可能短暂无响应）");
            try
            {
                using (var service = new TplDirectService())
                {
                    var result = service.CaptureMissingThumbnails();
                    Status("批量补全完成：成功 " + Convert.ToString(result["generated"]) +
                           " 个 / 失败 " + Convert.ToString(result["failed"]) + " 个");
                }
                RefreshAll();
            }
            catch (Exception exc)
            {
                Status("批量补全缩略图失败：" + exc.Message);
                TplDialog.Show(this, "批量补全缩略图", exc);
            }
        }

        private static string LinkSummary(Dictionary<string, object> result)
        {
            return string.Format("尺寸 {0} 个 / 关键 {1} 个 / 状态 {2} / 缩略图 {3}",
                Convert.ToInt64(result.ContainsKey("dimensions") ? result["dimensions"] : 0),
                Convert.ToInt64(result.ContainsKey("key_params") ? result["key_params"] : 0),
                DirectJson.Str(result, "param_level") ?? "basic",
                DirectJson.Str(result, "thumbnail") ?? "未生成");
        }

        private void ToggleStatus(object sender, EventArgs e)
        {
            var row = Selected(_templateGrid);
            if (row == null)
                return;
            string current = S(row["status"]);
            // 启用↔停用切换，直接决定模板是否出现在零件库主页面（主页面只显示 active）。
            string next = current == "active" ? "retired" : "active";
            _db.Execute("UPDATE template SET status=@p0, updated_at=@p1 WHERE id=@p2",
                next, Now(), Convert.ToInt64(row["id"]));
            Status("模板 " + S(row["code"]) + " 状态改为 " + StatusText(next));
            RefreshAll();
        }

        private void DeleteTemplate(object sender, EventArgs e)
        {
            var row = Selected(_templateGrid);
            if (row == null)
                return;
            string code = S(row["code"]);
            if (MessageBox.Show(this,
                    "将删除模板「" + code + "」的台账记录及其参数、截图、会话记录。\r\n" +
                    "template_lib 中的模型/图纸文件不会被删除。确定继续吗？",
                    "删除模板记录", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            long id = Convert.ToInt64(row["id"]);
            _db.Execute("DELETE FROM param_shot WHERE param_id IN (SELECT id FROM template_param WHERE template_id=@p0)", id);
            _db.Execute("DELETE FROM template_param WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM template_feature WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM template_tag WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM edit_session WHERE template_id=@p0", id);
            _db.Execute("DELETE FROM template WHERE id=@p0", id);
            Status("已删除模板记录：" + code + "（库文件保留）");
            RefreshAll();
        }

        private void Relink(bool model)
        {
            var row = Selected(_templateGrid);
            if (row == null)
            {
                MessageBox.Show(this, "请先在模板管理页选择一个模板。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var dlg = new OpenFileDialog
            {
                Title = model ? "选择库内的零件文件" : "选择库内的工程图文件",
                Filter = model ? "SolidWorks 文件 (*.SLDPRT;*.SLDASM)|*.SLDPRT;*.SLDASM" : "SolidWorks 工程图 (*.SLDDRW)|*.SLDDRW",
                InitialDirectory = _config.LibraryRoot
            };
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;
            string rel;
            string error;
            if (!TryRelative(dlg.FileName, out rel, out error))
            {
                MessageBox.Show(this, "只能关联模板库或模板源目录内的文件：" + error, "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string sha = Sha256(dlg.FileName);
            if (model)
                _db.Execute("UPDATE template SET model_path=@p0, model_sha256=@p1, updated_at=@p2 WHERE id=@p3",
                    rel, sha, Now(), Convert.ToInt64(row["id"]));
            else
                _db.Execute("UPDATE template SET drawing_path=@p0, drawing_sha256=@p1, updated_at=@p2 WHERE id=@p3",
                    rel, sha, Now(), Convert.ToInt64(row["id"]));
            Status("已重新关联" + (model ? "模型：" : "图纸：") + rel);
            RefreshAll();
        }

        private void PickPath(bool model)
        {
            Relink(model);
        }

        private void VerifyAll(object sender, EventArgs e)
        {
            RefreshAll();
            Status("已重新校验模型与图纸文件状态");
        }

        private void RepairSha(object sender, EventArgs e)
        {
            var row = Selected(_templateGrid);
            if (row == null)
            {
                MessageBox.Show(this, "请先在模板管理页选择一个模板。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            object modelSha = row.ContainsKey("model_sha256") ? row["model_sha256"] : DBNull.Value;
            object drawingSha = row.ContainsKey("drawing_sha256") ? row["drawing_sha256"] : DBNull.Value;
            string modelRel = S(row["model_path"]);
            string drawingRel = S(row["drawing_path"]);
            int fixedCount = 0;
            if (!string.IsNullOrEmpty(modelRel))
            {
                string full = ResolveLibraryPath(modelRel);
                if (full != null && File.Exists(full))
                {
                    modelSha = Sha256(full);
                    fixedCount++;
                }
            }
            if (!string.IsNullOrEmpty(drawingRel))
            {
                string full = ResolveLibraryPath(drawingRel);
                if (full != null && File.Exists(full))
                {
                    drawingSha = Sha256(full);
                    fixedCount++;
                }
            }
            if (fixedCount == 0)
            {
                MessageBox.Show(this, "选中的模板没有可校验的库内文件。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _db.Execute("UPDATE template SET model_sha256=@p0, drawing_sha256=@p1, updated_at=@p2 WHERE id=@p3",
                modelSha, drawingSha, Now(), Convert.ToInt64(row["id"]));
            Status("已修复 " + fixedCount + " 个 SHA256：" + S(row["code"]));
            RefreshAll();
        }

        private void ClearDrawingPath(object sender, EventArgs e)
        {
            var row = Selected(_templateGrid);
            if (row == null)
            {
                MessageBox.Show(this, "请先在模板管理页选择一个模板。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string rel = S(row["drawing_path"]);
            if (string.IsNullOrEmpty(rel))
            {
                Status("该模板没有图纸路径需要清理");
                return;
            }
            if (MessageBox.Show(this, "将清空该模板的图纸路径与 SHA256，确定吗？", "清理失效路径",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            _db.Execute("UPDATE template SET drawing_path=NULL, drawing_sha256=NULL, updated_at=@p0 WHERE id=@p1",
                Now(), Convert.ToInt64(row["id"]));
            Status("已清理图纸路径：" + S(row["code"]));
            RefreshAll();
        }

        private void OpenLibraryFolder(object sender, EventArgs e)
        {
            OpenFolder(_config.LibraryRoot);
        }

        private void OpenDrawingFolder(object sender, EventArgs e)
        {
            var row = Selected(_drawingGrid);
            if (row == null)
                return;
            string full = ResolveLibraryPath(S(row["drawing_path"]));
            if (full == null || !File.Exists(full))
            {
                MessageBox.Show(this, "图纸文件不存在或不在模板库目录内。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            OpenFolder(full);
        }

        private void OpenFolder(string path)
        {
            try
            {
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch (Exception exc)
            {
                Status("打开资源管理器失败：" + exc.Message);
            }
        }

        private void Status(string message)
        {
            if (_statusLabel != null)
                _statusLabel.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
        }

        // ------------------------------------------------------------ helpers --

        private static string S(object value)
        {
            return value == null || value == DBNull.Value ? "" : Convert.ToString(value);
        }

        private static string StatusText(string code)
        {
            switch (code)
            {
                case "active": return "启用";
                case "retired": return "停用";
                case "draft": return "草稿";
                default: return string.IsNullOrEmpty(code) ? "—" : code;
            }
        }

        private static string Now()
        {
            return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        }

        /// <summary>允许存放模板文件的目录：模板库根目录 + 所有已登记的模板源根目录。</summary>
        private List<string> AllowedRoots()
        {
            char sep = Path.DirectorySeparatorChar;
            var roots = new List<string>();
            roots.Add(Path.GetFullPath(_config.LibraryRoot).TrimEnd(sep, Path.AltDirectorySeparatorChar) + sep);
            foreach (var row in _db.Query("SELECT root_path FROM template_source"))
            {
                string rp = S(row["root_path"]);
                if (string.IsNullOrWhiteSpace(rp)) continue;
                try
                {
                    string prefix = Path.GetFullPath(rp).TrimEnd(sep, Path.AltDirectorySeparatorChar) + sep;
                    if (!roots.Exists(r => string.Equals(r, prefix, StringComparison.OrdinalIgnoreCase)))
                        roots.Add(prefix);
                }
                catch (Exception) { }
            }
            return roots;
        }

        private bool IsAllowedPath(string full)
        {
            foreach (string prefix in AllowedRoots())
                if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>台账路径解析：历史相对路径按库根解析；绝对路径须在库根或某个模板源下。</summary>
        private string ResolveLibraryPath(string stored)
        {
            if (string.IsNullOrEmpty(stored))
                return null;
            string full = Path.IsPathRooted(stored)
                ? Path.GetFullPath(stored)
                : Path.GetFullPath(Path.Combine(_config.LibraryRoot, stored));
            return IsAllowedPath(full) ? full : null;
        }

        /// <summary>入库路径：库根内保存相对路径（兼容历史），模板源目录内保存绝对路径。</summary>
        private string ToStoredPath(string fullPath)
        {
            string root = Path.GetFullPath(_config.LibraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(fullPath);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
            if (IsAllowedPath(full))
                return full;
            throw new InvalidOperationException("文件不在模板库或模板源目录内：" + fullPath);
        }

        private bool TryRelative(string text, out string relative, out string error)
        {
            relative = null;
            error = null;
            if (string.IsNullOrEmpty(text))
                return true;
            try
            {
                relative = Path.IsPathRooted(text)
                    ? (IsAllowedPath(Path.GetFullPath(text)) ? Path.GetFullPath(text) : null)
                    : text.Replace('\\', '/');
                if (relative == null || ResolveLibraryPath(relative) == null)
                {
                    error = "路径越出模板库/模板源目录";
                    return false;
                }
                return true;
            }
            catch (Exception exc)
            {
                error = exc.Message;
                return false;
            }
        }

        private static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private string ThumbState(string relative)
        {
            if (string.IsNullOrEmpty(relative))
                return "无";
            string full = ResolveLibraryPath(relative);
            if (full == null || !File.Exists(full))
                return "缺失";
            return "有";
        }

        private string FileState(string relative, string expected)
        {
            if (string.IsNullOrEmpty(relative))
                return "无";
            string full = ResolveLibraryPath(relative);
            if (full == null)
                return "越界";
            if (!File.Exists(full))
                return "缺失";
            string key = relative + "|" + S(expected);
            string cached;
            if (_fileStateCache.TryGetValue(key, out cached))
                return cached;
            string state;
            try
            {
                string actual = Sha256(full);
                state = string.Equals(actual, S(expected), StringComparison.OrdinalIgnoreCase)
                    ? "有效" : "哈希不符";
            }
            catch (Exception)
            {
                state = "读取失败";
            }
            _fileStateCache[key] = state;
            return state;
        }

        // --------------------------------------------------------- 模板源管理 --

        private sealed class SourceEditForm : Form
        {
            private readonly TextBox _label = new TextBox { Dock = DockStyle.Fill };
            private readonly TextBox _path = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
            private readonly Button _browse = new Button
            { Text = "浏览…", Width = 70, Dock = DockStyle.Right };
            private readonly TextBox _note = new TextBox { Dock = DockStyle.Fill };

            public string LabelValue { get { return _label.Text.Trim(); } }
            public string PathValue { get { return _path.Text.Trim(); } }
            public string NoteValue { get { return _note.Text.Trim(); } }

            public SourceEditForm(string title, string label, string path, string note)
            {
                Text = title;
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MinimizeBox = false;
                MaximizeBox = false;
                ShowInTaskbar = false;
                Size = new Size(520, 215);
                Font = new Font("Microsoft YaHei UI", 9F);
                var root = new TableLayoutPanel
                { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(12) };
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60F));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                _label.Text = label ?? "";
                _path.Text = path ?? "";
                _note.Text = note ?? "";
                _browse.Click += delegate
                {
                    using (var dlg = new FolderBrowserDialog())
                    {
                        dlg.Description = "选择模板源目录";
                        if (Directory.Exists(_path.Text)) dlg.SelectedPath = _path.Text;
                        if (dlg.ShowDialog(this) == DialogResult.OK) _path.Text = dlg.SelectedPath;
                    }
                };
                var pathHost = new Panel { Dock = DockStyle.Fill };
                var pathBox = new TableLayoutPanel
                { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
                pathBox.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                pathBox.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74F));
                pathBox.Controls.Add(_path, 0, 0);
                pathBox.Controls.Add(_browse, 1, 0);
                pathHost.Controls.Add(pathBox);
                root.Controls.Add(new Label { Text = "名称", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
                root.Controls.Add(_label, 1, 0);
                root.Controls.Add(new Label { Text = "源地址", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
                root.Controls.Add(pathHost, 1, 1);
                root.Controls.Add(new Label { Text = "备注", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 2);
                root.Controls.Add(_note, 1, 2);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
                var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 76 };
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 76 };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                root.Controls.Add(buttons, 1, 3);
                Controls.Add(root);
                AcceptButton = ok;
                CancelButton = cancel;
            }
        }

        private void ManageSources(object sender, EventArgs e)
        {
            using (var dialog = new Form())
            {
                dialog.Text = "模板源管理";
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.MinimumSize = new Size(560, 380);
                dialog.Size = new Size(680, 440);
                dialog.Font = new Font("Microsoft YaHei UI", 9F);

                var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
                var actions = new FlowLayoutPanel
                {
                    Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.LeftToRight,
                    Padding = new Padding(6), BackColor = Color.FromArgb(247, 250, 255)
                };
                var add = new Button { Text = "添加源", Width = 84 };
                var edit = new Button { Text = "编辑", Width = 70 };
                var remove = new Button { Text = "删除", Width = 70 };
                var close = new Button { Text = "关闭", Width = 70, DialogResult = DialogResult.OK };
                actions.Controls.AddRange(new Control[] { add, edit, remove, close });

                Func<Dictionary<string, object>, string> describe = row =>
                    S(row["label"]) + "  [" + S(row["root_path"]) + "]";

                Action reload = () =>
                {
                    var rows = _db.Query(
                        "SELECT s.*, (SELECT COUNT(*) FROM template t WHERE t.source_id=s.id) AS templates " +
                        "FROM template_source s ORDER BY s.code");
                    list.Items.Clear();
                    foreach (var row in rows)
                        list.Items.Add(new SourceItem(Convert.ToInt64(row["id"]),
                            describe(row), S(row["root_path"])) { Tag = row });
                    LoadSources();
                    LoadTemplates();
                    _tips.SetToolTip(list, "共 " + rows.Count + " 个模板源；模板归属在右侧“模板源”下拉中切换，保存后生效");
                };
                reload();

                add.Click += delegate
                {
                    using (var form = new SourceEditForm("新增模板源", "", "", ""))
                    {
                        if (form.ShowDialog(dialog) != DialogResult.OK) return;
                        if (string.IsNullOrEmpty(form.LabelValue) || string.IsNullOrEmpty(form.PathValue))
                        {
                            MessageBox.Show(dialog, "名称与源地址都不能为空。", "提示",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        if (!Directory.Exists(form.PathValue))
                        {
                            MessageBox.Show(dialog, "源目录不存在：" + form.PathValue, "提示",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        string code = "SRC-" + DateTime.Now.ToString("yyyyMMddHHmmss") + "-" +
                            Guid.NewGuid().ToString("N").Substring(0, 4).ToUpperInvariant();
                        long sourceId = _db.Execute(
                            "INSERT INTO template_source (code,label,root_path,note,created_at) " +
                            "VALUES (@p0,@p1,@p2,@p3,@p4)", code, form.LabelValue, form.PathValue,
                            string.IsNullOrEmpty(form.NoteValue) ? null : form.NoteValue, Now());
                        reload();
                        // 新增后聚焦到刚添加的源，避免列表刷新后焦点丢失。
                        for (int i = 0; i < list.Items.Count; i++)
                        {
                            var item = list.Items[i] as SourceItem;
                            if (item != null && item.Id == sourceId)
                            { list.SelectedIndex = i; break; }
                        }
                        Status("已新增模板源：" + form.LabelValue);
                    }
                };
                edit.Click += delegate
                {
                    var item = list.SelectedItem as SourceItem;
                    if (item == null)
                    {
                        MessageBox.Show(dialog, "请先选择一个模板源。", "提示",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    var row = (Dictionary<string, object>)item.Tag;
                    using (var form = new SourceEditForm("编辑模板源",
                        S(row["label"]), S(row["root_path"]), S(row["note"])))
                    {
                        if (form.ShowDialog(dialog) != DialogResult.OK) return;
                        if (string.IsNullOrEmpty(form.LabelValue) || string.IsNullOrEmpty(form.PathValue))
                        {
                            MessageBox.Show(dialog, "名称与源地址都不能为空。", "提示",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        _db.Execute("UPDATE template_source SET label=@p0, root_path=@p1, note=@p2 WHERE id=@p3",
                            form.LabelValue, form.PathValue,
                            string.IsNullOrEmpty(form.NoteValue) ? null : form.NoteValue, item.Id);
                        reload();
                        Status("已更新模板源：" + form.LabelValue);
                    }
                };
                remove.Click += delegate
                {
                    var item = list.SelectedItem as SourceItem;
                    if (item == null)
                    {
                        MessageBox.Show(dialog, "请先选择一个模板源。", "提示",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    long used = Convert.ToInt64(_db.One(
                        "SELECT COUNT(*) AS n FROM template WHERE source_id=@p0", item.Id)["n"]);
                    if (used > 0)
                    {
                        MessageBox.Show(dialog, "该源下仍有 " + used + " 个模板，请先把它们切换到其它源。",
                            "无法删除", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (MessageBox.Show(dialog, "确定删除模板源：" + S(((Dictionary<string, object>)item.Tag)["label"]) + "？",
                            "删除模板源", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                        return;
                    _db.Execute("DELETE FROM template_source WHERE id=@p0", item.Id);
                    reload();
                    Status("已删除模板源");
                };

                dialog.Controls.Add(list);
                dialog.Controls.Add(actions);
                dialog.ShowDialog(this);
            }
        }
    }
}
