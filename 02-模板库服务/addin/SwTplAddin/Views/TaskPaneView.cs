using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SwTplAddin
{
    /// <summary>
    /// WPF 任务窗格视图：三阶段工作台（选模板 → 改尺寸 → 同步交付，原图纸同步与交付合并）。
    /// 布局与数据模板在 TaskPaneView.xaml；这里只保留状态机、服务调用与交互逻辑。
    /// 规则（DESIGN.md §5/§7）：不可跳步、确认后自动推进；参数按 sketch 分组默认折叠；
    /// 说明性文案进 tooltip；状态用图标 + 文字 + 语义色三重编码。
    /// 由 SwTplPane（WinForms + ElementHost）承载，owner 传入用于 WinForms 错误弹窗。
    /// </summary>
    public partial class TaskPaneView : System.Windows.Controls.UserControl
    {
        private readonly TplDirectService _service = new TplDirectService();
        private readonly System.Windows.Forms.IWin32Window _owner;

        /// <summary>冒烟测试开关：抑制报错弹窗，避免因无 SolidWorks 环境而阻塞自动化测试。</summary>
        public static bool SuppressDialogs;

        // ---------- 单一状态源 ----------
        private int _stage;                       // 0..2（原第三、四步已合并为「同步交付」）
        private const int StageTotal = 3;
        private readonly bool[] _confirmed = new bool[StageTotal];
        private List<Dictionary<string, object>> _templates = new List<Dictionary<string, object>>();
        private Dictionary<string, object> _selected;
        private long _sessionId;
        private Dictionary<string, object> _detail;
        private readonly List<ParamVm> _params = new List<ParamVm>();
        private Dictionary<string, object> _diff;
        private readonly Dictionary<string, bool> _diffChecks = new Dictionary<string, bool>();
        private Dictionary<string, object> _syncResult;
        private string _savedSummary = "";
        private string _deliveryNo = "";
        private string _folder = "";
        private string _statusText = "直连服务就绪 · 选择模板开始";
        private string _statusKind = "info";
        private bool _busy;
        private string _filterText = "";
        private string _filterCat = "全部";
        private bool _narrow;

        // ---------- 绑定用视图模型 ----------
        private sealed class ParamVm : INotifyPropertyChanged
        {
            public string Name;
            public string Group;
            public string Unit;
            public string BaseValue;
            private string _value;
            public bool Editable;
            public bool Derived;

            public string Value
            {
                get { return _value; }
                set
                {
                    if (_value == value) return;
                    _value = value;
                    OnPropertyChanged("Value");
                    OnPropertyChanged("DisplayName");
                    OnPropertyChanged("Hint");
                    OnPropertyChanged("BoxBorder");
                }
            }

            public bool Dirty { get { return Value != BaseValue; } }
            public bool IsReadOnly { get { return !Editable; } }
            public string DisplayName
            {
                get
                {
                    string prefix = Derived ? "\uE72E " : (Editable && Dirty ? "• " : "");
                    return prefix + Name;
                }
            }
            public string Hint
            {
                get
                {
                    if (Derived) return Name + "\n派生尺寸只读，由尺寸方程式驱动";
                    if (Editable && Dirty) return Name + "\n已改 " + BaseValue + " → " + Value + " " + Unit;
                    return Name + "\n可编辑尺寸，单位 " + Unit;
                }
            }
            public string BoxBorder { get { return Editable && Dirty ? "#2563EB" : "#CBD5E1"; } }
            public string BoxTip
            {
                get { return Derived ? "派生尺寸只读，由尺寸方程式驱动" : "输入普通数字，例如 25 或 25.5"; }
            }
            public Visibility LocateVisibility { get { return Editable ? Visibility.Visible : Visibility.Collapsed; } }

            public event PropertyChangedEventHandler PropertyChanged;
            private void OnPropertyChanged(string name)
            {
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name));
            }
        }

        private sealed class ParamGroupVm
        {
            public string Header { get; set; }
            public List<ParamVm> Params { get; set; }
        }

        private sealed class ContextVm
        {
            public string Code { get; set; }
            public string Name { get; set; }
            public string CategoryLine { get; set; }
            public string Tip { get; set; }
            public Visibility NameVisibility { get; set; }
            public Visibility DirtyVisibility { get; set; }
        }

        private readonly ObservableCollection<Dictionary<string, object>> _templateRows =
            new ObservableCollection<Dictionary<string, object>>();

        public TaskPaneView() : this(null) { }

        public TaskPaneView(System.Windows.Forms.IWin32Window owner)
        {
            _owner = owner;
            InitializeComponent();
            TemplateList.ItemsSource = _templateRows;

            Loaded += delegate
            {
                _narrow = ActualWidth > 0 && ActualWidth < 360;
                RefreshAll();
                Render();
            };
            SizeChanged += OnSizeChanged;
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            bool narrow = ActualWidth > 0 && ActualWidth < 360;
            if (narrow == _narrow) return;
            _narrow = narrow;
            Render();
        }

        private bool IsNarrow { get { return _narrow; } }

        // ------------------------------------------------------------ render --
        private void Render()
        {
            RenderStepper();
            RenderStatus();
            Stage0.Visibility = _stage == 0 ? Visibility.Visible : Visibility.Collapsed;
            Stage1.Visibility = _stage == 1 ? Visibility.Visible : Visibility.Collapsed;
            Stage2.Visibility = _stage == 2 ? Visibility.Visible : Visibility.Collapsed;
            CloseEditButton.Visibility = _sessionId > 0 ? Visibility.Visible : Visibility.Collapsed;

            switch (_stage)
            {
                case 0: RenderStage0(); break;
                case 1: RenderStage1(); break;
                case 2: RenderStage2(); break;
            }
        }

        private static readonly string[] StageNames = { "选模板", "改尺寸", "同步交付" };

        private void RenderStepper()
        {
            var circles = new Border[] { Step0Circle, Step1Circle, Step2Circle };
            var marks = new TextBlock[] { Step0Mark, Step1Mark, Step2Mark };
            var labels = new TextBlock[] { Step0Label, Step1Label, Step2Label };
            for (int i = 0; i < StageTotal; i++)
            {
                bool done = _confirmed[i];
                bool active = i == _stage;
                circles[i].Background = done ? WpfTheme.Success : (active ? WpfTheme.Primary : WpfTheme.Surface2);
                circles[i].BorderBrush = done ? WpfTheme.Success : (active ? WpfTheme.Primary : WpfTheme.BorderStrong);
                marks[i].Text = done ? "\uE73E" : (i + 1).ToString();
                marks[i].FontFamily = done ? new FontFamily(WpfTheme.IconFont) : new FontFamily(WpfTheme.FontName);
                marks[i].Foreground = (done || active) ? Brushes.White : WpfTheme.Text3;
                labels[i].Text = StageNames[i];
                labels[i].Foreground = active ? WpfTheme.Primary : (done ? WpfTheme.Text2 : WpfTheme.Text3);
                labels[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        private void RenderStatus()
        {
            string glyph, colorHex;
            if (_statusKind == "ok") { glyph = "\uE73E"; colorHex = "#15803D"; }
            else if (_statusKind == "warn") { glyph = "\uE7BA"; colorHex = "#B45309"; }
            else if (_statusKind == "err") { glyph = "\uE711"; colorHex = "#DC2626"; }
            else { glyph = "\uE897"; colorHex = "#2563EB"; }
            StatusIcon.Text = glyph;
            StatusIcon.Foreground = WpfTheme.Brush(colorHex);
            StatusLabel.Text = _statusText;
            StatusLabel.Foreground = _statusKind == "err" ? WpfTheme.Danger : WpfTheme.Text2;
            WpfTheme.ToolTip(StatusLabel, _statusText);
        }

        private void SetStatus(string kind, string text)
        {
            _statusKind = kind;
            _statusText = DateTime.Now.ToString("HH:mm:ss") + "  " + text;
            RenderStatus();
        }

        // ---------------------------------------------------------- stage 0 --
        private void RenderStage0()
        {
            TemplateSearch.Text = _filterText;
            CategoryFilter.ItemsSource = Categories();
            CategoryFilter.SelectedItem = _filterCat;
            RefillTemplateList();
            ConfirmTemplateButton.IsEnabled = _selected != null && !_busy;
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

        private void RefillTemplateList()
        {
            _templateRows.Clear();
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
                shown++;
                var d = new Dictionary<string, object>(t);
                d["name"] = string.IsNullOrEmpty(name) || string.Equals(code, name, StringComparison.Ordinal) ? "" : name;
                d["metaLine"] = "分类：" + cat + "    源：" + src;
                d["cardTip"] = "模板源：" + (DirectJson.Str(t, "source_root") ?? "未指定") +
                    "\n参数：" + (DirectJson.Str(t, "params") ?? "0") + "  图纸：" + (DirectJson.Bool(t, "has_drawing") ? "有" : "无");
                d["_raw"] = t;
                _templateRows.Add(d);
            }
            NoTemplateText.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
            TemplateList.Visibility = shown == 0 ? Visibility.Collapsed : Visibility.Visible;

            if (_selected != null)
            {
                string selCode = DirectJson.Str(_selected, "code");
                for (int i = 0; i < _templateRows.Count; i++)
                {
                    if (string.Equals(DirectJson.Str(_templateRows[i], "code"), selCode, StringComparison.Ordinal))
                    { TemplateList.SelectedIndex = i; break; }
                }
            }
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

        private void TemplateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var d = TemplateList.SelectedItem as Dictionary<string, object>;
            if (d == null) return;
            var raw = d.ContainsKey("_raw") ? d["_raw"] as Dictionary<string, object> : null;
            if (raw != null && !object.ReferenceEquals(raw, _selected)) SelectTemplate(raw);
        }

        private void TemplateSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            _filterText = TemplateSearch.Text;
            RefillTemplateList();
        }

        private void CategoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _filterCat = CategoryFilter.SelectedItem as string ?? "全部";
            RefillTemplateList();
        }

        private void ConfirmTemplate_Click(object sender, RoutedEventArgs e)
        {
            ConfirmStage0();
        }

        private void ConfirmStage0()
        {
            if (_selected == null || _busy) return;
            string code = DirectJson.Str(_selected, "code");
            if (!DirectJson.Bool(_selected, "has_drawing"))
            {
                SetStatus("warn", "该模板未关联图纸，无法走完三阶段流程；请在管理窗补齐图纸后重试");
                WpfTheme.ToolTip(ConfirmTemplateButton, "无关联图纸的模板不能进入三阶段流程");
                return;
            }
            long existing = _sessionId;
            RunSync("打开工作副本", delegate
            {
                if (existing > 0)
                {
                    try { _service.Close(existing); } catch (Exception) { }
                    _sessionId = 0;
                }
                var opened = _service.OpenTemplate(code, Environment.UserName);
                var detail = _service.TemplateDetail(code);
                string note = "";
                // 旧数据或上次导入未完成尺寸分析时没有参数：进入步骤2前自动补做一次分析。
                if (DirectJson.Rows(detail, "params").Count == 0)
                {
                    try
                    {
                        var linked = _service.LinkTemplateParams(code);
                        detail = _service.TemplateDetail(code);
                        note = " · 尺寸分析 " + Convert.ToString(linked["dimensions"],
                            System.Globalization.CultureInfo.InvariantCulture) + " 项";
                    }
                    catch (Exception exc)
                    {
                        note = " · 尺寸分析未完成：" + exc.Message;
                    }
                }
                return new object[] { opened, detail, note };
            }, delegate(object result)
            {
                var arr = result as object[];
                var opened = arr[0] as Dictionary<string, object>;
                _detail = arr[1] as Dictionary<string, object>;
                string note = Convert.ToString(arr[2], System.Globalization.CultureInfo.InvariantCulture);
                _sessionId = DirectJson.Int(opened, "session_id", 0);
                LoadParams();
                AdvanceFrom(0);
                if (note.IndexOf("未完成", StringComparison.Ordinal) >= 0)
                    SetStatus("warn", "工作副本已打开 · " + code + note);
                else
                    SetStatus("ok", "工作副本已打开 · " + code + note);
            });
        }

        // ---------------------------------------------------- step navigation --
        private void BackStage_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _stage <= 0) return;
            int target = _stage - 1;
            // 回退即撤销目标步骤及其后续步骤的确认，重新确认时自动重跑差异准备。
            for (int i = target; i < StageTotal; i++) _confirmed[i] = false;
            _stage = target;
            if (target <= 1)
            {
                _diff = null;
                _diffChecks.Clear();
                _syncResult = null;
                _savedSummary = "";
                _deliveryNo = "";
                _folder = "";
            }
            SetStatus("info", "已回到上一步：" + StageNames[target]);
            Render();
        }

        private void CloseEdit_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            long session = _sessionId;
            string error = null;
            if (session > 0)
            {
                _busy = true;
                SetStatus("info", "正在关闭当前改动…");
                try { _service.Close(session); }
                catch (Exception exc) { error = exc.Message; }
                finally { _busy = false; }
            }
            ResetWorkflow();
            if (string.IsNullOrEmpty(error))
                SetStatus("ok", "已关闭当前改动，回到「选模板」");
            else
                SetStatus("warn", "已回到「选模板」；关闭 SolidWorks 文档失败：" + error);
        }

        /// <summary>结束正在进行的步骤与工作副本状态，回到第 1 步「选模板」。</summary>
        private void ResetWorkflow()
        {
            _sessionId = 0;
            _detail = null;
            _params.Clear();
            _diff = null;
            _diffChecks.Clear();
            _syncResult = null;
            _savedSummary = "";
            _deliveryNo = "";
            _folder = "";
            for (int i = 0; i < StageTotal; i++) _confirmed[i] = false;
            _stage = 0;
            Render();
        }

        // ---------------------------------------------------------- stage 1 --
        private void LoadParams()
        {
            _params.Clear();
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
                var vm = new ParamVm
                {
                    Name = DirectJson.Str(raw, "name") ?? "",
                    Group = group,
                    Unit = DirectJson.Str(raw, "unit") ?? "mm",
                    BaseValue = valText,
                    Editable = editable,
                    Derived = derived
                };
                vm.Value = valText;
                _params.Add(vm);
            }
        }

        private void RenderStage1()
        {
            FillContext(Context1);
            int dirtyCount = 0;
            foreach (var p in _params) if (p.Dirty && p.Editable) dirtyCount++;
            ParamTitle.Text = "参数 · " + _params.Count + " 项" + (dirtyCount > 0 ? " · 已改 " + dirtyCount : "");

            var ordered = new List<string>();
            foreach (var p in _params)
                if (!ordered.Contains(p.Group)) ordered.Add(p.Group);
            var groups = new List<ParamGroupVm>();
            foreach (var g in ordered)
            {
                var groupParams = new List<ParamVm>();
                foreach (var p in _params) if (p.Group == g) groupParams.Add(p);
                groups.Add(new ParamGroupVm { Header = g + "  (" + groupParams.Count + ")", Params = groupParams });
            }
            ParamGroups.ItemsSource = groups;
            NoParamText.Visibility = _params.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            ActionsWide.Visibility = IsNarrow ? Visibility.Collapsed : Visibility.Visible;
            ActionsNarrow.Visibility = IsNarrow ? Visibility.Visible : Visibility.Collapsed;
        }

        private void LocateParam_Click(object sender, RoutedEventArgs e)
        {
            var p = (sender as Button).Tag as ParamVm;
            if (p == null) return;
            RunSync("定位尺寸", delegate { return _service.Locate(_sessionId, p.Name); },
                delegate(object result)
                {
                    var r = result as Dictionary<string, object>;
                    SetStatus("ok", "已定位 " + p.Name + " · 选中=" + (DirectJson.Bool(r, "selected") ? "是" : "否"));
                });
        }

        private void ConfirmStage1_Click(object sender, RoutedEventArgs e)
        {
            var dirty = new List<ParamVm>();
            foreach (var p in _params) if (p.Dirty && p.Editable) dirty.Add(p);
            if (dirty.Count > 0) ApplyList(dirty, delegate { AdvanceFrom(1); });
            else AdvanceFrom(1);
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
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

        private void Undo_Click(object sender, RoutedEventArgs e)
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
                                p.Value = before.ToString(System.Globalization.CultureInfo.InvariantCulture);
                                p.BaseValue = p.Value;
                                break;
                            }
                    }
                    SetStatus("ok", "已撤销上一步改参");
                    Render();
                });
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            RunSync("保存副本", delegate { return _service.Save(_sessionId); },
                delegate(object result) { SetStatus("ok", "工作副本已保存"); });
        }

        // ------------------------------------------------ stage 2: sync+save --
        private void RenderStage2()
        {
            FillContext(Context2);
            DeliveryNoBox.Text = _deliveryNo ?? "";
            FolderBox.Text = _folder ?? "";
            UpdateDeliveryPreview();

            bool savedDone = _syncResult != null && !string.IsNullOrEmpty(_savedSummary);
            if (savedDone)
            {
                SyncBanner.Visibility = Visibility.Visible;
                SyncBanner.Background = WpfTheme.SuccessSoft;
                SyncBannerIcon.Text = "\uE73E";
                SyncBannerIcon.Foreground = WpfTheme.Success;
                SyncBannerText.Text = "已同步并保存：" + _savedSummary;
                DiffSummary.Visibility = Visibility.Collapsed;
                DiffPendingText.Visibility = Visibility.Collapsed;
                CheckInsert.Visibility = CheckDelete.Visibility = CheckFields.Visibility = Visibility.Collapsed;
                DeliveryPanel.Visibility = Visibility.Collapsed;
                ConfirmSyncButton.Visibility = Visibility.Visible;
                ConfirmSyncButton.Content = "已保存完成";
                ConfirmSyncButton.IsEnabled = false;
                return;
            }

            DeliveryPanel.Visibility = Visibility.Visible;
            ConfirmSyncButton.Visibility = Visibility.Visible;
            ConfirmSyncButton.Content = _syncResult != null ? "重试同步并保存" : "确认同步并保存";
            CheckInsert.Visibility = CheckDelete.Visibility = CheckFields.Visibility = Visibility.Visible;

            if (_syncResult != null)
            {
                // 同步中止（如 COM 故障）：不自动另存，保留警告并允许重试。
                var actions = DirectJson.AsDict(DirectJson.Get(_syncResult, "actions"));
                string aborted = DirectJson.Str(actions, "sync_aborted");
                string warning = DirectJson.Str(actions, "insert_warning");
                bool warn = !string.IsNullOrEmpty(aborted) || !string.IsNullOrEmpty(warning);
                SyncBanner.Visibility = Visibility.Visible;
                SyncBanner.Background = warn ? WpfTheme.WarningSoft : WpfTheme.SuccessSoft;
                SyncBannerIcon.Text = warn ? "\uE7BA" : "\uE73E";
                SyncBannerIcon.Foreground = warn ? WpfTheme.Warning : WpfTheme.Success;
                SyncBannerText.Text = !string.IsNullOrEmpty(aborted)
                    ? "图纸同步已中止，未执行保存"
                    : "图纸同步完成，但存在未写入项（详见提示）";
                DiffSummary.Visibility = Visibility.Collapsed;
                DiffPendingText.Visibility = Visibility.Collapsed;
                CheckInsert.Visibility = CheckDelete.Visibility = CheckFields.Visibility = Visibility.Collapsed;
                ConfirmSyncButton.IsEnabled = !_busy;
                return;
            }

            SyncBanner.Visibility = Visibility.Collapsed;
            if (_diff == null)
            {
                DiffSummary.Visibility = Visibility.Collapsed;
                DiffPendingText.Visibility = Visibility.Visible;
                ConfirmSyncButton.IsEnabled = false;
                return;
            }

            DiffPendingText.Visibility = Visibility.Collapsed;
            DiffSummary.Visibility = Visibility.Visible;
            ConfirmSyncButton.IsEnabled = !_busy;

            var diffCore = DirectJson.AsDict(DirectJson.Get(_diff, "diff"));
            var planned = DirectJson.AsDict(DirectJson.Get(diffCore, "planned"));
            var part = DirectJson.AsDict(DirectJson.Get(diffCore, "part_changes"));
            DiffSummaryLine1.Text = "尺寸变更 +" + Count(part, "added") + " / -" + Count(part, "removed") +
                " / 改" + Count(part, "changed");
            var fields = DirectJson.AsDict(DirectJson.Get(planned, "sync_fields"));
            DiffSummaryLine2.Text = "待补插 " + Count(planned, "insert") + " 项 · 待删除孤儿 " + Count(planned, "delete") + " 项";

            CheckInsert.Content = "补插缺失尺寸（" + Count(planned, "insert") + " 项）";
            CheckDelete.Content = "删除孤儿标注（" + Count(planned, "delete") + " 项）";
            CheckFields.Content = "同步标题栏字段（" + (fields == null ? 0 : fields.Count) + " 项）";

            if (!_diffChecks.ContainsKey("insert")) _diffChecks["insert"] = true;
            if (!_diffChecks.ContainsKey("delete")) _diffChecks["delete"] = true;
            if (!_diffChecks.ContainsKey("fields")) _diffChecks["fields"] = true;
        }

        private void ConfirmSync_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _stage != 2) return;
            string folder = (_folder ?? "").Trim();
            if (folder.Length == 0)
            {
                SetStatus("err", "另存目录不能为空");
                if (!SuppressDialogs)
                    TplDialog.Show(_owner, "同步并保存", new TplUserException("另存目录不能为空", "入参校验",
                        "请先填写或选择另存目标文件夹。"));
                return;
            }
            string drawingNo = (_deliveryNo ?? "").Trim();
            string normalizedNo = null;
            if (drawingNo.Length > 0)
            {
                try { normalizedNo = DirectDrawingSync.SafeDrawingNo(drawingNo); }
                catch (Exception exc)
                {
                    SetStatus("err", "图号不合法：" + exc.Message);
                    if (!SuppressDialogs) TplDialog.Show(_owner, "同步并保存", exc);
                    return;
                }
            }
            string finalNo = normalizedNo ?? "";
            RunSync("同步并保存", delegate
            {
                var sync = _service.DrawingApply(_sessionId);
                var actions = DirectJson.AsDict(DirectJson.Get(sync, "actions"));
                if (!string.IsNullOrEmpty(DirectJson.Str(actions, "sync_aborted")))
                    return DirectJson.Dict("sync", sync, "saved", null, "aborted", true);
                // 同步完成后直接另存：输入新图号时零件与图纸一起改名，图纸标题栏图号同步更新。
                var saved = _service.SaveAsToFolder(_sessionId, folder, finalNo);
                return DirectJson.Dict("sync", sync, "saved", saved, "aborted", false);
            }, delegate(object result)
            {
                var pack = result as Dictionary<string, object>;
                _syncResult = DirectJson.AsDict(DirectJson.Get(pack, "sync"));
                var saved = DirectJson.AsDict(DirectJson.Get(pack, "saved"));
                var actions = DirectJson.AsDict(DirectJson.Get(_syncResult, "actions"));
                string aborted = DirectJson.Str(actions, "sync_aborted");
                string warning = DirectJson.Str(actions, "insert_warning");
                if (saved == null || !string.IsNullOrEmpty(aborted))
                {
                    _savedSummary = "";
                    SetStatus("err", "图纸同步已中止，未执行保存");
                    if (!SuppressDialogs)
                        TplDialog.Warn(_owner, "图纸同步已中止",
                            string.IsNullOrEmpty(aborted) ? "同步未完成，未执行保存。" : aborted,
                            TplGuard.SwRestartRemedy);
                    Render();
                    return;
                }
                var files = DirectJson.AsList(DirectJson.Get(saved, "files"));
                string names = "";
                foreach (object o in files)
                {
                    var f = DirectJson.AsDict(o);
                    if (f != null) names += (names.Length > 0 ? "、" : "") + Path.GetFileName(DirectJson.Str(f, "path"));
                }
                _savedSummary = names + " → " + DirectJson.Str(saved, "folder");
                _deliveryNo = finalNo;
                _confirmed[2] = true;
                SetStatus(!string.IsNullOrEmpty(warning) ? "warn" : "ok",
                    (!string.IsNullOrEmpty(warning) ? "部分尺寸未补插；" : "") + "已同步并保存：" + _savedSummary);
                if (!string.IsNullOrEmpty(warning) && !SuppressDialogs)
                    TplDialog.Warn(_owner, "部分尺寸未补插", warning, "已保存当前结果，请核对差异项。");
                Render();
            });
        }

        private void UpdateDeliveryPreview()
        {
            string previewNo = string.IsNullOrEmpty((_deliveryNo ?? "").Trim())
                ? "<沿用原文件名>" : _deliveryNo.Trim();
            PreviewPart.Text = "零件：" + previewNo + ".SLDPRT";
            PreviewDrawing.Text = "图纸：" + previewNo + ".SLDDRW";
        }

        private void DeliveryNo_TextChanged(object sender, TextChangedEventArgs e)
        {
            _deliveryNo = DeliveryNoBox.Text;
            UpdateDeliveryPreview();
        }

        private void Folder_TextChanged(object sender, TextChangedEventArgs e)
        {
            _folder = FolderBox.Text;
            WpfTheme.ToolTip(FolderBox, string.IsNullOrEmpty(_folder) ? "另存目标文件夹" : _folder);
        }

        private void BrowseFolder_Click(object sender, RoutedEventArgs e)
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

        // ---------------------------------------------------------- context --
        private void FillContext(ContentControl host)
        {
            string code = _selected == null ? "—" : (DirectJson.Str(_selected, "code") ?? "—");
            string name = _selected == null ? "" : (DirectJson.Str(_selected, "name") ?? "").Trim();
            string cat = _selected == null ? "-" : (DirectJson.Str(_selected, "category") ?? "-");
            bool dirty = false;
            foreach (var p in _params) if (p.Dirty && p.Editable) { dirty = true; break; }
            host.Content = new ContextVm
            {
                Code = code,
                Name = !string.IsNullOrEmpty(name) && !string.Equals(name, code, StringComparison.Ordinal) ? name : "",
                NameVisibility = !string.IsNullOrEmpty(name) && !string.Equals(name, code, StringComparison.Ordinal)
                    ? Visibility.Visible : Visibility.Collapsed,
                CategoryLine = "分类：" + cat,
                DirtyVisibility = dirty ? Visibility.Visible : Visibility.Collapsed,
                Tip = "模板源：" + (_selected == null ? "未指定" : DirectJson.Str(_selected, "source_root") ?? "未指定") +
                      "\n图纸：" + (_selected != null && DirectJson.Bool(_selected, "has_drawing") ? "有" : "无")
            };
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
        private void AdvanceFrom(int stage)
        {
            if (stage != _stage) return;
            _confirmed[stage] = true;
            if (stage < StageTotal - 1)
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
                    RunSync("差异检查", delegate { return _service.DrawingDiff(_sessionId); },
                        delegate(object diff)
                        {
                            _diff = diff as Dictionary<string, object>;
                            SetStatus("ok", "差异预览已就绪");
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
                // 先释放忙碌标记，允许 done 回调里继续链式执行下一步（如打开图纸 → 差异检查）。
                _busy = false;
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

        private void ManageButton_Click(object sender, RoutedEventArgs e)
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
        public int StageIndex { get { return _stage; } }
        public int StageCount { get { return StageTotal; } }
        public int TemplateCount { get { return _templates.Count; } }
        public int ParamCount { get { return _params.Count; } }
        public string StatusText { get { return _statusText; } }
        public bool IsConfirmed(int i) { return i >= 0 && i < StageTotal && _confirmed[i]; }
        public bool SmokeCloseEditVisible { get { return CloseEditButton.Visibility == Visibility.Visible; } }
        public bool SmokeHasStepNavigation
        {
            get
            {
                return BackWide != null && BackNarrow != null && BackStage2 != null &&
                       CloseEditButton != null;
            }
        }
        public void SmokeBack() { BackStage_Click(null, null); }
        public void SmokeCloseEdit() { CloseEdit_Click(null, null); }

        /// <summary>冒烟驱动：验证 RunSync 完成回调内可继续链式执行下一步（打开图纸 → 差异检查）。</summary>
        public bool SmokeChainRunTest()
        {
            bool innerRan = false;
            RunSync("冒烟外层", delegate { return new object(); },
                delegate
                {
                    RunSync("冒烟内层", delegate { innerRan = true; return new object(); }, delegate(object inner) { });
                });
            return innerRan;
        }

        /// <summary>冒烟驱动：选择第 n 个模板并确认进入改尺寸阶段（跳过人工点击）。</summary>
        public void SmokeSelectAndOpen(int index)
        {
            if (index < 0 || index >= _templates.Count) return;
            SelectTemplate(_templates[index]);
            ConfirmStage0();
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
                ConfirmStage0();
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
                case 0: ConfirmStage0(); break;
                case 1: ConfirmStage1_Click(null, null); break;
                case 2: ConfirmSync_Click(null, null); break;
            }
        }
    }
}
