using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SwTplAddin
{
    /// <summary>
    /// WPF 任务窗格视图：四阶段工作台（选模板 → 改尺寸 → 同步图纸 → 交付）。
    /// 规则（DESIGN.md §5/§7）：不可跳步、确认后自动推进；参数按 sketch 分组默认折叠；
    /// 说明性文案进 tooltip；状态用图标 + 文字 + 语义色三重编码。
    /// 所有 SolidWorks 操作同步在主 UI 线程执行（沿用原 RunAsync 语义，禁止丢到后台线程）。
    /// 由 SwTplPane（WinForms + ElementHost）承载，owner 传入用于 WinForms 错误弹窗。
    /// </summary>
    public class TaskPaneView : System.Windows.Controls.UserControl
    {
        private readonly TplDirectService _service = new TplDirectService();
        private readonly System.Windows.Forms.IWin32Window _owner;

        /// <summary>冒烟测试开关：抑制报错弹窗，避免因无 SolidWorks 环境而阻塞自动化测试。</summary>
        public static bool SuppressDialogs;

        // ---------- 单一状态源 ----------
        private int _stage;                       // 0..3
        private readonly bool[] _confirmed = new bool[4];
        private List<Dictionary<string, object>> _templates = new List<Dictionary<string, object>>();
        private Dictionary<string, object> _selected;
        private long _sessionId;
        private Dictionary<string, object> _detail;
        private readonly List<ParamVm> _params = new List<ParamVm>();
        private readonly Dictionary<string, Expander> _groups = new Dictionary<string, Expander>();
        private bool _drawingOpened;
        private Dictionary<string, object> _diff;
        private readonly Dictionary<string, bool> _diffChecks = new Dictionary<string, bool>();
        private Dictionary<string, object> _syncResult;
        private string _deliveryNo = "";
        private string _folder = "";
        private string _statusText = "直连服务就绪 · 选择模板开始";
        private string _statusKind = "info";
        private bool _busy;
        private string _filterText = "";
        private string _filterCat = "全部";
        private string _filterSrc = "全部";
        private bool _narrow;

        private Grid _root;
        private UniformGrid _stepper;
        private ScrollViewer _body;
        private Border _statusBar;

        private sealed class ParamVm
        {
            public string Name;
            public string Group;
            public string Unit;
            public string BaseValue;
            public string Value;
            public bool Editable;
            public bool Derived;
            public bool Dirty { get { return Value != BaseValue; } }
        }

        public TaskPaneView() : this(null) { }

        public TaskPaneView(System.Windows.Forms.IWin32Window owner)
        {
            _owner = owner;
            Background = WpfTheme.Surface;
            FontFamily = new FontFamily(WpfTheme.FontName);
            _root = new Grid();
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.Children.Add(BuildHeader());
            _stepper = new UniformGrid { Columns = 4, Rows = 1, Background = WpfTheme.Surface,
                Margin = new Thickness(12, 8, 12, 8) };
            var stepHost = new Border { Background = WpfTheme.Surface, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(0, 0, 0, 1), Child = _stepper };
            stepHost.SetValue(Grid.RowProperty, 1);
            _root.Children.Add(stepHost);
            _body = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(12, 10, 12, 10) };
            _body.SetValue(Grid.RowProperty, 2);
            _root.Children.Add(_body);
            _statusBar = new Border { Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 7, 12, 7),
                MinHeight = 34 };
            _statusBar.SetValue(Grid.RowProperty, 3);
            _root.Children.Add(_statusBar);
            Content = _root;
            Loaded += delegate
            {
                _narrow = ActualWidth > 0 && ActualWidth < 360;
                RefreshAll();
                Render();
            };
            SizeChanged += OnSizeChanged;

            // smoke 驱动用的公开快照（见末尾 public 区）
        }

        /// <summary>面板宽度跨过窄/宽断点时重排；同档内只重画步骤条，不打断正在输入的焦点。</summary>
        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool narrow = ActualWidth > 0 && ActualWidth < 360;
            if (narrow == _narrow) return;
            _narrow = narrow;
            Render();
        }

        private bool IsNarrow { get { return _narrow; } }

        // ------------------------------------------------------------ header --
        private UIElement BuildHeader()
        {
            var grid = new Grid { Background = WpfTheme.Surface };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Orientation = Orientation.Vertical };
            left.Children.Add(WpfTheme.T("模板工作台", 15, WpfTheme.Text1, FontWeights.SemiBold));
            var conn = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            conn.Children.Add(WpfTheme.Icon("\uE72C", 10, WpfTheme.Success)); // 已连接
            conn.Children.Add(WpfTheme.T("直连服务就绪", 11, WpfTheme.Text3));
            left.Children.Add(conn);
            left.SetValue(Grid.ColumnProperty, 0);
            grid.Children.Add(left);
            var manage = WpfTheme.B("管理", WpfTheme.ButtonKind.Secondary, OnManage,
                "打开模板与图纸管理窗", "\uE713", 30);
            manage.SetValue(Grid.ColumnProperty, 1);
            grid.Children.Add(manage);
            var bd = new Border { BorderBrush = WpfTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1),
                Background = WpfTheme.Surface, Padding = new Thickness(12, 10, 12, 8), Child = grid };
            return bd;
        }

        // ----------------------------------------------------------- stepper --
        private static readonly string[] StageNames = { "选模板", "改尺寸", "同步图纸", "交付" };
        private static readonly string[] StageTips =
        {
            "搜索并选择模板，确认后打开工作副本",
            "按草图分组展开参数，修改后应用，确认进入图纸同步",
            "先预览差异，勾选后确认写入图纸",
            "填写图号与目录，确认后零件与图纸一起另存"
        };

        private void RenderStepper()
        {
            _stepper.Children.Clear();
            for (int i = 0; i < 4; i++)
            {
                bool done = _confirmed[i];
                bool active = i == _stage;
                var cell = new Grid();
                WpfTheme.ToolTip(cell, StageTips[i]);
                cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var circle = new Border
                {
                    Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
                    Background = done ? WpfTheme.Success : (active ? WpfTheme.Primary : WpfTheme.Surface2),
                    BorderBrush = done ? WpfTheme.Success : (active ? WpfTheme.Primary : WpfTheme.BorderStrong),
                    BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = done ? "\uE73E" : (i + 1).ToString(),
                        FontFamily = done ? new FontFamily(WpfTheme.IconFont) : new FontFamily(WpfTheme.FontName),
                        FontSize = done ? 12 : 11, FontWeight = FontWeights.SemiBold,
                        Foreground = (done || active) ? Brushes.White : WpfTheme.Text3,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                circle.SetValue(Grid.RowProperty, 0);
                cell.Children.Add(circle);

                var label = WpfTheme.T(StageNames[i], 11,
                    active ? WpfTheme.Primary : (done ? WpfTheme.Text2 : WpfTheme.Text3),
                    active ? FontWeights.SemiBold : default(FontWeight), TextAlignment.Center);
                label.Margin = new Thickness(0, 3, 0, 0);
                label.SetValue(Grid.RowProperty, 1);
                cell.Children.Add(label);
                _stepper.Children.Add(cell);
            }
        }

        // ------------------------------------------------------------ render --
        private void Render()
        {
            RenderStepper();
            RenderStatus();
            switch (_stage)
            {
                case 0: _body.Content = RenderStage0(); break;
                case 1: _body.Content = RenderStage1(); break;
                case 2: _body.Content = RenderStage2(); break;
                case 3: _body.Content = RenderStage3(); break;
            }
        }

        private void RenderStatus()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = WpfTheme.Icon(_statusKind == "ok" ? "\uE73E" : (_statusKind == "warn" ? "\uE7BA" : (_statusKind == "err" ? "\uE711" : "\uE897")),
                12, _statusKind == "ok" ? WpfTheme.Success : (_statusKind == "warn" ? WpfTheme.Warning : (_statusKind == "err" ? WpfTheme.Danger : WpfTheme.Primary)));
            icon.Margin = new Thickness(0, 1, 6, 0);
            grid.Children.Add(icon);

            var text = new TextBlock
            {
                Text = _statusText,
                FontSize = 11.5,
                Foreground = _statusKind == "err" ? WpfTheme.Danger : WpfTheme.Text2,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 48,
                VerticalAlignment = VerticalAlignment.Top
            };
            WpfTheme.ToolTip(text, _statusText);
            text.SetValue(Grid.ColumnProperty, 1);
            grid.Children.Add(text);
            _statusBar.Child = grid;
        }

        private static UIElement Spacer(double w)
        {
            return new Border { Width = w };
        }

        private void SetStatus(string kind, string text)
        {
            _statusKind = kind;
            _statusText = DateTime.Now.ToString("HH:mm:ss") + "  " + text;
            RenderStatus();
        }

        // ---------------------------------------------------------- stage 0 --
        private UIElement RenderStage0()
        {
            var sp = new StackPanel();
            var title = WpfTheme.T("选择模板", 14, WpfTheme.Text1, FontWeights.SemiBold);
            WpfTheme.ToolTip(title, "模板按编码排序；四阶段不可跳步，确认后自动打开工作副本并进入改尺寸");
            sp.Children.Add(title);

            // 筛选行（listPanel 提前声明，供筛选委托闭包引用）
            var listPanel = new StackPanel();
            var filter = new Grid { Margin = new Thickness(0, 10, 0, 8) };
            filter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            filter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var search = WpfTheme.Input(_filterText, "按编码或名称搜索模板");
            search.TextChanged += delegate
            {
                _filterText = search.Text;
                RefillTemplateList(listPanel);
            };
            search.SetValue(Grid.ColumnProperty, 0);
            filter.Children.Add(search);
            var catBox = new ComboBox { ItemsSource = Categories(), Width = 92, Margin = new Thickness(6, 0, 0, 0),
                FontFamily = new FontFamily(WpfTheme.FontName), FontSize = 12, Height = 32 };
            catBox.SelectedItem = _filterCat;
            catBox.SelectionChanged += delegate { _filterCat = catBox.SelectedItem as string ?? "全部"; RefillTemplateList(listPanel); };
            catBox.SetValue(Grid.ColumnProperty, 1);
            filter.Children.Add(catBox);
            sp.Children.Add(filter);

            RefillTemplateList(listPanel);
            sp.Children.Add(listPanel);

            var confirm = WpfTheme.B("确认模板 · 打开工作副本", WpfTheme.ButtonKind.Primary,
                ConfirmStage0, "\uE747", null, 36);
            confirm.Margin = new Thickness(0, 10, 0, 0);
            confirm.IsEnabled = _selected != null && !_busy;
            WpfTheme.ToolTip(confirm, "确认后自动进入「改尺寸」阶段；无关联图纸的模板无法走完四阶段流程");
            sp.Children.Add(confirm);
            return sp;
        }

        private List<string> Categories()
        {
            var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "全部" };
            foreach (var t in _templates)
            {
                string c = DirectJson.Str(t, "category");
                if (!string.IsNullOrEmpty(c)) set.Add(c);
            }
            return new List<string>(set);
        }

        private List<string> Sources()
        {
            var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "全部" };
            foreach (var t in _templates)
            {
                string c = SourceLabel(t);
                if (!string.IsNullOrEmpty(c) && c != "—") set.Add(c);
            }
            return new List<string>(set);
        }

        private void RefillTemplateList(StackPanel panel)
        {
            panel.Children.Clear();
            int shown = 0;
            foreach (var t in _templates)
            {
                string code = DirectJson.Str(t, "code") ?? "";
                string name = (DirectJson.Str(t, "name") ?? "").Trim();
                string cat = DirectJson.Str(t, "category") ?? "-";
                string src = SourceLabel(t);
                if (!string.IsNullOrEmpty(_filterText) &&
                    code.IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (_filterCat != "全部" && !string.Equals(cat, _filterCat, StringComparison.OrdinalIgnoreCase)) continue;
                if (_filterSrc != "全部" && !string.Equals(src, _filterSrc, StringComparison.OrdinalIgnoreCase)) continue;
                shown++;
                bool isSel = _selected != null && string.Equals(code, DirectJson.Str(_selected, "code"), StringComparison.Ordinal);
                var card = new Border
                {
                    Background = isSel ? WpfTheme.PrimarySoft : WpfTheme.Surface,
                    BorderBrush = isSel ? WpfTheme.Primary : WpfTheme.Border,
                    BorderThickness = new Thickness(isSel ? 1.5 : 1),
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 7), Cursor = System.Windows.Input.Cursors.Hand
                };
                WpfTheme.ToolTip(card, "模板源：" + (DirectJson.Str(t, "source_root") ?? "未指定") +
                    "\n参数：" + (DirectJson.Str(t, "params") ?? "0") + "  图纸：" + (DirectJson.Bool(t, "has_drawing") ? "有" : "无"));
                var sp = new StackPanel();
                var codeLine = WpfTheme.T(code, 12.5, WpfTheme.Text1, FontWeights.SemiBold);
                WpfTheme.ToolTip(codeLine, string.IsNullOrEmpty(name) ? code : code + "  " + name);
                sp.Children.Add(codeLine);
                if (!string.IsNullOrEmpty(name) && !string.Equals(code, name, StringComparison.Ordinal))
                {
                    var nameLine = WpfTheme.T(name, 11.5, WpfTheme.Text2);
                    nameLine.TextWrapping = TextWrapping.Wrap;
                    nameLine.MaxHeight = 32;
                    nameLine.VerticalAlignment = VerticalAlignment.Top;
                    nameLine.Margin = new Thickness(0, 2, 0, 0);
                    WpfTheme.ToolTip(nameLine, name);
                    sp.Children.Add(nameLine);
                }
                var metaLine = WpfTheme.T("分类：" + cat + "    源：" + src, 11, WpfTheme.Text3);
                metaLine.Margin = new Thickness(0, 4, 0, 0);
                WpfTheme.ToolTip(metaLine, "分类：" + cat + "\n模板源：" + src);
                sp.Children.Add(metaLine);
                card.Child = sp;
                card.MouseLeftButtonUp += delegate { SelectTemplate(t); };
                panel.Children.Add(card);
            }
            if (shown == 0)
                panel.Children.Add(WpfTheme.T("没有匹配的模板", 12, WpfTheme.Text3).WithMargin(new Thickness(0, 12, 0, 12)).WithAlign(HorizontalAlignment.Center));
        }

        private static string SourceLabel(Dictionary<string, object> item)
        {
            string label = DirectJson.Str(item, "source_label");
            if (!string.IsNullOrEmpty(label)) return label;
            string original = DirectJson.Str(item, "source_path");
            if (string.IsNullOrEmpty(original)) return "—";
            try
            {
                string dir = Path.GetDirectoryName(original);
                return string.IsNullOrEmpty(dir) ? original : Path.GetFileName(dir);
            }
            catch (Exception) { return original; }
        }

        private void SelectTemplate(Dictionary<string, object> t)
        {
            _selected = t;
            SetStatus("info", "已选择 " + DirectJson.Str(t, "code"));
            Render();
        }

        private void ConfirmStage0(object sender, RoutedEventArgs e)
        {
            if (_selected == null || _busy) return;
            string code = DirectJson.Str(_selected, "code");
            if (!DirectJson.Bool(_selected, "has_drawing"))
            {
                SetStatus("warn", "该模板未关联图纸，无法走完四阶段流程；请在管理窗补齐图纸后重试");
                WpfTheme.ToolTip(sender as UIElement, "无关联图纸的模板不能进入四阶段流程");
                return;
            }
            RunSync("打开工作副本", delegate
            {
                return _service.OpenTemplate(code, Environment.UserName);
            }, delegate(object result)
            {
                var opened = result as Dictionary<string, object>;
                _sessionId = DirectJson.Int(opened, "session_id", 0);
                _detail = _service.TemplateDetail(code);
                LoadParams();
                AdvanceFrom(0);
                SetStatus("ok", "工作副本已打开 · " + code);
            });
        }

        // ---------------------------------------------------------- stage 1 --
        private void LoadParams()
        {
            _params.Clear();
            _groups.Clear();
            if (_detail == null) return;
            foreach (var raw in DirectJson.Rows(_detail, "params"))
            {
                string binding = DirectJson.Str(raw, "binding_json");
                string sketch = "", feature = "";
                if (!string.IsNullOrEmpty(binding))
                {
                    var b = DirectJson.Parse(binding);
                    sketch = DirectJson.Str(b, "sketch");
                    feature = DirectJson.Str(b, "feature");
                }
                bool derived = DirectJson.Str(raw, "source") == "equation" ||
                               !string.IsNullOrEmpty(binding) &&
                               DirectJson.Bool(DirectJson.Parse(binding), "driven");
                string group = !string.IsNullOrEmpty(sketch) ? sketch
                    : (!string.IsNullOrEmpty(feature) ? feature : "其他尺寸");
                object val = DirectJson.Get(raw, "value");
                string valText = val == null ? "" : Convert.ToString(val, System.Globalization.CultureInfo.InvariantCulture);
                bool editable = DirectJson.Bool(raw, "editable") && !derived;
                _params.Add(new ParamVm
                {
                    Name = DirectJson.Str(raw, "name") ?? "",
                    Group = group,
                    Unit = DirectJson.Str(raw, "unit") ?? "mm",
                    BaseValue = valText,
                    Value = valText,
                    Editable = editable,
                    Derived = derived
                });
            }
        }

        private UIElement RenderStage1()
        {
            var sp = new StackPanel();
            sp.Children.Add(ContextCard());
            int dirtyCount = 0;
            foreach (var p in _params) if (p.Dirty && p.Editable) dirtyCount++;
            var paramTitle = WpfTheme.T("参数 · " + _params.Count + " 项" + (dirtyCount > 0 ? " · 已改 " + dirtyCount : ""),
                14, WpfTheme.Text1, FontWeights.SemiBold).WithMargin(new Thickness(0, 0, 0, 8));
            WpfTheme.ToolTip(paramTitle, "按草图或特征分组，默认折叠；展开后修改，派生尺寸只读");
            sp.Children.Add(paramTitle);

            var ordered = new List<string>();
            foreach (var p in _params)
                if (!ordered.Contains(p.Group)) ordered.Add(p.Group);
            foreach (var g in ordered)
            {
                var items = new StackPanel();
                var groupParams = new List<ParamVm>();
                foreach (var p in _params) if (p.Group == g) groupParams.Add(p);
                foreach (var p in groupParams)
                    items.Children.Add(ParamRow(p));
                var exp = new Expander
                {
                    Header = g + "  (" + groupParams.Count + ")",
                    Content = items,
                    IsExpanded = false,
                    Margin = new Thickness(0, 0, 0, 6),
                    FontFamily = new FontFamily(WpfTheme.FontName),
                    FontSize = 12.5,
                    Foreground = WpfTheme.Text1
                };
                WpfTheme.ToolTip(exp, "展开后修改该草图的尺寸；派生尺寸只读");
                _groups[g] = exp;
                sp.Children.Add(exp);
            }
            if (_params.Count == 0)
                sp.Children.Add(WpfTheme.T("该模板没有可编辑参数", 12, WpfTheme.Text3).WithMargin(new Thickness(0, 10, 0, 10)));

            sp.Children.Add(BuildStage1Actions());
            return sp;
        }

        /// <summary>阶段 1 操作区：窄面板分两行并缩短次按钮标签，宽面板四按钮同行。</summary>
        private UIElement BuildStage1Actions()
        {
            var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            var undo = WpfTheme.B("撤销", WpfTheme.ButtonKind.Secondary, OnUndo, "\uE7A9", null, 32);
            var save = WpfTheme.B(IsNarrow ? "保存" : "保存副本", WpfTheme.ButtonKind.Secondary, OnSave, "\uE74E", null, 32);
            var apply = WpfTheme.B(IsNarrow ? "应用" : "应用尺寸", WpfTheme.ButtonKind.Secondary, OnApply, "\uE73E", null, 32);
            var next = WpfTheme.B("确认 · 同步图纸", WpfTheme.ButtonKind.Primary, ConfirmStage1, "\uE747", null, 32);
            next.HorizontalAlignment = HorizontalAlignment.Stretch;

            if (IsNarrow)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var top = new UniformGrid { Columns = 3, Rows = 1 };
                top.Children.Add(undo); top.Children.Add(save); top.Children.Add(apply);
                for (int i = 0; i < top.Children.Count; i++)
                    ((FrameworkElement)top.Children[i]).Margin = new Thickness(0, 0, i == 2 ? 0 : 6, 0);
                top.SetValue(Grid.RowProperty, 0);
                grid.Children.Add(top);
                next.Margin = new Thickness(0, 8, 0, 0);
                next.SetValue(Grid.RowProperty, 1);
                grid.Children.Add(next);
            }
            else
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                undo.SetValue(Grid.ColumnProperty, 0);
                save.SetValue(Grid.ColumnProperty, 1);
                apply.SetValue(Grid.ColumnProperty, 2);
                next.SetValue(Grid.ColumnProperty, 3);
                undo.Margin = save.Margin = apply.Margin = new Thickness(0, 0, 6, 0);
                grid.Children.Add(undo); grid.Children.Add(save); grid.Children.Add(apply); grid.Children.Add(next);
            }
            return grid;
        }

        private UIElement ParamRow(ParamVm p)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dirty = p.Editable && p.Dirty;
            var name = WpfTheme.T((p.Derived ? "\uE72E " : (dirty ? "• " : "")) + p.Name, 12,
                dirty ? WpfTheme.Primary : (p.Editable ? WpfTheme.Text1 : WpfTheme.Text3));
            WpfTheme.ToolTip(name, p.Name + "\n" +
                (p.Derived ? "派生尺寸只读，由尺寸方程式驱动" :
                 (dirty ? "已改 " + p.BaseValue + " → " + p.Value + " " + p.Unit : "可编辑尺寸，单位 " + p.Unit)));
            name.SetValue(Grid.ColumnProperty, 0);
            grid.Children.Add(name);
            var box = WpfTheme.Input(p.Value, p.Derived ? "派生尺寸只读，由尺寸方程式驱动" : "输入普通数字，例如 25 或 25.5", !p.Editable);
            box.Height = 27;
            box.Width = 74;
            box.Tag = p;
            box.TextChanged += delegate
            {
                p.Value = box.Text;
                if (p.Dirty && !string.IsNullOrEmpty(p.BaseValue))
                {
                    WpfTheme.ToolTip(box, "已改 " + p.BaseValue + " → " + p.Value + " " + p.Unit);
                    box.BorderBrush = WpfTheme.Primary;
                }
                else box.BorderBrush = WpfTheme.BorderStrong;
            };
            box.SetValue(Grid.ColumnProperty, 1);
            grid.Children.Add(box);
            var unit = WpfTheme.T(p.Unit, 11, WpfTheme.Text3);
            unit.Margin = new Thickness(6, 0, 0, 0);
            unit.SetValue(Grid.ColumnProperty, 2);
            grid.Children.Add(unit);
            if (p.Editable)
            {
                var locate = WpfTheme.B("", WpfTheme.ButtonKind.Ghost, delegate { OnLocate(p); },
                    "在模型中定位并高亮该尺寸", "\uE81D", 24);
                locate.Width = 26; locate.BorderThickness = new Thickness(0);
                locate.SetValue(Grid.ColumnProperty, 3);
                grid.Children.Add(locate);
            }
            return grid;
        }

        private void ConfirmStage1(object sender, RoutedEventArgs e)
        {
            // 应用所有改动后再推进（保证阶段 2 的差异基于最新尺寸）
            var dirty = new List<ParamVm>();
            foreach (var p in _params) if (p.Dirty && p.Editable) dirty.Add(p);
            if (dirty.Count > 0)
            {
                ApplyList(dirty, delegate { AdvanceFrom(1); });
            }
            else AdvanceFrom(1);
        }

        private void OnApply(object sender, RoutedEventArgs e)
        {
            var dirty = new List<ParamVm>();
            foreach (var p in _params) if (p.Dirty && p.Editable) dirty.Add(p);
            if (dirty.Count == 0) { SetStatus("info", "没有待应用的改动"); return; }
            ApplyList(dirty, null);
        }

        private void ApplyList(List<ParamVm> list, Action after)
        {
            RunSync("应用尺寸", delegate
            {
                foreach (var p in list)
                    _service.SetParam(_sessionId, p.Name, ParseNum(p.Value));
                return DirectJson.Dict("n", list.Count);
            }, delegate(object result)
            {
                foreach (var p in list) p.BaseValue = p.Value;
                SetStatus("ok", "已应用 " + list.Count + " 项尺寸");
                Render();
                if (after != null) after();
            }, delegate(TplUserException bad)
            {
                // 非法值：保留输入，明确报错（DESIGN.md §4 错误可恢复）
                SetStatus("err", bad.Message);
            });
        }

        private static double ParseNum(string s)
        {
            double v;
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v))
                throw new TplUserException("尺寸值不是数字：" + s, "入参校验",
                    "请输入普通数字（例如 25 或 25.5），不要留空或输入文字。");
            if (double.IsNaN(v) || double.IsInfinity(v))
                throw new TplUserException("尺寸值无效：" + s, "入参校验", "请输入有限数字。");
            return v;
        }

        private void OnLocate(ParamVm p)
        {
            RunSync("定位尺寸", delegate { return _service.Locate(_sessionId, p.Name); },
                delegate(object result)
                {
                    var r = result as Dictionary<string, object>;
                    SetStatus("ok", "已定位 " + p.Name + " · 选中=" + (DirectJson.Bool(r, "selected") ? "是" : "否"));
                });
        }

        private void OnUndo(object sender, RoutedEventArgs e)
        {
            RunSync("撤销", delegate { return _service.Undo(_sessionId); },
                delegate(object result)
                {
                    var r = result as Dictionary<string, object>;
                    var change = DirectJson.AsDict(DirectJson.Get(r, "undone"));
                    if (change != null)
                    {
                        string name = DirectJson.Str(change, "param");
                        double before = DirectJson.Num(change, "before", double.NaN);
                        foreach (var p in _params)
                            if (p.Name == name)
                            {
                                p.Value = p.BaseValue = before.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                break;
                            }
                    }
                    SetStatus("ok", "已撤销上一步改参");
                    Render();
                });
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            RunSync("保存副本", delegate { return _service.Save(_sessionId); },
                delegate(object result) { SetStatus("ok", "工作副本已保存"); });
        }

        // ---------------------------------------------------------- stage 2 --
        private void ConfirmStage1_GotoDiff()
        {
            AdvanceFrom(1);
        }

        private UIElement RenderStage2()
        {
            var sp = new StackPanel();
            sp.Children.Add(ContextCard());
            sp.Children.Add(WpfTheme.T("图纸同步 · 差异预览", 14, WpfTheme.Text1, FontWeights.SemiBold).WithMargin(new Thickness(0, 0, 0, 8)));
            WpfTheme.ToolTip(sp.Children[1], "先预览差异，勾选需要写入的动作后再确认同步");

            if (_syncResult != null)
            {
                bool warn = DirectJson.AsDict(DirectJson.Get(_syncResult, "actions")) != null &&
                            (!string.IsNullOrEmpty(DirectJson.Str(DirectJson.AsDict(DirectJson.Get(_syncResult, "actions")), "insert_warning")) ||
                             !string.IsNullOrEmpty(DirectJson.Str(DirectJson.AsDict(DirectJson.Get(_syncResult, "actions")), "sync_aborted")));
                var banner = new Border
                {
                    Background = warn ? WpfTheme.WarningSoft : WpfTheme.SuccessSoft,
                    CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 10),
                    Child = WpfTheme.Row(WpfTheme.Icon(warn ? "\uE7BA" : "\uE73E", 13, warn ? WpfTheme.Warning : WpfTheme.Success),
                        Spacer(6), WpfTheme.T(warn ? "同步完成，但存在未写入项（详见提示）" : "图纸同步完成", 12, WpfTheme.Text1))
                };
                sp.Children.Add(banner);
                var next = WpfTheme.B("进入交付", WpfTheme.ButtonKind.Primary, GotoDelivery, "\uE747", null, 36);
                next.Margin = new Thickness(0, 8, 0, 0);
                sp.Children.Add(next);
                return sp;
            }

            if (_diff == null)
            {
                sp.Children.Add(WpfTheme.T("正在准备差异预览…", 12, WpfTheme.Text3).WithMargin(new Thickness(0, 10, 0, 10)));
                return sp;
            }

            var planned = DirectJson.AsDict(DirectJson.Get(_diff, "planned"));
            var part = DirectJson.AsDict(DirectJson.Get(DirectJson.AsDict(DirectJson.Get(_diff, "diff")), "part_changes"));
            var summary = new Border { Background = WpfTheme.Surface, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 10) };
            var sumSp = new StackPanel();
            sumSp.Children.Add(WpfTheme.T("尺寸变更 +" + Count(part, "added") + " / -" + Count(part, "removed") +
                " / 改" + Count(part, "changed"), 12, WpfTheme.Text1));
                sumSp.Children.Add(WpfTheme.T("待补插 " + Count(planned, "insert") + " 项 · 待删除孤儿 " + Count(planned, "delete") + " 项",
                11, WpfTheme.Text3).WithMargin(new Thickness(0, 4, 0, 0)));
            summary.Child = sumSp;
            sp.Children.Add(summary);

            // 可勾选动作（勾选只作预览意图，实际写入由服务层统一执行；见交付说明）
            string insertKey = "insert", deleteKey = "delete", fieldKey = "fields";
            AddCheck(sp, insertKey, "补插缺失尺寸（" + Count(planned, "insert") + " 项）", "insert");
            AddCheck(sp, deleteKey, "删除孤儿标注（" + Count(planned, "delete") + " 项）", "delete");
            var fields = DirectJson.AsDict(DirectJson.Get(planned, "sync_fields"));
            AddCheck(sp, fieldKey, "同步标题栏字段（" + (fields == null ? 0 : fields.Count) + " 项）", "fields");

            var sync = WpfTheme.B("确认同步", WpfTheme.ButtonKind.Primary, ConfirmSync, "\uE73E", null, 36);
            sync.Margin = new Thickness(0, 10, 0, 0);
            sync.HorizontalAlignment = HorizontalAlignment.Stretch;
            sync.IsEnabled = !_busy;
            WpfTheme.ToolTip(sync, "当前版本服务层按完整差异写入；勾选用于确认你已核对各项");
            sp.Children.Add(sync);
            return sp;
        }

        private void AddCheck(StackPanel parent, string key, string label, string id)
        {
            if (!_diffChecks.ContainsKey(key)) _diffChecks[key] = true;
            var cb = new CheckBox
            {
                IsChecked = _diffChecks[key],
                Content = label,
                FontFamily = new FontFamily(WpfTheme.FontName),
                FontSize = 12,
                Foreground = WpfTheme.Text1,
                Margin = new Thickness(0, 0, 0, 7)
            };
            cb.Checked += delegate { _diffChecks[key] = true; };
            cb.Unchecked += delegate { _diffChecks[key] = false; };
            WpfTheme.ToolTip(cb, "勾选表示已核对该项；当前服务层按完整差异统一写入");
            parent.Children.Add(cb);
        }

        private void ConfirmSync(object sender, RoutedEventArgs e)
        {
            RunSync("图纸同步", delegate { return _service.DrawingApply(_sessionId); },
                delegate(object result)
                {
                    _syncResult = result as Dictionary<string, object>;
                    var actions = DirectJson.AsDict(DirectJson.Get(_syncResult, "actions"));
                    string aborted = DirectJson.Str(actions, "sync_aborted");
                    string warning = DirectJson.Str(actions, "insert_warning");
                    if (!string.IsNullOrEmpty(aborted))
                        TplDialog.Warn(_owner, "图纸同步已中止", aborted, TplGuard.SwRestartRemedy);
                    else if (!string.IsNullOrEmpty(warning))
                        TplDialog.Warn(_owner, "部分尺寸未补插", warning, "请核对差异项后重试。");
                    SetStatus("ok", "图纸同步完成");
                    Render();
                });
        }

        private void GotoDelivery(object sender, RoutedEventArgs e)
        {
            AdvanceFrom(2);
        }

        // ---------------------------------------------------------- stage 3 --
        private UIElement RenderStage3()
        {
            var sp = new StackPanel();
            sp.Children.Add(ContextCard());
            sp.Children.Add(WpfTheme.T("交付 · 零件 + 图纸一起另存", 14, WpfTheme.Text1, FontWeights.SemiBold).WithMargin(new Thickness(0, 0, 0, 8)));
            WpfTheme.ToolTip(sp.Children[1], "填写图号后零件与图纸统一按图号命名；留空则沿用原文件名");

            var noField = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            noField.Children.Add(WpfTheme.T("新图号（可选）", 11.5, WpfTheme.Text2));
            var noBox = WpfTheme.Input(_deliveryNo, "填写后零件与图纸统一按图号命名；留空沿用原文件名");
            noBox.Margin = new Thickness(0, 4, 0, 0);
            noBox.TextChanged += delegate { _deliveryNo = noBox.Text; };
            noField.Children.Add(noBox);
            sp.Children.Add(noField);

            var folderField = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            folderField.Children.Add(WpfTheme.T("另存目录", 11.5, WpfTheme.Text2));
            var folderRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var folderBox = WpfTheme.Input(_folder, _folder);
            folderBox.TextChanged += delegate
            {
                _folder = folderBox.Text;
                WpfTheme.ToolTip(folderBox, string.IsNullOrEmpty(_folder) ? "另存目标文件夹" : _folder);
            };
            var browse = WpfTheme.B("浏览", WpfTheme.ButtonKind.Secondary, BrowseFolder, "\uE838", null, 32);
            browse.Margin = new Thickness(6, 0, 0, 0);
            folderBox.SetValue(Grid.ColumnProperty, 0);
            browse.SetValue(Grid.ColumnProperty, 1);
            folderRow.Children.Add(folderBox); folderRow.Children.Add(browse);
            folderField.Children.Add(folderRow);
            sp.Children.Add(folderField);

            string previewNo = string.IsNullOrEmpty(_deliveryNo.Trim()) ? "<沿用原文件名>" : _deliveryNo.Trim();
            var preview = new Border { Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 10) };
            var psp = new StackPanel();
            psp.Children.Add(WpfTheme.T("文件名预览", 11.5, WpfTheme.Text2, FontWeights.SemiBold));
            psp.Children.Add(WpfTheme.T("零件：" + previewNo + ".SLDPRT", 12, WpfTheme.Text1).WithMargin(new Thickness(0, 5, 0, 0)));
            psp.Children.Add(WpfTheme.T("图纸：" + previewNo + ".SLDDRW", 12, WpfTheme.Text1).WithMargin(new Thickness(0, 3, 0, 0)));
            preview.Child = psp;
            sp.Children.Add(preview);

            var deliver = WpfTheme.B("确认交付", WpfTheme.ButtonKind.Primary, ConfirmDelivery, "\uE74E", null, 36);
            deliver.HorizontalAlignment = HorizontalAlignment.Stretch;
            deliver.IsEnabled = !_busy;
            sp.Children.Add(deliver);
            return sp;
        }

        private void BrowseFolder(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择另存目标文件夹";
                if (Directory.Exists(_folder)) dlg.SelectedPath = _folder;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    _folder = dlg.SelectedPath;
                    Render();
                }
            }
        }

        private void ConfirmDelivery(object sender, RoutedEventArgs e)
        {
            string folder = (_folder ?? "").Trim();
            if (folder.Length == 0)
            {
                SetStatus("err", "另存目录不能为空");
                TplDialog.Show(_owner, "另存到文件夹", new TplUserException("另存目录不能为空", "入参校验",
                    "请先填写或选择另存目标文件夹。"));
                return;
            }
            RunSync("另存到文件夹", delegate
            {
                return _service.SaveAsToFolder(_sessionId, folder, (_deliveryNo ?? "").Trim());
            }, delegate(object result)
            {
                var saved = result as Dictionary<string, object>;
                var files = DirectJson.AsList(DirectJson.Get(saved, "files"));
                string names = "";
                foreach (object o in files)
                {
                    var f = DirectJson.AsDict(o);
                    if (f != null) names += (names.Length > 0 ? "、" : "") + Path.GetFileName(DirectJson.Str(f, "path"));
                }
                _confirmed[3] = true;
                SetStatus("ok", "已交付 " + names + " → " + DirectJson.Str(saved, "folder"));
                RenderStepper();
            });
        }

        // ---------------------------------------------------------- context --
        private UIElement ContextCard()
        {
            var grid = new Grid { Background = WpfTheme.Surface, Margin = new Thickness(0, 0, 0, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var sp = new StackPanel();
            string code = _selected == null ? "—" : (DirectJson.Str(_selected, "code") ?? "—");
            string name = _selected == null ? "" : (DirectJson.Str(_selected, "name") ?? "").Trim();
            var title = WpfTheme.T(code, 13, WpfTheme.Text1, FontWeights.SemiBold);
            WpfTheme.ToolTip(title, string.IsNullOrEmpty(name) || name == code ? code : code + "  " + name);
            sp.Children.Add(title);
            if (!string.IsNullOrEmpty(name) && !string.Equals(name, code, StringComparison.Ordinal))
                sp.Children.Add(WpfTheme.T(name, 11.5, WpfTheme.Text2).WithMargin(new Thickness(0, 2, 0, 0)));
            sp.Children.Add(WpfTheme.T("分类：" + (_selected == null ? "-" : DirectJson.Str(_selected, "category") ?? "-"),
                11, WpfTheme.Text3).WithMargin(new Thickness(0, 3, 0, 0)));
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            pills.Children.Add(Pill("已打开工作副本", "\uE73E", WpfTheme.Success));
            bool dirty = false;
            foreach (var p in _params) if (p.Dirty && p.Editable) { dirty = true; break; }
            if (dirty) pills.Children.Add(Pill("有未应用改动", "\uE7BA", WpfTheme.Warning));
            sp.Children.Add(pills);
            sp.SetValue(Grid.ColumnProperty, 0);
            grid.Children.Add(sp);
            var bd = new Border { Background = WpfTheme.Surface, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10), Child = grid };
            WpfTheme.ToolTip(bd, "模板源：" + (_selected == null ? "未指定" : DirectJson.Str(_selected, "source_root") ?? "未指定") +
                "\n图纸：" + (_selected != null && DirectJson.Bool(_selected, "has_drawing") ? "有" : "无"));
            return bd;
        }

        private static UIElement Pill(string text, string glyph, Brush color)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(WpfTheme.Icon(glyph, 10, color));
            sp.Children.Add(WpfTheme.T(text, 10.5, color).WithMargin(new Thickness(4, 0, 0, 0)));
            return new Border { Background = WpfTheme.Surface2, BorderBrush = WpfTheme.Border,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 6, 0), Child = sp };
        }

        private static int Count(Dictionary<string, object> d, string key)
        {
            if (d == null) return 0;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return 0;
            var seq = v as System.Collections.IEnumerable;
            if (seq == null || v is string) return 0;
            int n = 0; foreach (object unused in seq) n++; return n;
        }

        // ---------------------------------------------------------- engine --
        // 阶段推进门：不可跳步，只由确认动作推进
        private void AdvanceFrom(int stage)
        {
            if (stage != _stage) return;
            _confirmed[stage] = true;
            if (stage < 3)
            {
                _stage = stage + 1;
                if (_stage == 2) PrepareDiff();
            }
            Render();
        }

        private void PrepareDiff()
        {
            RunSync("打开图纸", delegate { return _service.DrawingOpen(_sessionId); },
                delegate(object result)
                {
                    _drawingOpened = true;
                    RunSync("差异检查", delegate { return _service.DrawingDiff(_sessionId); },
                        delegate(object diff)
                        {
                            _diff = diff as Dictionary<string, object>;
                            Render();
                        });
                });
        }

        private void RunSync(string what, Func<object> action, Action<object> done)
        {
            RunSync(what, action, done, null);
        }

        private void RunSync(string what, Func<object> action, Action<object> done, Action<TplUserException> onUserError)
        {
            if (_busy) { SetStatus("warn", "正在处理上一步，请稍候：" + what); return; }
            _busy = true;
            SetStatus("info", "正在" + what + "…（SolidWorks 可能短暂无响应）");
            try
            {
                object result = action();
                if (result == null)
                    throw new TplUserException("未收到操作结果", "出参校验", "请重试；若反复出现请重启 SolidWorks。");
                if (done != null) done(result);
            }
            catch (TplUserException ue)
            {
                SetStatus("err", what + "失败：" + ue.Message);
                if (onUserError != null) onUserError(ue);
                else if (!SuppressDialogs) TplDialog.Show(_owner, what, ue);
            }
            catch (Exception exc)
            {
                SetStatus("err", what + "失败：" + exc.Message);
                if (!SuppressDialogs) TplDialog.Show(_owner, what, exc);
            }
            finally { _busy = false; }
        }

        private void OnManage(object sender, RoutedEventArgs e)
        {
            try
            {
                var mgr = new ManagerWindow();
                mgr.ShowDialog();
                RefreshAll();
            }
            catch (Exception exc)
            {
                SetStatus("err", "打开管理窗口失败：" + exc.Message);
                if (!SuppressDialogs) TplDialog.Show(_owner, "打开管理窗口", exc);
            }
        }

        private void RefreshAll()
        {
            RunSync("加载模板", delegate
            {
                return new object[] { _service.ListTemplates("active") };
            }, delegate(object result)
            {
                var arr = result as object[];
                var listing = arr[0] as Dictionary<string, object>;
                _templates = DirectJson.Rows(listing, "templates");
                SetStatus("info", "直连服务就绪 · 已启用模板 " + _templates.Count + " 个");
                Render();
            });
        }

        // ------------------------------------------------- smoke 驱动公开面 --
        /// <summary>当前阶段序号（0..3），供回归冒烟断言。</summary>
        public int StageIndex { get { return _stage; } }
        public int StageCount { get { return 4; } }
        public int TemplateCount { get { return _templates.Count; } }
        public int ParamCount { get { return _params.Count; } }
        public string StatusText { get { return _statusText; } }
        public bool IsConfirmed(int i) { return i >= 0 && i < 4 && _confirmed[i]; }

        /// <summary>冒烟驱动：选择第 n 个模板并确认进入改尺寸阶段（跳过人工点击）。</summary>
        public void SmokeSelectAndOpen(int index)
        {
            if (index < 0 || index >= _templates.Count) return;
            SelectTemplate(_templates[index]);
            ConfirmStage0(null, null);
        }

        /// <summary>冒烟驱动：依次尝试带图纸的模板，返回第一个真正进入改尺寸阶段的序号。</summary>
        public int SmokeOpenFirstWithDrawing()
        {
            int first = -1;
            for (int i = 0; i < _templates.Count; i++)
            {
                if (!DirectJson.Bool(_templates[i], "has_drawing")) continue;
                if (first < 0) first = i;
                SelectTemplate(_templates[i]);
                ConfirmStage0(null, null);
                if (_stage == 1) return i;
            }
            return first;
        }

        /// <summary>冒烟驱动：设置第 n 个可编辑参数的值（按展开顺序）。</summary>
        public void SmokeSetParam(int index, string value)
        {
            int seen = -1;
            foreach (var p in _params)
            {
                if (!p.Editable) continue;
                seen++;
                if (seen == index) { p.Value = value; return; }
            }
        }

        /// <summary>冒烟驱动：确认当前阶段，触发自动推进。</summary>
        public void SmokeConfirm()
        {
            switch (_stage)
            {
                case 0: ConfirmStage0(null, null); break;
                case 1: ConfirmStage1(null, null); break;
                case 2: if (_syncResult != null) GotoDelivery(null, null); else ConfirmSync(null, null); break;
                case 3: ConfirmDelivery(null, null); break;
            }
        }
    }
}
