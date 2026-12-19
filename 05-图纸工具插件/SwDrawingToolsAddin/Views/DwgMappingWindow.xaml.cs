using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 独立的 DWG 映射设置窗口。任意有效修改立即写回活动配置并重新生成活动映射文件，
    /// 下一次一键导出直接读取新值，无需重启插件。
    /// </summary>
    public partial class DwgMappingWindow : Window
    {
        private readonly Action<string> _statusCallback;
        private object _profile;
        private readonly ObservableCollection<LayerMapRow> _layerRows = new ObservableCollection<LayerMapRow>();
        private readonly ObservableCollection<FontMapRow> _fontRows = new ObservableCollection<FontMapRow>();
        private readonly ObservableCollection<EntityMapRow> _entityRows = new ObservableCollection<EntityMapRow>();
        private readonly ObservableCollection<TextStyleRow> _templateTextRows = new ObservableCollection<TextStyleRow>();
        private readonly ObservableCollection<DimStyleRow> _templateDimRows = new ObservableCollection<DimStyleRow>();
        private readonly ObservableCollection<LeaderStyleRow> _templateLeaderRows = new ObservableCollection<LeaderStyleRow>();
        private readonly ObservableCollection<TableStyleRow> _templateTableRows = new ObservableCollection<TableStyleRow>();
        private bool _loadingProfile;
        private bool _syncingFont;

        public DwgMappingWindow(string profilePath, Action<string> statusCallback)
        {
            InitializeComponent();
            _statusCallback = statusCallback;
            ProfileBox.Text = string.IsNullOrEmpty(profilePath) ? ToolConfig.ProfilePath : profilePath;
            LayerGrid.ItemsSource = _layerRows;
            FontGrid.ItemsSource = _fontRows;
            EntityGrid.ItemsSource = _entityRows;
            TemplateTextGrid.ItemsSource = _templateTextRows;
            TemplateDimGrid.ItemsSource = _templateDimRows;
            TemplateLeaderGrid.ItemsSource = _templateLeaderRows;
            TemplateTableGrid.ItemsSource = _templateTableRows;
            LayerColorColumn.ItemsSource = DwgProfileService.AciColors;
            LayerTextColorColumn.ItemsSource = DwgProfileService.TextAciColors;
            LayerLineWeightColumn.ItemsSource = DwgProfileService.LineWeights;
            FontModeCombo.ItemsSource = DwgProfileService.FontModes;
            LineStyleModeCombo.ItemsSource = DwgProfileService.LineStyleModes;
            OutputFontCombo.ItemsSource = DwgProfileService.InstalledFonts;
            DwgVersionCombo.ItemsSource = Enum.GetNames(typeof(swDxfFormat_e));
            CadFontCombo.ItemsSource = DwgProfileService.CadFontFiles;
            TextFontKindCombo.ItemsSource = DwgProfileService.FontKinds;
            DimColorModeCombo.ItemsSource = DwgProfileService.DimColorModes;
            DimColorCombo.ItemsSource = DwgProfileService.AciColors;
            RefreshShxLists(null);
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            LoadMappingEditor();
        }

        private void LoadMappingEditor()
        {
            _loadingProfile = true;
            try
            {
                if (!File.Exists(ProfileBox.Text))
                {
                    _profile = null;
                    MapApplyStatus.Text = "样式配置不存在：" + ProfileBox.Text;
                    return;
                }

                _profile = DwgProfileService.LoadProfile(ProfileBox.Text);
                DwgProfileService.Read(_profile, _layerRows, _fontRows, _entityRows);
                DwgProfileService.ReadTemplateStyles(_profile, _templateTextRows, _templateDimRows,
                    _templateLeaderRows, _templateTableRows);
                RefreshShxLists(_profile);
                LayerLinetypeColumn.ItemsSource = DwgProfileService.Linetypes(_profile);

                var layerNames = new List<string>();
                foreach (LayerMapRow row in _layerRows)
                {
                    if (!layerNames.Contains(row.Name)) layerNames.Add(row.Name);
                    row.PropertyChanged += MappingRow_Changed;
                }
                foreach (FontMapRow row in _fontRows) row.PropertyChanged += MappingRow_Changed;
                foreach (EntityMapRow row in _entityRows) row.PropertyChanged += MappingRow_Changed;
                foreach (TextStyleRow row in _templateTextRows) row.PropertyChanged += MappingRow_Changed;
                foreach (DimStyleRow row in _templateDimRows) row.PropertyChanged += MappingRow_Changed;
                foreach (LeaderStyleRow row in _templateLeaderRows) row.PropertyChanged += MappingRow_Changed;
                foreach (TableStyleRow row in _templateTableRows) row.PropertyChanged += MappingRow_Changed;
                EntityLayerColumn.ItemsSource = layerNames;

                string version = DwgProfileService.GetString(_profile, "export", "dwg_version", "swDxfFormat_R2010");
                if (DwgVersionCombo.Items.Contains(version)) DwgVersionCombo.SelectedItem = version;
                FontModeCombo.SelectedValue = DwgProfileService.GetInt(_profile, "export", "fonts", 1).ToString(CultureInfo.InvariantCulture);
                LineStyleModeCombo.SelectedValue = DwgProfileService.GetInt(_profile, "export", "line_styles", 0).ToString(CultureInfo.InvariantCulture);
                UseMappingCheck.IsChecked = DwgProfileService.GetBool(_profile, "export", "use_mapping", true);
                // 导出比例固定与 SW 图纸比例一致：模型 1:1，图框/标注随图纸比例放大。
                NoScaleCheck.IsChecked = true;
                OutputFontCombo.Text = DwgProfileService.GetString(_profile, "export", "output_font", "");

                // postprocess 文字/标注设置
                PostEnabledCheck.IsChecked = ParseBool(DwgProfileService.GetPostValue(_profile, "", "enabled", "true"), true);
                string fontKind = DwgProfileService.GetPostValue(_profile, "text", "font_kind", "ttf");
                TextFontKindCombo.SelectedValue = string.Equals(fontKind, "shx", StringComparison.OrdinalIgnoreCase)
                    ? "shx" : "ttf";
                string cadFont = DwgProfileService.GetPostValue(_profile, "text", "font_file", "hyswlongfangsong.ttf");
                CadFontCombo.SelectedValue = cadFont;
                if (CadFontCombo.SelectedValue == null) CadFontCombo.Text = cadFont;
                string shxFont = DwgProfileService.GetPostValue(_profile, "text", "shx_font", "gbenor.shx");
                ShxFontCombo.SelectedValue = shxFont;
                if (ShxFontCombo.SelectedValue == null) ShxFontCombo.Text = shxFont;
                string shxBigFont = DwgProfileService.GetPostValue(_profile, "text", "shx_bigfont", "gbcbig.shx");
                ShxBigFontCombo.SelectedValue = shxBigFont;
                if (ShxBigFontCombo.SelectedValue == null) ShxBigFontCombo.Text = shxBigFont;
                UpdateFontKindUi();
                DimDecimalsCombo.SelectedItem = FindByTag(DimDecimalsCombo,
                    DwgProfileService.GetPostValue(_profile, "dim", "decimals", "2"));
                DimZeroCombo.SelectedItem = FindByTag(DimZeroCombo,
                    DwgProfileService.GetPostValue(_profile, "dim", "zero_suppress", "10"));
                DimColorModeCombo.SelectedValue = DwgProfileService.GetPostValue(_profile, "dim", "color_mode", "fixed");
                int dimColor;
                int.TryParse(DwgProfileService.GetPostValue(_profile, "dim", "text_color", "3"), out dimColor);
                DimColorCombo.SelectedValue = dimColor;
                DimHeightBox.Text = DwgProfileService.GetPostValue(_profile, "dim", "text_height", "3.5");
                var dimTextStyleNames = new List<string> { "SLDTEXTSTYLE0", "SLDTEXTSTYLE1", "SLDTEXTSTYLE2", "SLDTEXTSTYLE3", "SLDTEXTSTYLE4", "Standard" };
                foreach (TextStyleRow row in _templateTextRows)
                {
                    if (!string.IsNullOrEmpty(row.Name) && !dimTextStyleNames.Contains(row.Name))
                        dimTextStyleNames.Add(row.Name);
                }
                DimTextStyleCombo.ItemsSource = dimTextStyleNames;
                DimTextStyleCombo.Text = DwgProfileService.GetPostValue(_profile, "dim", "text_style", "SLDTEXTSTYLE0");
                DefaultDimStyleBox.Text = DwgProfileService.GetPostValue(_profile, "dim", "default_dim_style", "线性标注");
                DefaultTextStyleBox.Text = DwgProfileService.GetPostValue(_profile, "dim", "default_text_style", "Standard");
                NormalizeDimStylesBox.Text = DwgProfileService.GetPostValue(_profile, "dim", "normalize_dim_styles", "Standard,ISO-25");
                NormalizeDefaultsCheck.IsChecked = ParseBool(
                    DwgProfileService.GetPostValue(_profile, "dim", "normalize_defaults", "true"), true);
                SyncStandardTextCheck.IsChecked = ParseBool(
                    DwgProfileService.GetPostValue(_profile, "dim", "sync_standard_text_style", "true"), true);
                RegroupCheck.IsChecked = ParseBool(
                    DwgProfileService.GetPostValue(_profile, "", "regroup_layer0_geometry", "true"), true);
                EntityLwCheck.IsChecked = ParseBool(
                    DwgProfileService.GetPostValue(_profile, "", "entity_lineweight_bylayer", "true"), true);
                SyncDimScaleCheck.IsChecked = DwgProfileService.GetTemplateBool(_profile, "sync_dimscale_to_sheet", true);

                MapApplyStatus.Text = "已载入：" + _layerRows.Count + " 图层 · " + _fontRows.Count +
                    " 字体映射 · " + _entityRows.Count + " 实体规则 · 模板样式 " +
                    _templateTextRows.Count + " 文字/" + _templateDimRows.Count + " 标注/" +
                    _templateLeaderRows.Count + " 引线/" + _templateTableRows.Count + " 表格；修改后自动保存并生效。";
            }
            catch (Exception exc)
            {
                MapApplyStatus.Text = "载入映射配置失败：" + exc.Message;
            }
            finally
            {
                _loadingProfile = false;
            }
        }

        private void WriteExportOptionsFromUi()
        {
            if (_profile == null) return;
            string version = DwgVersionCombo.SelectedItem as string;
            if (string.IsNullOrEmpty(version))
                version = DwgProfileService.GetString(_profile, "export", "dwg_version", "swDxfFormat_R2010");
            DwgProfileService.SetExportValue(_profile, "dwg_version", version);
            DwgProfileService.SetExportValue(_profile, "fonts", ParseComboInt(FontModeCombo, 1));
            DwgProfileService.SetExportValue(_profile, "line_styles", ParseComboInt(LineStyleModeCombo, 0));
            DwgProfileService.SetExportValue(_profile, "use_mapping", UseMappingCheck.IsChecked == true);
            DwgProfileService.SetExportValue(_profile, "no_scale", false);
            DwgProfileService.SetExportValue(_profile, "output_font", OutputFontCombo.Text.Trim());
            WritePostOptionsFromUi();
        }

        private void WritePostOptionsFromUi()
        {
            if (_profile == null) return;
            DwgProfileService.SetPostFlag(_profile, "enabled", PostEnabledCheck.IsChecked == true);
            DwgProfileService.SetPostFlag(_profile, "regroup_layer0_geometry", RegroupCheck.IsChecked == true);
            DwgProfileService.SetPostFlag(_profile, "entity_lineweight_bylayer", EntityLwCheck.IsChecked == true);

            string cadFont = CadFontCombo.SelectedValue as string;
            if (string.IsNullOrEmpty(cadFont)) cadFont = CadFontCombo.Text.Trim();
            if (string.IsNullOrEmpty(cadFont)) cadFont = "hyswlongfangsong.ttf";
            DwgProfileService.SetPostValue(_profile, "text", "font_file", cadFont);

            string fontKind = Convert.ToString(TextFontKindCombo.SelectedValue, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(fontKind)) fontKind = "ttf";
            DwgProfileService.SetPostValue(_profile, "text", "font_kind", fontKind);
            string shxFont = ShxFontCombo.Text.Trim();
            if (string.IsNullOrEmpty(shxFont)) shxFont = "gbenor.shx";
            DwgProfileService.SetPostValue(_profile, "text", "shx_font", shxFont);
            DwgProfileService.SetPostValue(_profile, "text", "shx_bigfont", ShxBigFontCombo.Text.Trim());

            DwgProfileService.SetPostValue(_profile, "dim", "decimals", TagInt(DimDecimalsCombo, 2));
            DwgProfileService.SetPostValue(_profile, "dim", "zero_suppress", TagInt(DimZeroCombo, 10));
            string colorMode = DimColorModeCombo.SelectedValue as string;
            if (string.IsNullOrEmpty(colorMode)) colorMode = "fixed";
            DwgProfileService.SetPostValue(_profile, "dim", "color_mode", colorMode);
            int dimColor;
            if (!int.TryParse(Convert.ToString(DimColorCombo.SelectedValue, CultureInfo.InvariantCulture), out dimColor))
                dimColor = 3;
            DwgProfileService.SetPostValue(_profile, "dim", "text_color", dimColor);
            double height;
            if (!double.TryParse(DimHeightBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out height) || height <= 0)
                height = 3.5;
            DwgProfileService.SetPostValue(_profile, "dim", "text_height", height);

            // 默认/当前标注与文字样式（人工标注与导出一致）均为可编辑配置。
            string dimTextStyle = (DimTextStyleCombo.Text ?? "").Trim();
            if (dimTextStyle.Length == 0) dimTextStyle = "SLDTEXTSTYLE0";
            DwgProfileService.SetPostValue(_profile, "dim", "text_style", dimTextStyle);
            string defaultDimStyle = (DefaultDimStyleBox.Text ?? "").Trim();
            if (defaultDimStyle.Length == 0) defaultDimStyle = "线性标注";
            DwgProfileService.SetPostValue(_profile, "dim", "default_dim_style", defaultDimStyle);
            string defaultTextStyle = (DefaultTextStyleBox.Text ?? "").Trim();
            if (defaultTextStyle.Length == 0) defaultTextStyle = "Standard";
            DwgProfileService.SetPostValue(_profile, "dim", "default_text_style", defaultTextStyle);
            string normalizeDimStyles = (NormalizeDimStylesBox.Text ?? "").Trim();
            DwgProfileService.SetPostValue(_profile, "dim", "normalize_dim_styles", normalizeDimStyles);
            DwgProfileService.SetPostValue(_profile, "dim", "normalize_defaults", NormalizeDefaultsCheck.IsChecked == true);
            DwgProfileService.SetPostValue(_profile, "dim", "sync_standard_text_style", SyncStandardTextCheck.IsChecked == true);
        }

        private static bool ParseBool(string text, bool fallback)
        {
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static ComboBoxItem FindByTag(ComboBox combo, string tag)
        {
            foreach (object item in combo.Items)
            {
                ComboBoxItem cbi = item as ComboBoxItem;
                if (cbi != null && string.Equals(Convert.ToString(cbi.Tag, CultureInfo.InvariantCulture), tag))
                    return cbi;
            }
            return null;
        }

        private static int TagInt(ComboBox combo, int fallback)
        {
            ComboBoxItem cbi = combo.SelectedItem as ComboBoxItem;
            int value;
            if (cbi != null && int.TryParse(Convert.ToString(cbi.Tag, CultureInfo.InvariantCulture), out value))
                return value;
            return fallback;
        }

        private static int ParseComboInt(ComboBox combo, int fallback)
        {
            int value;
            string text = Convert.ToString(combo.SelectedValue, CultureInfo.InvariantCulture);
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        private bool IsShxFontKind()
        {
            return string.Equals(Convert.ToString(TextFontKindCombo.SelectedValue, CultureInfo.InvariantCulture),
                "shx", StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateFontKindUi()
        {
            bool shx = IsShxFontKind();
            TtfPanel.Visibility = shx ? Visibility.Collapsed : Visibility.Visible;
            ShxPanel.Visibility = shx ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>重新读取本机 CAD 字体目录；字形列表与 drawfontmap 的 CAD 字体列同步刷新。</summary>
        private void RefreshShxLists(object profile)
        {
            string currentFont = ShxFontCombo == null ? "" : ShxFontCombo.Text;
            string currentBig = ShxBigFontCombo == null ? "" : ShxBigFontCombo.Text;
            DwgProfileService.RefreshShxFontFiles(profile);
            ShxFontCombo.ItemsSource = null;
            ShxFontCombo.ItemsSource = DwgProfileService.ShxFontFiles;
            ShxBigFontCombo.ItemsSource = null;
            ShxBigFontCombo.ItemsSource = DwgProfileService.ShxFontFiles;
            FontGrid.ItemsSource = null;
            FontGrid.ItemsSource = _fontRows;
            if (!string.IsNullOrEmpty(currentFont)) ShxFontCombo.Text = currentFont;
            if (!string.IsNullOrEmpty(currentBig)) ShxBigFontCombo.Text = currentBig;

            var dirs = DwgProfileService.ShxFontDirectories;
            ShxDirsText.Text = "扫描到 " + DwgProfileService.ShxFontFiles.Count + " 个 SHX 字形" +
                (dirs.Count > 0
                    ? "；目录：" + string.Join("；", dirs)
                    : "；未发现 CAD 字体目录，可设置 CADFONTDIR 环境变量。");
        }

        /// <summary>导出字体模式与后处理字形模式保持一致：SHX ↔ fonts=0，TrueType ↔ fonts=1。</summary>
        private void SyncFontKindFromExport()
        {
            if (_syncingFont) return;
            _syncingFont = true;
            try
            {
                TextFontKindCombo.SelectedValue = ParseComboInt(FontModeCombo, 1) == 0 ? "shx" : "ttf";
                UpdateFontKindUi();
            }
            finally { _syncingFont = false; }
        }

        private void SyncExportFromFontKind()
        {
            if (_syncingFont) return;
            _syncingFont = true;
            try
            {
                FontModeCombo.SelectedValue = IsShxFontKind() ? "0" : "1";
                UpdateFontKindUi();
            }
            finally { _syncingFont = false; }
        }

        private void ApplyProfileFromUi(string reason)
        {
            if (_loadingProfile || _profile == null) return;
            string error = DwgProfileService.Validate(_fontRows, _layerRows);
            if (!string.IsNullOrEmpty(error))
            {
                MapApplyStatus.Text = "未应用：" + error;
                MapApplyStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0xDC, 0x26, 0x26));
                if (string.Equals(reason, "手动应用", StringComparison.Ordinal))
                    MessageBox.Show("未应用：" + error, "DWG 映射", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                DwgProfileService.Write(_profile, _layerRows, _fontRows, _entityRows);
                DwgProfileService.WriteTemplateStyles(_profile, _templateTextRows, _templateDimRows,
                    _templateLeaderRows, _templateTableRows);
                WriteExportOptionsFromUi();
                DwgProfileService.ApplyResult applied = DwgProfileService.Apply(_profile, ProfileBox.Text);
                string done = "✓ 已生效 " + applied.AppliedAt.ToString("HH:mm:ss") +
                    " · 配置 " + applied.ProfilePath + " · 活动映射 " + applied.MapPath;
                MapApplyStatus.Text = done;
                MapApplyStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0x15, 0x80, 0x3D));
                Status("映射设置已保存并立即生效（" + reason + "）；下一次导出直接使用新配置。");
                if (string.Equals(reason, "手动应用", StringComparison.Ordinal))
                    MessageBox.Show("映射设置已保存并立即生效。\n下一次导出直接使用新配置。", "DWG 映射 · 应用完成",
                        MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception exc)
            {
                MapApplyStatus.Text = "应用失败：" + exc.Message;
                MapApplyStatus.Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0xDC, 0x26, 0x26));
                Status("映射应用失败：" + exc.Message);
                if (string.Equals(reason, "手动应用", StringComparison.Ordinal))
                    MessageBox.Show("应用失败：" + exc.Message, "DWG 映射",
                        MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void MappingRow_Changed(object sender, PropertyChangedEventArgs e)
        {
            ApplyProfileFromUi("映射编辑");
        }

        private void ExportOption_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingFont) return;
            if (sender == FontModeCombo && !_loadingProfile) SyncFontKindFromExport();
            ApplyProfileFromUi("导出选项");
        }

        private void ExportOption_Click(object sender, RoutedEventArgs e)
        {
            ApplyProfileFromUi("导出选项");
        }

        private void OutputFontCombo_LostFocus(object sender, RoutedEventArgs e)
        {
            ApplyProfileFromUi("输出字体");
        }

        private void PostOption_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_syncingFont) return;
            if (sender == TextFontKindCombo && !_loadingProfile) SyncExportFromFontKind();
            ApplyProfileFromUi("文字/标注选项");
        }

        private void RefreshShx_Click(object sender, RoutedEventArgs e)
        {
            RefreshShxLists(_profile);
            Status("已重新扫描 CAD 字形：" + DwgProfileService.ShxFontFiles.Count + " 个。");
        }

        private void PostOption_Click(object sender, RoutedEventArgs e)
        {
            ApplyProfileFromUi("文字/标注选项");
        }

        private void PostOption_LostFocus(object sender, RoutedEventArgs e)
        {
            ApplyProfileFromUi("CAD 字体文件");
        }

        private void TemplateOption_Click(object sender, RoutedEventArgs e)
        {
            if (_loadingProfile || _profile == null) return;
            DwgProfileService.SetTemplateBool(_profile, "sync_dimscale_to_sheet",
                SyncDimScaleCheck.IsChecked == true);
            ApplyProfileFromUi("模板标注比例同步");
        }

        private void PostText_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_loadingProfile) return;
            ApplyProfileFromUi("标注文字高度");
        }

        private void PostText_DefaultStyle_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_loadingProfile) return;
            ApplyProfileFromUi("默认样式配置");
        }

        private void ApplyMap_Click(object sender, RoutedEventArgs e)
        {
            ApplyProfileFromUi("手动应用");
        }

        private void ReloadMap_Click(object sender, RoutedEventArgs e)
        {
            LoadMappingEditor();
            Status("已从配置文件重新载入映射设置。");
        }

        private void ResetMap_Click(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(DwgProfileService.DefaultProfilePath))
            {
                Status("未找到国标默认配置：" + DwgProfileService.DefaultProfilePath);
                return;
            }
            if (MessageBox.Show("恢复为 GB/T 14665-2012 默认映射？当前自定义设置将被覆盖。", "DWG 映射",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                object defaultProfile = DwgProfileService.LoadDefaultProfile();
                DwgProfileService.Apply(defaultProfile, ProfileBox.Text);
                LoadMappingEditor();
                Status("已恢复国标默认映射并立即生效。");
            }
            catch (Exception exc)
            {
                Status("恢复默认映射失败：" + exc.Message);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Status(string text)
        {
            if (_statusCallback != null) _statusCallback(text);
        }
    }
}
