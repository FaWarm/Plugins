using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SwTplAddin
{
    /// <summary>
    /// TaskPane 控件：模板浏览 → 打开副本 → 参数面板（关键/派生/其他 + 截图联动）→
    /// 改参/定位/撤销/保存/关闭。所有 SolidWorks 操作都经本地网关串行执行。
    /// </summary>
    [ComVisible(true)]
    [Guid("B3C9F1D2-8A44-4F6B-A1E0-2D7C5E9B4A63")]
    [ProgId("SwTplAddin.SwTplPane")]
    public class SwTplPane : UserControl
    {
        private readonly TplDirectService _service = new TplDirectService();

        private ListView _list;
        private SplitContainer _split;
        private PictureBox _thumb;
        private Label _title;
        private Label _meta;
        private DataGridView _grid;
        private Label _caption;
        private TextBox _log;
        private Button _openBtn, _applyBtn, _locateBtn, _undoBtn, _saveBtn, _closeBtn;
        private Button _manageBtn;
        private Button _drawingOpenBtn, _drawingDiffBtn, _drawingApplyBtn;
        private Button _saveToFolderBtn, _browseFolderBtn;
        private TextBox _drawingNo, _outputFolder;
        private ToolTip _tips;

        // 按钮图标资源目录：相对插件 DLL 所在目录（Add-in 由 SolidWorks 以 COM 方式
        // 加载，AppDomain.BaseDirectory 可能指向 SW 安装目录，必须用程序集自身位置）。
        private static string IconDir
        {
            get
            {
                // 依次尝试：程序集目录 → AppDomain 基目录 → %LOCALAPPDATA%\SwTplAddin。
                var candidates = new System.Collections.Generic.List<string>();
                try
                {
                    string loc = typeof(SwTplPane).Assembly.Location;
                    if (!string.IsNullOrEmpty(loc)) candidates.Add(Path.GetDirectoryName(loc));
                }
                catch { }
                candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
                candidates.Add(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SwTplAddin"));
                foreach (string dir in candidates)
                {
                    if (!string.IsNullOrEmpty(dir) &&
                        File.Exists(Path.Combine(dir, "icons", "btn_open.png")))
                        return Path.Combine(dir, "icons");
                }
                return Path.Combine(candidates[0] ?? ".", "icons");
            }
        }
        private readonly Dictionary<string, Image> _buttonIconCache = new Dictionary<string, Image>();

        private readonly Dictionary<string, Image> _imageCache = new Dictionary<string, Image>();
        private Dictionary<string, object> _detail;
        private string _selectedCode;
        private int _sessionId;
        private bool _busy;
        private bool _hasDrawing;
        private string _drawingPath;

        public SwTplPane()
        {
            BuildUi();
            Load += delegate
            {
                // TaskPane 宽度由 SolidWorks 控制（通常仅 240px 左右）。
                // 左右分栏必须按比例，否则详情区会被挤到面板外，参数和值完全看不到。
                LayoutForWidth();
                Resize += delegate { LayoutForWidth(); };
                RefreshAll();
            };
        }

        // ---------------------------------------------------------------- UI --

        private Orientation _lastOrientation = Orientation.Vertical;

        private void LayoutForWidth()
        {
            if (_split == null || _split.Width <= 0)
                return;
            // 面板过窄时左右分栏会让详情区不可用，改为上下布局：列表在上，详情在下。
            Orientation wanted = _split.Width < 460 ? Orientation.Horizontal : Orientation.Vertical;
            if (wanted != _lastOrientation)
            {
                _split.Orientation = wanted;
                _lastOrientation = wanted;
            }
            if (wanted == Orientation.Vertical)
                _split.SplitterDistance = Convert.ToInt32(_split.Width * 0.42);
            else
                _split.SplitterDistance = Convert.ToInt32(_split.Height * 0.42);
        }

        private void BuildUi()
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9F);
            Dock = DockStyle.Fill;
            _tips = new ToolTip
            {
                AutoPopDelay = 8000,
                InitialDelay = 400,
                ShowAlways = true
            };

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = Color.White
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 图标按钮：按 3D / 2D / 刷新 / 交付 分组，浅色底和分类标签让用途一眼可辨。
            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                Margin = new Padding(2, 1, 2, 1), Padding = Padding.Empty,
                BackColor = Color.FromArgb(247, 250, 255)
            };
            _openBtn = MakeIconButton("btn_open", "打开零件副本", delegate { OpenSelected(); });
            _applyBtn = MakeActionButton("btn_apply", "应用尺寸", "把表格中的值写入选中尺寸并重建模型", delegate { ApplyParam(); });
            _locateBtn = MakeIconButton("btn_locate", "定位尺寸（在模型中高亮）", delegate { LocateSelected(); });
            _undoBtn = MakeIconButton("btn_undo", "撤销上一次改参", delegate { Undo(); });
            _saveBtn = MakeIconButton("btn_save", "保存副本", delegate { SaveCopy(); });
            _closeBtn = MakeIconButton("btn_close", "关闭副本", delegate { CloseCopy(); });
            var refreshBtn = MakeIconButton("btn_refresh", "刷新模板列表", delegate { RefreshAll(); });
            _manageBtn = MakeIconButton("btn_manage", "模板与图纸管理", delegate { ShowManager(); });
            // 3D 按钮已下沉到缩略图右侧的一栏，顶部只保留全局操作。
            toolbar.Controls.AddRange(new Control[]
            {
                MakeGroupLabel("刷新", Color.FromArgb(241, 245, 249), Color.FromArgb(71, 85, 105)),
                refreshBtn,
                MakeSeparator(),
                MakeGroupLabel("管理", Color.FromArgb(254, 243, 199), Color.FromArgb(180, 83, 9)),
                _manageBtn
            });

            var toolbar2 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                Margin = new Padding(2, 1, 2, 1), Padding = Padding.Empty,
                BackColor = Color.FromArgb(246, 252, 252)
            };
            _drawingOpenBtn = MakeIconButton("btn_drawing", "打开图纸副本", delegate { OpenDrawing(); });
            _drawingDiffBtn = MakeIconButton("btn_diff", "图纸差异检查", delegate { DiffDrawing(); });
            _drawingApplyBtn = MakeActionButton("btn_sync", "图纸同步", "把零件变更同步到图纸尺寸与标题栏", delegate { ApplyDrawing(); });
            _drawingNo = new TextBox
            {
                Dock = DockStyle.Fill,
                MinimumSize = new Size(60, 23),
                Margin = new Padding(2, 2, 2, 2)
            };
            _tips.SetToolTip(_drawingNo, "留空则沿用原文件名；填写后零件与图纸均用此图号命名（另存到时生效）");
            string desktopTest = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SW-Tpl-Test");
            _outputFolder = new TextBox
            {
                Dock = DockStyle.Fill,
                Text = desktopTest,
                MinimumSize = new Size(100, 23),
                Margin = new Padding(2, 2, 2, 2)
            };
            _tips.SetToolTip(_outputFolder, "另存目标文件夹（零件 + 图纸）");
            _browseFolderBtn = MakeIconButton("btn_folder", "选择另存文件夹", delegate { BrowseFolder(); });
            _saveToFolderBtn = MakeActionButton("btn_savetofolder", "另存到",
                "把零件副本和图纸副本一起另存到下方文件夹", delegate { SaveToFolder(); });
            _saveToFolderBtn.Width = 80;
            toolbar2.Controls.AddRange(new Control[]
            {
                MakeGroupLabel("2D", Color.FromArgb(207, 250, 254), Color.FromArgb(8, 145, 178)),
                _drawingOpenBtn, _drawingDiffBtn
            });

            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical
            };

            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                GridLines = true
            };
            // 列宽使用自适应，避免窄面板里编码/名称被截断需要横向滚动。
            _list.Columns.Add("编码", 108);
            _list.Columns.Add("名称", 108);
            _list.Columns.Add("分类", 76);
            _list.Columns.Add("模板源", 88);
            _list.Columns.Add("参数", 44);
            _list.SelectedIndexChanged += delegate { OnTemplateSelected(); };

            var right = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4
            };
            // 头部只放缩略图 + 标题/分类信息；3D 按钮单独占一行，避免窄面板下被截断。
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 78F));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            // 移除尺寸截图预览后，底部动作区按内容高度自适应，把空间让给参数表。
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _thumb = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle,
                Cursor = Cursors.Hand
            };
            _tips.SetToolTip(_thumb, "点击放大查看缩略图");
            _thumb.Click += delegate { ShowImageZoom(_thumb.Image, "模板缩略图"); };
            // 缩略图右侧只放标题/分类信息；3D 副本按钮改到下一行独立显示。
            var headerText = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 1,
                Margin = Padding.Empty
            };
            headerText.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            var titlePanel = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            _title = new Label { Dock = DockStyle.Top, Font = new Font(Font, FontStyle.Bold), Height = 22, Text = "未选择模板" };
            _meta = new Label { Dock = DockStyle.Fill, Text = "" };
            titlePanel.Controls.Add(_meta);
            titlePanel.Controls.Add(_title);

            var d3Row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 5,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = new Padding(0, 1, 0, 0),
                BackColor = Color.FromArgb(247, 250, 255)
            };
            for (int i = 0; i < 5; i++)
                d3Row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            d3Row.Controls.Add(_openBtn, 0, 0);
            d3Row.Controls.Add(_locateBtn, 1, 0);
            d3Row.Controls.Add(_undoBtn, 2, 0);
            d3Row.Controls.Add(_saveBtn, 3, 0);
            d3Row.Controls.Add(_closeBtn, 4, 0);
            _tips.SetToolTip(d3Row, "3D 副本操作：打开 / 定位尺寸 / 撤销 / 保存 / 关闭");

            headerText.Controls.Add(titlePanel, 0, 0);
            header.Controls.Add(_thumb, 0, 0);
            header.Controls.Add(headerText, 1, 0);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = Color.White
            };
            // TaskPane 宽度由 SolidWorks 控制，通常很窄；“值”列必须留出足够宽度，
            // 否则用户看不到当前尺寸，无法确认改参结果。
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "group", HeaderText = "组", FillWeight = 13, ReadOnly = true
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "param", HeaderText = "参数", FillWeight = 32, ReadOnly = true
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "value", HeaderText = "值", FillWeight = 38, MinimumWidth = 52
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "unit", HeaderText = "单位", FillWeight = 17, MinimumWidth = 34, ReadOnly = true
            });
            _tips.SetToolTip(_grid, "未打开副本时参数详情只读；打开零件副本后可直接编辑“值”列");
            _grid.SelectionChanged += delegate { OnParamSelected(); };
            _grid.CurrentCellChanged += delegate { OnParamSelected(); };
            _grid.CellDoubleClick += delegate { LocateSelected(); };

            // 只保留当前尺寸文字和上下文操作行，不再占用高度显示尺寸截图预览。
            var actionPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Margin = Padding.Empty
            };
            for (int i = 0; i < 4; i++)
                actionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _caption = new Label
            {
                Dock = DockStyle.Fill,
                Height = 20,
                Text = "未选择尺寸",
                TextAlign = ContentAlignment.MiddleLeft
            };
            _tips.SetToolTip(_caption, "当前选中的尺寸名和值");

            // 当前尺寸下方集中放上下文相关的操作：尺寸应用 / 2D 同步 / 图号 / 交付。
            var dimensionRow = MakeActionRow(Color.FromArgb(247, 250, 255), 3, -1);
            dimensionRow.Controls.Add(
                MakeGroupLabel("尺寸", Color.FromArgb(219, 234, 254), Color.FromArgb(29, 78, 216)), 0, 0);
            dimensionRow.Controls.Add(_applyBtn, 1, 0);
            dimensionRow.Controls.Add(_drawingApplyBtn, 2, 0);

            var saveRow = MakeActionRow(Color.FromArgb(246, 252, 252), 2, 1);
            saveRow.Controls.Add(
                MakeGroupLabel("图号", Color.FromArgb(207, 250, 254), Color.FromArgb(8, 145, 178)), 0, 0);
            saveRow.Controls.Add(_drawingNo, 1, 0);

            var deliverRow = MakeActionRow(Color.FromArgb(255, 251, 235), 4, 1);
            deliverRow.Controls.Add(
                MakeGroupLabel("交付", Color.FromArgb(254, 243, 199), Color.FromArgb(180, 83, 9)), 0, 0);
            deliverRow.Controls.Add(_outputFolder, 1, 0);
            deliverRow.Controls.Add(_browseFolderBtn, 2, 0);
            deliverRow.Controls.Add(_saveToFolderBtn, 3, 0);

            actionPanel.Controls.Add(_caption, 0, 0);
            actionPanel.Controls.Add(dimensionRow, 0, 1);
            actionPanel.Controls.Add(saveRow, 0, 2);
            actionPanel.Controls.Add(deliverRow, 0, 3);

            right.Controls.Add(header, 0, 0);
            right.Controls.Add(d3Row, 0, 1);
            right.Controls.Add(_grid, 0, 2);
            right.Controls.Add(actionPanel, 0, 3);

            _split.Panel1.Controls.Add(_list);
            _split.Panel2.Controls.Add(right);

            // 底部只保留一行最新日志：比原来的多行日志框 + 状态栏节省约 40px。
            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = false,
                ReadOnly = true,
                Height = 24,
                ScrollBars = ScrollBars.None,
                Text = "直连服务就绪…",
                BackColor = Color.FromArgb(250, 250, 250),
                BorderStyle = BorderStyle.FixedSingle
            };
            _tips.SetToolTip(_log, "最近一条操作日志（只显示最新一行）");

            root.Controls.Add(toolbar, 0, 0);
            root.Controls.Add(toolbar2, 0, 1);
            root.Controls.Add(_split, 0, 2);
            root.Controls.Add(_log, 0, 3);
            Controls.Add(root);

            UpdateButtons();
            ResumeLayout(true);
        }

        private static Button MakeButton(string text, EventHandler onClick)
        {
            var button = new Button { Text = text, AutoSize = true, Height = 26 };
            button.Click += onClick;
            return button;
        }

        /// <summary>工具栏分组标签：用极小的色块区分 3D / 2D / 刷新 / 交付。</summary>
        private static Label MakeGroupLabel(string text, Color back, Color fore)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold),
                ForeColor = fore,
                BackColor = back,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(3, 1, 3, 1),
                Margin = new Padding(2, 4, 1, 2)
            };
        }

        private static Label MakeSeparator()
        {
            return new Label
            {
                Width = 1,
                Height = 20,
                BackColor = Color.LightGray,
                Margin = new Padding(2, 3, 2, 0)
            };
        }

        /// <summary>尺寸预览区的一行操作：标签 + 输入框/按钮按列对齐。</summary>
        private static TableLayoutPanel MakeActionRow(Color back, int columns, int percentColumn)
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = columns,
                RowCount = 1,
                BackColor = back,
                Margin = Padding.Empty,
                Padding = new Padding(2, 1, 2, 1)
            };
            for (int i = 0; i < columns; i++)
            {
                bool stretch = i == percentColumn;
                panel.ColumnStyles.Add(new ColumnStyle(
                    stretch ? SizeType.Percent : SizeType.AutoSize,
                    stretch ? 100F : 0F));
            }
            return panel;
        }

        /// <summary>
        /// 尺寸预览区的动作按钮：图标 + 短文字，放在当前尺寸旁边更符合操作上下文。
        /// </summary>
        private Button MakeActionButton(string iconName, string text, string tip, EventHandler onClick)
        {
            Image icon = LoadButtonIcon(iconName);
            // 动作按钮同时显示图标和中文：把图标缩到 16px，并显式指定“图在前、文在后”，
            // 避免 WinForms 默认把文字居中后压到图标上。
            if (icon != null && (icon.Width != 16 || icon.Height != 16))
            {
                var small = new Bitmap(16, 16);
                using (var g = Graphics.FromImage(small))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(icon, new Rectangle(0, 0, 16, 16));
                }
                icon = small;
            }
            var button = new Button
            {
                Text = text,
                Image = icon,
                ImageAlign = ContentAlignment.MiddleLeft,
                TextAlign = ContentAlignment.MiddleLeft,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                Width = 84,
                Height = 24,
                Margin = new Padding(2, 1, 2, 1),
                Padding = new Padding(2, 0, 1, 0),
                UseVisualStyleBackColor = true
            };
            _tips.SetToolTip(button, tip);
            button.Click += onClick;
            return button;
        }

        /// <summary>
        /// 生成一个紧凑的图标按钮：加载按语义绘制的 PNG 图标，中文说明放到 ToolTip。
        /// 图标文件缺失时回退为文字按钮，保证任何环境都可用。
        /// </summary>
        private Button MakeIconButton(string iconName, string text, EventHandler onClick)
        {
            Image icon = LoadButtonIcon(iconName);
            Button button;
            if (icon != null)
            {
                button = new Button
                {
                    Image = icon,
                    ImageAlign = ContentAlignment.MiddleCenter,
                    // 20x20 透明图标 + 26x24 按钮：比原来的 34x30 明显收紧，
                    // 在窄 TaskPane 中两行工具栏不会显得拥挤。
                    Width = 26,
                    Height = 24,
                    Margin = new Padding(1, 1, 1, 1),
                    Padding = Padding.Empty,
                    UseVisualStyleBackColor = true
                };
            }
            else
            {
                button = new Button { Text = text, AutoSize = true, Height = 26 };
            }
            // 图标和文字两种形态都设置 ToolTip，图标缺失回退时也不会丢提示。
            _tips.SetToolTip(button, text);
            button.Click += onClick;
            return button;
        }

        private Image LoadButtonIcon(string iconName)
        {
            Image cached;
            if (_buttonIconCache.TryGetValue(iconName, out cached))
                return cached;
            string path = Path.Combine(IconDir, iconName + ".png");
            if (!File.Exists(path))
                return null;
            try
            {
                // 先读入内存再克隆，避免文件流/句柄被 SolidWorks 占用时无法读取。
                Image img;
                using (var stream = new MemoryStream(File.ReadAllBytes(path)))
                    img = new Bitmap(stream);
                _buttonIconCache[iconName] = img;
                return img;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>点击缩略图/尺寸截图：弹出可缩放、可拖动的独立大图窗口。</summary>
        private static void ShowImageZoom(Image image, string title)
        {
            if (image == null)
                return;
            using (var viewer = new ImageViewerForm(image, title))
                viewer.ShowDialog();
        }

        // ------------------------------------------------------------ gateway --

        private void RefreshAll()
        {
            RunAsync("加载模板", delegate
            {
                // 主页面只展示已启用的模板；草稿/停用模板仍在管理弹窗中可见可维护。
                return new object[] { _service.Health(), _service.ListTemplates("active") };
            }, delegate(object result)
            {
                var payload = (object[])result;
                var health = (Dictionary<string, object>)payload[0];
                var listing = (Dictionary<string, object>)payload[1];
                FillTemplates(DirectJson.Rows(listing, "templates"));
                Log(string.Format("直连模式 · 已启用模板 {0} 个（全部 {1} 个在管理弹窗） · SolidWorks {2}",
                    DirectJson.Str(listing, "count") ?? "0",
                    DirectJson.Str(health, "templates") ?? "0",
                    DirectJson.Bool(health, "sw_connected") ? "已连接" : "未连接（仅浏览）"));
            });
        }

        /// <summary>打开独立的模板与图纸管理弹窗；关闭后立即刷新模板列表。</summary>
        private void ShowManager()
        {
            try
            {
                using (var manager = new LibraryManagerForm())
                    manager.ShowDialog(this);
                RefreshAll();
            }
            catch (Exception exc)
            {
                Log("打开管理窗口失败：" + exc.Message);
                TplDialog.Show(this, "打开管理窗口", exc);
            }
        }

        private static string SourceLabel(Dictionary<string, object> item)
        {
            string label = DirectJson.Str(item, "source_label");
            if (!string.IsNullOrEmpty(label))
                return label;
            string original = DirectJson.Str(item, "source_path");
            if (string.IsNullOrEmpty(original))
                return "—";
            try
            {
                string dir = Path.GetDirectoryName(original);
                return string.IsNullOrEmpty(dir) ? original : Path.GetFileName(dir);
            }
            catch (Exception) { return original; }
        }

        private void FillTemplates(List<Dictionary<string, object>> templates)
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var item in templates)
            {
                var row = new ListViewItem(DirectJson.Str(item, "code"));
                row.SubItems.Add(DirectJson.Str(item, "name"));
                row.SubItems.Add(DirectJson.Str(item, "category"));
                row.SubItems.Add(SourceLabel(item));
                row.SubItems.Add(DirectJson.Str(item, "params"));
                row.Tag = item;
                _list.Items.Add(row);
            }
            _list.EndUpdate();
        }

        private void OnTemplateSelected()
        {
            if (_list.SelectedItems.Count == 0)
                return;
            var item = (Dictionary<string, object>)_list.SelectedItems[0].Tag;
            var code = DirectJson.Str(item, "code");
            _selectedCode = code;
            _hasDrawing = DirectJson.Bool(item, "has_drawing");
            _drawingPath = null;
            _title.Text = string.Format("{0}  {1}", code, DirectJson.Str(item, "name"));
            _tips.SetToolTip(_title, _title.Text);
            _meta.Text = string.Format("分类：{0}    模板源：{1}    参数：{2}    截图：{3}    图纸：{4}",
                DirectJson.Str(item, "category") ?? "-",
                SourceLabel(item),
                DirectJson.Str(item, "params") ?? "0",
                DirectJson.Str(item, "shots") ?? "0",
                DirectJson.Bool(item, "has_drawing") ? "有" : "无");
            _tips.SetToolTip(_meta, "模板源地址：" + (DirectJson.Str(item, "source_root") ?? "未指定"));
            _thumb.Image = null;
            _grid.Rows.Clear();
            _detail = null;
            UpdateButtons();
            LoadDetail(code);
            LoadImage(DirectJson.Str(item, "thumb_url"), _thumb);
        }

        private void LoadDetail(string code)
        {
            RunAsync("加载详情", delegate
            {
                return _service.TemplateDetail(code);
            }, delegate(object result)
            {
                var detail = (Dictionary<string, object>)result;
                if (_selectedCode != code)
                    return;
                _detail = detail;
                FillParams(DirectJson.Rows(detail, "params"));
                Log("已加载详情：" + code);
            });
        }

        private void FillParams(List<Dictionary<string, object>> params_)
        {
            _grid.Rows.Clear();
            foreach (var param in params_)
            {
                string group = DirectJson.Bool(param, "is_key")
                    ? "关键"
                    : (DirectJson.Str(param, "source") == "equation" ? "派生" : "其他");
                var index = _grid.Rows.Add(
                    group,
                    DirectJson.Str(param, "name"),
                    DirectJson.Str(param, "value"),
                    DirectJson.Str(param, "unit"));
                _grid.Rows[index].Tag = param;
            }
            if (_grid.Rows.Count > 0)
            {
                _grid.ClearSelection();
                _grid.Rows[0].Selected = true;
                OnParamSelected();
            }
        }

        private void OnParamSelected()
        {
            var param = SelectedParam();
            if (param == null)
                return;
            _caption.Text = string.Format("{0} = {1} {2}",
                DirectJson.Str(param, "name"),
                DirectJson.Str(param, "value"),
                DirectJson.Str(param, "unit") ?? "");
            _tips.SetToolTip(_caption, _caption.Text);
        }

        private Dictionary<string, object> SelectedParam()
        {
            if (_grid.SelectedRows.Count == 0)
                return null;
            return _grid.SelectedRows[0].Tag as Dictionary<string, object>;
        }

        private void LoadImage(string url, PictureBox target)
        {
            if (string.IsNullOrEmpty(url))
                return;
            Image cached;
            if (_imageCache.TryGetValue(url, out cached))
            {
                target.Image = cached;
                return;
            }
            Task.Run(delegate
            {
                try
                {
                    var bytes = _service.Image(url);
                    OnUi(delegate
                    {
                        using (var stream = new MemoryStream(bytes))
                        {
                            _imageCache[url] = Image.FromStream(stream);
                            target.Image = _imageCache[url];
                        }
                    });
                }
                catch (Exception exc)
                {
                    OnUi(delegate { Log("图片加载失败：" + exc.Message); });
                }
            });
        }

        // ----------------------------------------------------------- session --

        private void OpenSelected()
        {
            if (_selectedCode == null)
                return;
            RunAsync("打开副本", delegate
            {
                return _service.OpenTemplate(_selectedCode, Environment.UserName);
            }, delegate(object result)
            {
                var opened = (Dictionary<string, object>)result;
                _sessionId = (int)DirectJson.Num(opened, "session_id", 0);
                _hasDrawing = DirectJson.Bool(opened, "has_drawing");
                Log("副本已打开：" + DirectJson.Str(opened, "copy_path"));
                if (_hasDrawing)
                    Log("该模板有配对图纸：可“打开图纸”→“差异检查”→“应用2D同步”");
                UpdateButtons();
            });
        }

        private void ApplyParam()
        {
            var param = SelectedParam();
            if (param == null || _sessionId == 0)
                return;
            var cell = _grid.SelectedRows[0].Cells["value"];
            double value;
            if (!double.TryParse(Convert.ToString(cell.Value), out value))
            {
                var bad = new TplUserException("尺寸值不是数字：" + cell.Value, "入参校验",
                    "请输入普通数字（例如 25 或 25.5），不要留空或输入文字。");
                Log("值不是数字：" + cell.Value);
                TplDialog.Show(this, "应用改参", bad);
                return;
            }
            var name = DirectJson.Str(param, "name");
            RunAsync("应用改参", delegate
            {
                return _service.SetParam(_sessionId, name, value);
            }, delegate(object result)
            {
                var changed = (Dictionary<string, object>)result;
                Log(string.Format("改参 {0} → {1}；重建{2}", name, value,
                    DirectJson.Bool(changed, "rebuild_ok") ? "成功" : "未完成"));
                param["value"] = value;
                cell.Value = value;
            });
        }

        private void LocateSelected()
        {
            var param = SelectedParam();
            if (param == null || _sessionId == 0)
                return;
            var name = DirectJson.Str(param, "name");
            RunAsync("定位尺寸", delegate
            {
                return _service.Locate(_sessionId, name);
            }, delegate(object result)
            {
                var located = (Dictionary<string, object>)result;
                Log(string.Format("定位 {0}：选中={1} 缩放={2}",
                    name, DirectJson.Bool(located, "selected"),
                    DirectJson.Bool(located, "zoomed")));
            });
        }

        private void Undo()
        {
            if (_sessionId == 0)
                return;
            RunAsync("撤销", delegate
            {
                return _service.Undo(_sessionId);
            }, delegate(object result)
            {
                var undone = (Dictionary<string, object>)result;
                var change = undone.ContainsKey("undone")
                    ? undone["undone"] as Dictionary<string, object> : null;
                if (change != null)
                {
                    var name = DirectJson.Str(change, "param");
                    var before = DirectJson.Num(change, "before", double.NaN);
                    foreach (DataGridViewRow row in _grid.Rows)
                    {
                        var param = row.Tag as Dictionary<string, object>;
                        if (param != null && DirectJson.Str(param, "name") == name)
                        {
                            row.Cells["value"].Value = before;
                            param["value"] = before;
                            break;
                        }
                    }
                    Log(string.Format("已撤销 {0}，恢复为 {1}", name, before));
                }
            });
        }

        private void SaveCopy()
        {
            if (_sessionId == 0)
                return;
            RunAsync("保存副本", delegate
            {
                return _service.Save(_sessionId);
            }, delegate(object result)
            {
                var saved = (Dictionary<string, object>)result;
                var sha = DirectJson.Str(saved, "copy_sha256") ?? "";
                Log("副本已保存：" + (sha.Length > 12 ? sha.Substring(0, 12) : sha));
            });
        }

        private void CloseCopy()
        {
            if (_sessionId == 0)
                return;
            RunAsync("关闭副本", delegate
            {
                return _service.Close(_sessionId);
            }, delegate(object result)
            {
                _sessionId = 0;
                _drawingPath = null;
                Log("副本已关闭");
                UpdateButtons();
            });
        }

        // ------------------------------------------------------------- 2D 同步 --

        private void OpenDrawing()
        {
            if (_sessionId == 0)
                return;
            RunAsync("打开图纸副本", delegate
            {
                return _service.DrawingOpen(_sessionId);
            }, delegate(object result)
            {
                var opened = (Dictionary<string, object>)result;
                var inner = Obj(opened, "opened");
                _drawingPath = inner != null
                    ? DirectJson.Str(inner, "drawing_copy")
                    : DirectJson.Str(opened, "drawing_copy");
                var brief = Obj(opened, "drawing");
                Log(string.Format("图纸已打开：{0}（视图 {1}，已标注 {2}）",
                    Path.GetFileName(_drawingPath ?? ""),
                    CountOf(brief, "views"), DirectJson.Num(brief, "dimension_count", 0)));
                if (inner != null && DirectJson.Bool(inner, "replaced_references"))
                    Log("已把图纸参考重定向到工作区零件副本");
            });
        }

        private void DiffDrawing()
        {
            if (_sessionId == 0)
                return;
            RunAsync("图纸差异检查", delegate
            {
                return _service.DrawingDiff(_sessionId);
            }, delegate(object result)
            {
                var reply = (Dictionary<string, object>)result;
                var diff = Obj(reply, "diff");
                var part = Obj(diff, "part_changes");
                var planned = Obj(diff, "planned");
                Log(string.Format(
                    "差异：尺寸 +{0} -{1} 改{2}；新特征 {3}；待补插 {4}；待删除孤儿 {5}",
                    CountOf(part, "added"), CountOf(part, "removed"), CountOf(part, "changed"),
                    JoinOf(part, "new_features"), JoinOf(planned, "insert"),
                    JoinOf(planned, "delete")));
                var fields = Obj(planned, "sync_fields");
                if (fields != null)
                {
                    foreach (var pair in fields)
                    {
                        var item = pair.Value as Dictionary<string, object>;
                        if (item != null)
                            Log(string.Format("标题栏 {0}：{1} → {2}", pair.Key,
                                DirectJson.Str(item, "before") ?? "(空)",
                                DirectJson.Str(item, "after") ?? "(空)"));
                    }
                }
            });
        }

        private void ApplyDrawing()
        {
            if (_sessionId == 0)
            {
                TplDialog.Show(this, "应用2D同步", new TplUserException(
                    "尚未打开零件副本，无法执行图纸同步", "入参校验", TplGuard.SessionRemedy));
                return;
            }
            RunAsync("应用2D同步", delegate
            {
                return _service.DrawingApply(_sessionId);
            }, delegate(object result)
            {
                var reply = (Dictionary<string, object>)result;
                var actions = Obj(reply, "actions");
                var brief = Obj(reply, "drawing");
                if (actions == null)
                    throw new TplUserException("同步结果缺少 actions 字段", "出参校验",
                        "请重新执行差异检查与同步；若反复出现，请重启 SolidWorks 后重试。");
                // 同步时若自动打开了关联图纸，回填路径，避免后续“另存/差异”仍提示未打开。
                if (DirectJson.Bool(reply, "drawing_auto_opened"))
                {
                    _drawingPath = DirectJson.Str(reply, "drawing_copy");
                    Log("已自动打开关联图纸：" + Path.GetFileName(_drawingPath ?? ""));
                    UpdateButtons();
                }
                Log(string.Format("2D 同步完成：删除孤儿 {0} 个，补插 {1} 个（丢弃 {2}），标题栏更新 {3} 项；当前标注 {4}",
                    CountOf(actions, "deleted"), CountOf(actions, "inserted"),
                    CountOf(actions, "insert_dropped"),
                    Obj(actions, "fields") != null ? Obj(actions, "fields").Count : 0,
                    DirectJson.Num(brief, "dimension_count", 0)));
                string aborted = DirectJson.Str(actions, "sync_aborted");
                string warning = DirectJson.Str(actions, "insert_warning");
                if (!string.IsNullOrEmpty(aborted))
                    TplDialog.Warn(this, "图纸同步已中止", aborted, TplGuard.SwRestartRemedy);
                else if (!string.IsNullOrEmpty(warning))
                    TplDialog.Warn(this, "部分尺寸未补插", warning,
                        "可在差异检查中核对尺寸名；必要时在零件中修正标注后重试同步。");
            });
        }

        private void BrowseFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择另存目标文件夹";
                string current = (_outputFolder.Text ?? "").Trim();
                if (Directory.Exists(current))
                    dialog.SelectedPath = current;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    _outputFolder.Text = dialog.SelectedPath;
            }
        }

        private void SaveToFolder()
        {
            if (_sessionId == 0)
                return;
            var folder = (_outputFolder.Text ?? "").Trim();
            if (folder.Length == 0)
            {
                TplDialog.Show(this, "另存到文件夹",
                    new TplUserException("另存目录不能为空", "入参校验",
                        "请先在下方输入框填写或选择另存目标文件夹。"));
                return;
            }
            // 图号留空则沿用副本原文件名；填写后零件与图纸都用该图号命名。
            var drawingNo = (_drawingNo.Text ?? "").Trim();
            RunAsync("另存到文件夹", delegate
            {
                return _service.SaveAsToFolder(_sessionId, folder, drawingNo);
            }, delegate(object result)
            {
                var saved = (Dictionary<string, object>)result;
                Log("已另存到：" + DirectJson.Str(saved, "folder") +
                    (drawingNo.Length == 0 ? "（沿用原文件名）" : "（图号 " + drawingNo + "）"));
                foreach (var item in DirectJson.AsList(DirectJson.Get(saved, "files")))
                {
                    var file = item as Dictionary<string, object>;
                    if (file != null)
                        Log("  " + Path.GetFileName(DirectJson.Str(file, "path")));
                }
            });
        }

        private static Dictionary<string, object> Obj(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict == null || !dict.TryGetValue(key, out value) || value == null)
                return null;
            return value as Dictionary<string, object>;
        }

        private static int CountOf(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict == null || !dict.TryGetValue(key, out value) || value == null
                || value is string)
                return 0;
            var sequence = value as System.Collections.IEnumerable;
            if (sequence == null)
                return 0;
            int count = 0;
            foreach (var unused in sequence)
                count++;
            return count;
        }

        private static string JoinOf(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict == null || !dict.TryGetValue(key, out value) || value == null)
                return "";
            var sequence = value as System.Collections.IEnumerable;
            if (sequence == null || value is string)
                return Convert.ToString(value);
            var parts = new List<string>();
            foreach (var item in sequence)
                parts.Add(Convert.ToString(item));
            return string.Join(", ", parts.ToArray());
        }

        // ------------------------------------------------------------- util --

        private void UpdateButtons()
        {
            bool session = _sessionId != 0;
            bool drawing = session && _hasDrawing;
            // 未打开副本时参数详情只读：只能浏览模板基线值，改参必须先打开工作副本。
            var valueColumn = _grid == null ? null : _grid.Columns["value"];
            if (valueColumn != null)
            {
                valueColumn.ReadOnly = !session;
                valueColumn.DefaultCellStyle.BackColor = session
                    ? Color.White : Color.FromArgb(248, 248, 248);
                valueColumn.DefaultCellStyle.ForeColor = session
                    ? SystemColors.ControlText : Color.FromArgb(120, 120, 120);
            }
            if (_openBtn != null) _openBtn.Enabled = _selectedCode != null;
            if (_applyBtn != null) _applyBtn.Enabled = session;
            if (_locateBtn != null) _locateBtn.Enabled = session;
            if (_undoBtn != null) _undoBtn.Enabled = session;
            if (_saveBtn != null) _saveBtn.Enabled = session;
            if (_closeBtn != null) _closeBtn.Enabled = session;
            if (_drawingOpenBtn != null) _drawingOpenBtn.Enabled = drawing;
            if (_drawingDiffBtn != null) _drawingDiffBtn.Enabled = drawing;
            if (_drawingApplyBtn != null) _drawingApplyBtn.Enabled = drawing;
            // 图号用于“另存到”统一命名零件与图纸，零件会话即可填写，不依赖图纸是否已打开。
            if (_drawingNo != null) _drawingNo.Enabled = session;
            if (_saveToFolderBtn != null) _saveToFolderBtn.Enabled = session;
            if (_browseFolderBtn != null) _browseFolderBtn.Enabled = session;
            if (_outputFolder != null) _outputFolder.Enabled = session;
        }

        // SolidWorks API 必须在主 UI 线程就地调用（尤其 OpenDoc6/SaveAs3），
        // 放到 Task.Run 会与 SolidWorks UI 泵互等而死锁。这里同步执行，
        // 先用 Refresh 让“正在处理…”状态可见，再调用服务。
        private void RunAsync(string what, Func<object> action, Action<object> done)
        {
            if (_busy)
            {
                Log("正在处理上一步，请稍候：" + what);
                return;
            }
            _busy = true;
            ShowLatest("正在" + what + "…（SolidWorks 可能短暂无响应）");
            Refresh();
            try
            {
                var result = action();
                if (result == null)
                    throw new TplUserException("未收到操作结果", "出参校验",
                        "请重试；若反复出现，请重启 SolidWorks 后重试并查看 ui_errors.log。");
                done(result);
            }
            catch (Exception exc)
            {
                Log(what + "失败：" + exc.Message);
                TplDialog.Show(this, what, exc);
            }
            finally
            {
                _busy = false;
            }
        }

        private void OnUi(Action action)
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        /// <summary>只显示最新一条日志，不再累积历史行；尾部内容始终可见。</summary>
        private void Log(string message)
        {
            ShowLatest(message);
        }

        private void ShowLatest(string message)
        {
            if (_log == null)
                return;
            _log.Text = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            _log.SelectionStart = _log.Text.Length;
            _log.ScrollToCaret();
        }
    }
}
