using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// DWG 映射配置的可编辑视图模型与持久化服务。
    /// UI 中的每次有效修改都写回活动配置并重新生成活动映射文件，下一次导出立即读取新值。
    /// </summary>
    public static class DwgProfileService
    {
        public sealed class ApplyResult
        {
            public string ProfilePath { get; set; }
            public string MapPath { get; set; }
            public string FontFragmentPath { get; set; }
            public string LineWeightsPath { get; set; }
            public string PolishPath { get; set; }
            public DateTime AppliedAt { get; set; }
        }

        private static readonly List<AciColorOption> _aciColors = BuildAciColors();
        private static readonly List<string> _installedFonts = BuildInstalledFonts();
        // SHX 字形由本机 CAD 字体目录扫描得到；目录列表和常用字形必须先初始化，扫描函数会用到。
        private static List<string> _shxFontDirs = new List<string>();
        private static readonly string[] _preferredShxFonts = new string[]
        {
            "gbenor.shx", "gbcbig.shx", "gbeitc.shx", "hztxt.shx", "HZFS.SHX",
            "txt.shx", "tssdeng.shx", "simplex.shx", "romans.shx", "gdt.shx"
        };
        private static List<string> _shxFontFiles = BuildShxFontFiles(null);

        private static readonly string[] _standardLinetypes = new string[]
        {
            "ByBlock", "ByLayer", "Continuous", "HIDDEN", "CENTER", "PHANTOM", "DIVIDE"
        };

        // active-polish 只写国标 01-12 层与图框内外层；13-15/自定义层不参与后处理覆盖。
        private static readonly HashSet<string> _polishLayerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "0",
            "01粗实线层", "02细实线层", "03粗虚线层", "04细虚线层", "05中心线层",
            "06粗点画线层", "07细双点画线层", "08标注层", "09参考引线层", "10剖面线层",
            "11文本层", "12文本粗线层",
            "内框层", "外框层"
        };

        private static readonly OptionItem[] _fontModes = new OptionItem[]
        {
            new OptionItem("TrueType（推荐，不依赖 SHX）", "1"),
            new OptionItem("AutoCAD 标准 SHX（需 drawfontmap）", "0")
        };

        private static readonly OptionItem[] _lineStyleModes = new OptionItem[]
        {
            new OptionItem("按映射文件线型", "0"),
            new OptionItem("使用 SolidWorks 线型", "1")
        };

        private static readonly OptionItem[] _fontKinds = new OptionItem[]
        {
            new OptionItem("TrueType（推荐，不依赖 SHX）", "ttf"),
            new OptionItem("SHX 字形（从 CAD 字体目录选择）", "shx")
        };

        // 常用 TrueType 中文字体（文件名 -> 显示名），用于 DWG 文字样式替换。
        private static readonly OptionItem[] _cadFontFiles = new OptionItem[]
        {
            new OptionItem("汉仪长仿宋体 (hyswlongfangsong.ttf)", "hyswlongfangsong.ttf"),
            new OptionItem("宋体 (simsun.ttc)", "simsun.ttc"),
            new OptionItem("新宋体 (simsun.ttc)", "simsun.ttc"),
            new OptionItem("黑体 (simhei.ttf)", "simhei.ttf"),
            new OptionItem("仿宋/长仿宋 (simfang.ttf)", "simfang.ttf"),
            new OptionItem("楷体 (simkai.ttf)", "simkai.ttf"),
            new OptionItem("微软雅黑 (msyh.ttc)", "msyh.ttc")
        };

        private static readonly OptionItem[] _dimColorModes = new OptionItem[]
        {
            new OptionItem("固定颜色（推荐，可选绿色便于区分）", "fixed"),
            new OptionItem("随图层 ByLayer", "bylayer")
        };

        // AutoCAD/DXF 标准线宽序列（毫米），与图层设置下拉一一对应。
        private static LineWeightOption[] _lineWeights = new LineWeightOption[]
        {
            new LineWeightOption(0.00, "0.00 - 默认"),
            new LineWeightOption(0.05, "0.05 mm"),
            new LineWeightOption(0.09, "0.09 mm"),
            new LineWeightOption(0.13, "0.13 mm"),
            new LineWeightOption(0.15, "0.15 mm"),
            new LineWeightOption(0.18, "0.18 mm"),
            new LineWeightOption(0.20, "0.20 mm"),
            new LineWeightOption(0.25, "0.25 mm（细）"),
            new LineWeightOption(0.30, "0.30 mm"),
            new LineWeightOption(0.35, "0.35 mm"),
            new LineWeightOption(0.40, "0.40 mm"),
            new LineWeightOption(0.50, "0.50 mm（粗）"),
            new LineWeightOption(0.53, "0.53 mm"),
            new LineWeightOption(0.60, "0.60 mm"),
            new LineWeightOption(0.70, "0.70 mm"),
            new LineWeightOption(0.80, "0.80 mm"),
            new LineWeightOption(0.90, "0.90 mm"),
            new LineWeightOption(1.00, "1.00 mm"),
            new LineWeightOption(1.06, "1.06 mm"),
            new LineWeightOption(1.20, "1.20 mm"),
            new LineWeightOption(1.40, "1.40 mm"),
            new LineWeightOption(1.58, "1.58 mm"),
            new LineWeightOption(2.00, "2.00 mm"),
            new LineWeightOption(2.11, "2.11 mm")
        };

        public static IList<AciColorOption> AciColors
        {
            get { return _aciColors; }
        }

        /// <summary>图层文本颜色选项：ACI 1-255 + 256 随层 ByLayer（不含 0 随块）。
        /// 用于「图层/颜色/线型」表格的文本颜色列；设 256 表示该层文字随层色。</summary>
        private static readonly List<AciColorOption> _textAciColors = BuildTextAciColors();

        public static IList<AciColorOption> TextAciColors
        {
            get { return _textAciColors; }
        }

        private static List<AciColorOption> BuildTextAciColors()
        {
            var list = new List<AciColorOption>();
            list.Add(new AciColorOption(256, "256 - 随层 ByLayer"));
            foreach (AciColorOption option in _aciColors)
            {
                if (option.Id == 0) continue; // 随块对文字无意义
                list.Add(option);
            }
            return list;
        }

        public static IList<string> InstalledFonts
        {
            get { return _installedFonts; }
        }

        public static IList<string> StandardLinetypes
        {
            get { return _standardLinetypes; }
        }

        public static IList<OptionItem> FontModes
        {
            get { return _fontModes; }
        }

        public static IList<OptionItem> LineStyleModes
        {
            get { return _lineStyleModes; }
        }

        public static IList<OptionItem> FontKinds
        {
            get { return _fontKinds; }
        }

        /// <summary>扫描到的 SHX 字体文件名（含 .shx），供字形/大字体下拉使用。</summary>
        public static IList<string> ShxFontFiles
        {
            get { return _shxFontFiles; }
        }

        /// <summary>去掉 .shx 的字形名，供 drawfontmap 的 “CAD 字体” 列使用。</summary>
        public static IList<string> ShxCadFontNames
        {
            get
            {
                var names = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in _shxFontFiles)
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (!string.IsNullOrEmpty(name) && seen.Add(name)) names.Add(name);
                }
                return names;
            }
        }

        /// <summary>实际扫描到 SHX 字体的目录，用于 UI 提示来源。</summary>
        public static IList<string> ShxFontDirectories
        {
            get { return _shxFontDirs; }
        }

        public static IList<LineWeightOption> LineWeights
        {
            get { return _lineWeights; }
        }

        public static IList<OptionItem> CadFontFiles
        {
            get { return _cadFontFiles; }
        }

        public static IList<OptionItem> DimColorModes
        {
            get { return _dimColorModes; }
        }

        public static string DefaultProfilePath
        {
            get { return Path.Combine(ToolConfig.ConfigDir, "dwg-style-profile-gb14665-2012.json"); }
        }

        public static string ActiveLineWeightsPath
        {
            get { return Path.Combine(ToolConfig.ConfigDir, "active-lineweights.json"); }
        }

        public static string ActivePolishPath
        {
            get { return Path.Combine(ToolConfig.ConfigDir, "active-polish.json"); }
        }

        private static List<AciColorOption> BuildAciColors()
        {
            var list = new List<AciColorOption>();
            list.Add(new AciColorOption(0, "0 - 随块 ByBlock"));
            list.Add(new AciColorOption(1, "1 - 红"));
            list.Add(new AciColorOption(2, "2 - 黄"));
            list.Add(new AciColorOption(3, "3 - 绿"));
            list.Add(new AciColorOption(4, "4 - 青"));
            list.Add(new AciColorOption(5, "5 - 蓝"));
            list.Add(new AciColorOption(6, "6 - 粉红"));
            list.Add(new AciColorOption(7, "7 - 白/黑"));
            list.Add(new AciColorOption(8, "8 - 深灰"));
            list.Add(new AciColorOption(9, "9 - 浅灰"));
            list.Add(new AciColorOption(30, "30 - 棕"));
            list.Add(new AciColorOption(40, "40 - 橙"));
            list.Add(new AciColorOption(50, "50 - 金黄"));
            list.Add(new AciColorOption(60, "60 - 黄绿"));
            list.Add(new AciColorOption(70, "70 - 绿"));
            list.Add(new AciColorOption(80, "80 - 青绿"));
            list.Add(new AciColorOption(90, "90 - 蓝绿"));
            list.Add(new AciColorOption(100, "100 - 天蓝"));
            list.Add(new AciColorOption(110, "110 - 蓝"));
            list.Add(new AciColorOption(120, "120 - 紫"));
            list.Add(new AciColorOption(130, "130 - 洋红"));
            list.Add(new AciColorOption(140, "140 - 粉红"));
            list.Add(new AciColorOption(150, "150 - 玫瑰红"));
            list.Add(new AciColorOption(160, "160 - 棕"));
            list.Add(new AciColorOption(170, "170 - 橙棕"));
            list.Add(new AciColorOption(180, "180 - 黄棕"));
            list.Add(new AciColorOption(190, "190 - 黄绿"));
            list.Add(new AciColorOption(200, "200 - 绿"));
            list.Add(new AciColorOption(210, "210 - 青绿"));
            list.Add(new AciColorOption(220, "220 - 蓝绿"));
            list.Add(new AciColorOption(230, "230 - 蓝"));
            list.Add(new AciColorOption(240, "240 - 紫"));
            list.Add(new AciColorOption(250, "250 - 洋红"));
            list.Add(new AciColorOption(251, "251 - 灰"));
            list.Add(new AciColorOption(252, "252 - 灰"));
            list.Add(new AciColorOption(253, "253 - 灰"));
            list.Add(new AciColorOption(254, "254 - 灰"));
            list.Add(new AciColorOption(255, "255 - 白"));
            return list;
        }

        private static List<string> BuildInstalledFonts()
        {
            var list = new List<string>();
            try
            {
                FontFamily[] families = FontFamily.Families;
                foreach (FontFamily family in families)
                {
                    string name = family.Name;
                    if (!string.IsNullOrEmpty(name) && !list.Contains(name))
                        list.Add(name);
                }
            }
            catch (Exception) { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            if (!list.Contains("宋体")) list.Add("宋体");
            if (!list.Contains("SimSun")) list.Add("SimSun");
            return list;
        }

        /// <summary>
        /// 重新扫描本机 CAD 字形。除标准 AutoCAD/ZWCAD 目录外，还读取配置中
        /// postprocess.text.shx_search_paths 指定的目录，便于用户指向自己的字体库。
        /// </summary>
        public static void RefreshShxFontFiles(object profile)
        {
            _shxFontFiles = BuildShxFontFiles(profile);
        }

        private static List<string> BuildShxFontFiles(object profile)
        {
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddShxDirFromEnv(dirs, "CADFONTDIR");
            AddShxDirFromEnv(dirs, "CAD_FONT_DIR");
            AddShxDirFromEnv(dirs, "CADFONTSDIR");

            // 用户机器上已安装的 CAD 字形库；即使没有安装 AutoCAD 也能直接选用。
            AddFontDirIfExists(@"D:\Code\Plugins\CADFonts\Fonts", dirs);
            AddFontDirIfExists(Path.Combine(ToolConfig.AssemblyDir, "fonts"), dirs);
            AddFontDirIfExists(Path.Combine(ToolConfig.InstallDir, "fonts"), dirs);

            AddRegistryFontDirs(dirs);
            AddStandardFontDirs(dirs);
            AddProfileFontDirs(profile, dirs);

            var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var foundDirs = new List<string>();
            foreach (string dir in dirs)
            {
                try
                {
                    string[] files = Directory.GetFiles(dir, "*.shx", SearchOption.TopDirectoryOnly);
                    if (files.Length == 0) continue;
                    if (!foundDirs.Contains(dir)) foundDirs.Add(dir);
                    foreach (string file in files)
                    {
                        string name = Path.GetFileName(file);
                        if (!byName.ContainsKey(name)) byName.Add(name, name);
                    }
                }
                catch (Exception) { }
            }

            // 国标常用字形始终可选；未安装时仍给出默认 gbenor.shx，避免下拉为空。
            foreach (string name in _preferredShxFonts)
            {
                if (!byName.ContainsKey(name)) byName.Add(name, name);
            }

            var list = new List<string>(byName.Values);
            list.Sort(delegate(string a, string b)
            {
                int ia = Array.IndexOf(_preferredShxFonts, a);
                int ib = Array.IndexOf(_preferredShxFonts, b);
                if (ia >= 0 && ib < 0) return -1;
                if (ia < 0 && ib >= 0) return 1;
                if (ia >= 0 && ib >= 0 && ia != ib) return ia.CompareTo(ib);
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            foundDirs.Sort(StringComparer.OrdinalIgnoreCase);
            _shxFontDirs = foundDirs;
            return list;
        }

        private static void AddShxDirFromEnv(HashSet<string> dirs, string name)
        {
            string value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrEmpty(value)) return;
            string[] parts = value.Split(new char[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts) AddFontDirIfExists(part, dirs);
        }

        private static void AddFontDirIfExists(string path, HashSet<string> dirs)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string full;
                try { full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim())); }
                catch (Exception) { return; }
                if (Directory.Exists(full)) dirs.Add(full);
                else if (Directory.Exists(Path.Combine(full, "Fonts"))) dirs.Add(Path.Combine(full, "Fonts"));
            }
            catch (Exception) { }
        }

        private static void AddRegistryFontDirs(HashSet<string> dirs)
        {
            string[] paths = new string[]
            {
                @"SOFTWARE\Autodesk\AutoCAD", @"SOFTWARE\WOW6432Node\Autodesk\AutoCAD",
                @"SOFTWARE\ZWCAD", @"SOFTWARE\Gstarsoft\GstarCAD"
            };
            RegistryKey[] roots = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };
            foreach (RegistryKey root in roots)
            {
                foreach (string path in paths)
                {
                    try
                    {
                        using (RegistryKey key = root.OpenSubKey(path))
                        {
                            if (key != null) ScanAcadRegistry(key, dirs, 0);
                        }
                    }
                    catch (Exception) { }
                }
            }
        }

        private static void ScanAcadRegistry(RegistryKey key, HashSet<string> dirs, int depth)
        {
            if (depth > 4) return;
            try
            {
                object install = key.GetValue("InstallDir");
                if (install != null) AddFontDirIfExists(install.ToString(), dirs);
                object fontDir = key.GetValue("FontsDir");
                if (fontDir != null) AddFontDirIfExists(fontDir.ToString(), dirs);
                foreach (string name in key.GetSubKeyNames())
                {
                    try
                    {
                        using (RegistryKey child = key.OpenSubKey(name))
                        {
                            if (child != null) ScanAcadRegistry(child, dirs, depth + 1);
                        }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        private static void AddStandardFontDirs(HashSet<string> dirs)
        {
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string programData = Environment.GetEnvironmentVariable("ProgramData");
            string[] roots = new string[]
            {
                programFiles, programFilesX86, local, roaming, programData, @"C:\Autodesk"
            };
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(root))
                    {
                        string name = Path.GetFileName(sub);
                        if (name == null) continue;
                        bool cad = name.IndexOf("AutoCAD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   name.IndexOf("ZWCAD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   name.IndexOf("GstarCAD", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!cad) continue;
                        AddFontDirIfExists(Path.Combine(sub, "Fonts"), dirs);
                        foreach (string child in Directory.GetDirectories(sub))
                            AddFontDirIfExists(Path.Combine(child, "Fonts"), dirs);
                    }
                }
                catch (Exception) { }
            }
        }

        private static void AddProfileFontDirs(object profile, HashSet<string> dirs)
        {
            if (profile == null) return;
            try
            {
                object post = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "postprocess")));
                object text = GetValue(post, "text");
                object raw = GetValue(text, "shx_search_paths");
                object[] array = raw as object[];
                if (array != null)
                {
                    foreach (object item in array)
                    {
                        if (item != null) AddFontDirIfExists(Convert.ToString(item, CultureInfo.InvariantCulture), dirs);
                    }
                    return;
                }
                string value = raw == null ? "" : Convert.ToString(raw, CultureInfo.InvariantCulture);
                foreach (string part in value.Split(new char[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    AddFontDirIfExists(part, dirs);
            }
            catch (Exception) { }
        }

        private static object GetValue(object value, string key)
        {
            var dict = value as Dictionary<string, object>;
            object found;
            return dict != null && dict.TryGetValue(key, out found) ? found : null;
        }

        private static void EnsureColor(int id)
        {
            foreach (AciColorOption option in _aciColors)
            {
                if (option.Id == id) return;
            }
            _aciColors.Add(new AciColorOption(id, id.ToString(CultureInfo.InvariantCulture) + " - 自定义"));
        }

        private static void EnsureTextColor(int id)
        {
            if (id == 0) return;
            foreach (AciColorOption option in _textAciColors)
            {
                if (option.Id == id) return;
            }
            _textAciColors.Add(new AciColorOption(id, id.ToString(CultureInfo.InvariantCulture) + " - 自定义"));
        }

        private static void EnsureLineWeight(double mm)
        {
            foreach (LineWeightOption option in _lineWeights)
            {
                if (Math.Abs(option.Mm - mm) < 0.0001) return;
            }
            var list = new List<LineWeightOption>(_lineWeights);
            list.Add(new LineWeightOption(mm, mm.ToString("0.##", CultureInfo.InvariantCulture) + " mm - 自定义"));
            _lineWeights = list.ToArray();
        }

        public static object LoadProfile(string path)
        {
            return DwgMappingBuilder.LoadProfile(path);
        }

        public static object LoadDefaultProfile()
        {
            return DwgMappingBuilder.LoadProfile(DefaultProfilePath);
        }

        /// <summary>国标默认图层文字颜色：标注/引线/文本层=黄(2)，其余随层(256)。
        /// 与「线绿、文字黄」一致；图框/轮廓层文字极少，默认随层保持原样。</summary>
        internal static int DefaultTextColorForLayer(string name)
        {
            if (string.IsNullOrEmpty(name)) return 256;
            if (name == "08标注层" || name == "09参考引线层" || name == "11文本层") return 2;
            return 256;
        }

        public static void Read(object profile,
            ObservableCollection<LayerMapRow> layers,
            ObservableCollection<FontMapRow> fonts,
            ObservableCollection<EntityMapRow> entities)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            if (layers == null || fonts == null || entities == null)
                throw new ArgumentNullException("rows");

            layers.Clear();
            fonts.Clear();
            entities.Clear();

            foreach (object raw in ToolsJson.Array(profile, "layers"))
            {
                string name = ToolsJson.Str(raw, "name");
                if (string.IsNullOrEmpty(name)) continue;
                int color = ToolsJson.Int(raw, "color", 7);
                EnsureColor(color);
                // text_color=256 表示随层；缺失时按国标默认：标注/引线/文本层=黄(2)，其余随层。
                int textColor = ToolsJson.Int(raw, "text_color", -1);
                if (textColor < 0)
                    textColor = DefaultTextColorForLayer(name);
                if (textColor < 0 || textColor > 256) textColor = 256;
                EnsureTextColor(textColor);
                // 每图层文本样式：字体/大字体/字高/宽度/倾斜；缺省=继承（不覆盖原排版）。
                string textFont = (ToolsJson.Str(raw, "text_font", "") ?? "").Trim();
                string textBigFont = (ToolsJson.Str(raw, "text_bigfont", "") ?? "").Trim();
                double textHeight = ToolsJson.Num(raw, "text_height", 0);
                string textHeightText = (textHeight > 0 && textHeight <= 500)
                    ? FormatNumber(textHeight) : "";
                double textWidth = ToolsJson.Num(raw, "text_width", 0);
                string textWidthText = (textWidth >= 0.1 && textWidth <= 10)
                    ? FormatNumber(textWidth) : "";
                double textOblique = ToolsJson.Num(raw, "text_oblique", -999);
                string textObliqueText = (textOblique >= -85 && textOblique <= 85)
                    ? FormatNumber(textOblique) : "";
                string description = ToolsJson.Str(raw, "description", "");
                double lineWeight = ToolsJson.Num(raw, "lineweight", -1);
                if (lineWeight < 0 || lineWeight > 10)
                    lineWeight = description.Contains("线宽0.5") ? 0.5 : 0.25;
                EnsureLineWeight(lineWeight);
                layers.Add(new LayerMapRow
                {
                    Name = name,
                    ColorId = color,
                    TextColorId = textColor,
                    TextFont = textFont,
                    TextBigFont = textBigFont,
                    TextHeightText = textHeightText,
                    TextWidthText = textWidthText,
                    TextObliqueText = textObliqueText,
                    Linetype = ToolsJson.Str(raw, "linetype", "Continuous"),
                    LineWeightMm = lineWeight,
                    Description = description
                });
            }

            foreach (object raw in ToolsJson.Array(profile, "fonts"))
            {
                string cad = ToolsJson.Str(raw, "cad_font");
                string win = ToolsJson.Str(raw, "windows_font");
                if (string.IsNullOrEmpty(cad) && string.IsNullOrEmpty(win)) continue;
                double width = ToolsJson.Num(raw, "width", 1.0);
                fonts.Add(new FontMapRow
                {
                    CadFont = cad ?? "",
                    WindowsFont = win ?? "",
                    WidthText = width.ToString("0.##", CultureInfo.InvariantCulture),
                    Description = ToolsJson.Str(raw, "description", "")
                });
            }

            foreach (object raw in ToolsJson.Array(profile, "entities"))
            {
                string entity = ToolsJson.Str(raw, "entity");
                if (string.IsNullOrEmpty(entity)) continue;
                entities.Add(new EntityMapRow
                {
                    Entity = entity,
                    Layer = ToolsJson.Str(raw, "layer", "01粗实线层"),
                    Color = ToolsJson.Str(raw, "color", "BYLAYER"),
                    Linestyle = ToolsJson.Str(raw, "linestyle", "BYLAYER"),
                    Description = ToolsJson.Str(raw, "description", "")
                });
            }
        }

        private static Dictionary<string, object> CloneDict(object raw)
        {
            var dict = raw as Dictionary<string, object>;
            return dict == null ? new Dictionary<string, object>() : new Dictionary<string, object>(dict);
        }

        private static string RawText(Dictionary<string, object> raw, string key, string fallback)
        {
            object value;
            if (raw != null && raw.TryGetValue(key, out value) && value != null)
            {
                if (value is int || value is long || value is short || value is byte)
                    return Convert.ToString(value, CultureInfo.InvariantCulture);
                if (value is double || value is float || value is decimal)
                {
                    double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                    // JavaScriptSerializer 会把 4.0 解析成 decimal，直接 ToString 会显示 4.0；
                    // 整数值按整数显示，小数保留最多 6 位。
                    if (Math.Abs(number - Math.Round(number)) < 1e-9 && Math.Abs(number) < 1e12)
                        return ((long)Math.Round(number)).ToString(CultureInfo.InvariantCulture);
                    return FormatNumber(number);
                }
                return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
            return fallback;
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static void SetRawDouble(Dictionary<string, object> raw, string key, string text, double fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            double value;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                raw[key] = value;
            else
                raw[key] = fallback;
        }

        private static void SetRawInt(Dictionary<string, object> raw, string key, string text, int fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            int value;
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                double parsed;
                if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                    value = (int)Math.Round(parsed);
                else
                    value = fallback;
            }
            raw[key] = value;
        }

        private static double ParseDouble(string text, double fallback)
        {
            double value;
            return double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                ? value : fallback;
        }

        public static bool GetTemplateBool(object profile, string key, bool fallback)
        {
            object template = GetValue(profile, "template_styles");
            if (template == null) return fallback;
            object value;
            var dict = template as Dictionary<string, object>;
            if (dict != null && dict.TryGetValue(key, out value) && value != null)
            {
                if (value is bool) return (bool)value;
                return ParseBool(Convert.ToString(value, CultureInfo.InvariantCulture), fallback);
            }
            return fallback;
        }

        public static void SetTemplateBool(object profile, string key, bool value)
        {
            var root = profile as Dictionary<string, object>;
            if (root == null) return;
            object node;
            if (!root.TryGetValue("template_styles", out node)) return;
            var template = node as Dictionary<string, object>;
            if (template != null) template[key] = value;
        }

        /// <summary>读取 profile.template_styles 到四类可编辑样式行。</summary>
        public static void ReadTemplateStyles(object profile,
            ObservableCollection<TextStyleRow> textRows,
            ObservableCollection<DimStyleRow> dimRows,
            ObservableCollection<LeaderStyleRow> leaderRows,
            ObservableCollection<TableStyleRow> tableRows)
        {
            if (textRows != null) textRows.Clear();
            if (dimRows != null) dimRows.Clear();
            if (leaderRows != null) leaderRows.Clear();
            if (tableRows != null) tableRows.Clear();
            object template = GetValue(profile, "template_styles");
            if (template == null) return;

            if (textRows != null)
            {
                foreach (object raw in ToolsJson.Array(template, "text_styles"))
                {
                    var dict = CloneDict(raw);
                    string name = ToolsJson.Str(raw, "name", "");
                    if (string.IsNullOrEmpty(name)) continue;
                    textRows.Add(new TextStyleRow
                    {
                        Name = name,
                        Font = RawText(dict, "font", ""),
                        BigFont = RawText(dict, "bigfont", ""),
                        WidthText = NumText(dict, "width", "1"),
                        ObliqueText = NumText(dict, "oblique", "0"),
                        HeightText = NumText(dict, "height", "0"),
                        Raw = dict
                    });
                }
            }
            if (dimRows != null)
            {
                foreach (object raw in ToolsJson.Array(template, "dim_styles"))
                {
                    var dict = CloneDict(raw);
                    string name = ToolsJson.Str(raw, "name", "");
                    if (string.IsNullOrEmpty(name)) continue;
                    dimRows.Add(new DimStyleRow
                    {
                        Name = name,
                        DimScaleText = RawText(dict, "dimscale", ""),
                        DimTxtText = RawText(dict, "dimtxt", ""),
                        DimAszText = RawText(dict, "dimasz", ""),
                        DimExoText = RawText(dict, "dimexo", ""),
                        DimExeText = RawText(dict, "dimexe", ""),
                        DimGapText = RawText(dict, "dimgap", ""),
                        DimDliText = RawText(dict, "dimdli", ""),
                        DimDecText = RawText(dict, "dimdec", ""),
                        DimLfacText = RawText(dict, "dimlfac", ""),
                        DimTxSty = RawText(dict, "dimtxsty", ""),
                        DimBlk = RawText(dict, "dimblk", ""),
                        DimLdrBlk = RawText(dict, "dimldrblk", ""),
                        Raw = dict
                    });
                }
            }
            if (leaderRows != null)
            {
                foreach (object raw in ToolsJson.Array(template, "leader_styles"))
                {
                    var dict = CloneDict(raw);
                    string name = ToolsJson.Str(raw, "name", "");
                    if (string.IsNullOrEmpty(name)) continue;
                    leaderRows.Add(new LeaderStyleRow
                    {
                        Name = name,
                        CharHeightText = RawText(dict, "char_height", "4"),
                        ArrowSizeText = RawText(dict, "arrow_head_size", "4"),
                        DoglegText = RawText(dict, "dogleg_length", "8"),
                        LandingGapText = RawText(dict, "landing_gap_size", "2"),
                        ScaleText = RawText(dict, "scale", "1"),
                        TextStyle = RawText(dict, "text_style", "Standard"),
                        Linetype = RawText(dict, "leader_linetype", "ByBlock"),
                        HasLandingText = RawText(dict, "has_landing", "1"),
                        HasDoglegText = RawText(dict, "has_dogleg", "1"),
                        Raw = dict
                    });
                }
            }
            if (tableRows != null)
            {
                foreach (object raw in ToolsJson.Array(template, "table_styles"))
                {
                    var row = new TableStyleRow
                    {
                        Name = ToolsJson.Str(raw, "name", ""),
                        DirectionText = RawText(CloneDict(raw), "direction", "0")
                    };
                    if (string.IsNullOrEmpty(row.Name)) continue;
                    object[] margins = ToolsJson.Array(raw, "margins");
                    row.HorizontalMarginText = margins.Length > 0 && margins[0] != null
                        ? Convert.ToString(margins[0], CultureInfo.InvariantCulture) : "";
                    row.VerticalMarginText = margins.Length > 1 && margins[1] != null
                        ? Convert.ToString(margins[1], CultureInfo.InvariantCulture) : "";
                    foreach (object pairObj in ToolsJson.Array(raw, "raw"))
                    {
                        object[] pair = pairObj as object[];
                        if (pair == null || pair.Length < 2) continue;
                        int code;
                        if (!int.TryParse(Convert.ToString(pair[0], CultureInfo.InvariantCulture),
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out code))
                            continue;
                        row.RawPairs.Add(new object[] { code, Convert.ToString(pair[1], CultureInfo.InvariantCulture) ?? "" });
                    }
                    tableRows.Add(row);
                }
            }
        }

        private static string NumText(Dictionary<string, object> raw, string key, string fallback)
        {
            object value;
            if (raw != null && raw.TryGetValue(key, out value) && value != null)
            {
                double number;
                if (value is int || value is long || value is double || value is float || value is decimal)
                    return FormatNumber(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                if (double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                    return FormatNumber(number);
            }
            return fallback;
        }

        /// <summary>把四类可编辑样式行写回 profile.template_styles。</summary>
        public static void WriteTemplateStyles(object profile,
            ObservableCollection<TextStyleRow> textRows,
            ObservableCollection<DimStyleRow> dimRows,
            ObservableCollection<LeaderStyleRow> leaderRows,
            ObservableCollection<TableStyleRow> tableRows)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            var root = profile as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("样式配置根节点不是对象。");

            object existingNode;
            root.TryGetValue("template_styles", out existingNode);
            var template = existingNode as Dictionary<string, object>;
            bool hasRows = (textRows != null && textRows.Count > 0) ||
                           (dimRows != null && dimRows.Count > 0) ||
                           (leaderRows != null && leaderRows.Count > 0) ||
                           (tableRows != null && tableRows.Count > 0);
            if (template == null && !hasRows) return;
            if (template == null) template = new Dictionary<string, object>();

            if (textRows != null)
            {
                object[] arr = new object[textRows.Count];
                for (int i = 0; i < textRows.Count; i++)
                {
                    TextStyleRow row = textRows[i];
                    var raw = CloneDict(row.Raw);
                    raw["name"] = row.Name;
                    raw["font"] = row.Font ?? "";
                    raw["bigfont"] = row.BigFont ?? "";
                    SetRawDouble(raw, "width", row.WidthText, 1.0);
                    SetRawDouble(raw, "oblique", row.ObliqueText, 0.0);
                    SetRawDouble(raw, "height", row.HeightText, 0.0);
                    arr[i] = raw;
                }
                template["text_styles"] = arr;
            }
            if (dimRows != null)
            {
                object[] arr = new object[dimRows.Count];
                for (int i = 0; i < dimRows.Count; i++)
                {
                    DimStyleRow row = dimRows[i];
                    var raw = CloneDict(row.Raw);
                    raw["name"] = row.Name;
                    SetRawDouble(raw, "dimscale", row.DimScaleText, 1.0);
                    SetRawDouble(raw, "dimtxt", row.DimTxtText, 3.5);
                    SetRawDouble(raw, "dimasz", row.DimAszText, 3.5);
                    SetRawDouble(raw, "dimexo", row.DimExoText, 0.625);
                    SetRawDouble(raw, "dimexe", row.DimExeText, 1.25);
                    SetRawDouble(raw, "dimgap", row.DimGapText, 1.0);
                    SetRawDouble(raw, "dimdli", row.DimDliText, 8.0);
                    SetRawDouble(raw, "dimlfac", row.DimLfacText, 1.0);
                    SetRawInt(raw, "dimdec", row.DimDecText, 2);
                    if (row.DimTxSty != null) raw["dimtxsty"] = row.DimTxSty;
                    if (row.DimBlk != null) raw["dimblk"] = row.DimBlk;
                    if (row.DimLdrBlk != null) raw["dimldrblk"] = row.DimLdrBlk;
                    arr[i] = raw;
                }
                template["dim_styles"] = arr;
            }
            if (leaderRows != null)
            {
                object[] arr = new object[leaderRows.Count];
                for (int i = 0; i < leaderRows.Count; i++)
                {
                    LeaderStyleRow row = leaderRows[i];
                    var raw = CloneDict(row.Raw);
                    raw["name"] = row.Name;
                    SetRawDouble(raw, "char_height", row.CharHeightText, 4.0);
                    SetRawDouble(raw, "arrow_head_size", row.ArrowSizeText, 4.0);
                    SetRawDouble(raw, "dogleg_length", row.DoglegText, 8.0);
                    SetRawDouble(raw, "landing_gap_size", row.LandingGapText, 2.0);
                    SetRawDouble(raw, "scale", row.ScaleText, 1.0);
                    SetRawInt(raw, "has_landing", row.HasLandingText, 1);
                    SetRawInt(raw, "has_dogleg", row.HasDoglegText, 1);
                    raw["text_style"] = row.TextStyle ?? "Standard";
                    raw["leader_linetype"] = row.Linetype ?? "ByBlock";
                    arr[i] = raw;
                }
                template["leader_styles"] = arr;
            }
            if (tableRows != null)
            {
                object[] arr = new object[tableRows.Count];
                for (int i = 0; i < tableRows.Count; i++)
                {
                    TableStyleRow row = tableRows[i];
                    var raw = new Dictionary<string, object>();
                    raw["name"] = row.Name;
                    int direction;
                    if (!int.TryParse((row.DirectionText ?? "").Trim(), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out direction))
                        direction = 0;
                    raw["direction"] = direction;
                    raw["margins"] = new object[]
                    {
                        ParseDouble(row.HorizontalMarginText, 0.0),
                        ParseDouble(row.VerticalMarginText, 0.0)
                    };
                    var rawPairs = new object[row.RawPairs.Count];
                    for (int p = 0; p < row.RawPairs.Count; p++)
                        rawPairs[p] = new object[] { row.RawPairs[p][0], row.RawPairs[p][1] };
                    raw["raw"] = rawPairs;
                    arr[i] = raw;
                }
                template["table_styles"] = arr;
            }
            root["template_styles"] = template;
        }

        public static string Validate(ObservableCollection<FontMapRow> fonts)
        {
            if (fonts == null) return null;
            foreach (FontMapRow row in fonts)
            {
                double width;
                if (!double.TryParse(row.WidthText, NumberStyles.Float, CultureInfo.InvariantCulture, out width) || width <= 0)
                    return "字体宽度必须是大于 0 的数字（CAD 字体：" + row.CadFont + "）。";
            }
            return null;
        }

        public static string Validate(ObservableCollection<FontMapRow> fonts,
            ObservableCollection<LayerMapRow> layers)
        {
            string error = Validate(fonts);
            if (!string.IsNullOrEmpty(error)) return error;
            if (layers == null) return null;
            foreach (LayerMapRow row in layers)
            {
                if (row.LineWeightMm < 0 || row.LineWeightMm > 10)
                    return "图层线宽必须在 0 到 10 mm 之间（图层：" + row.Name + "）。";
                double ignored;
                if (!string.IsNullOrWhiteSpace(row.TextHeightText) &&
                    (!double.TryParse(row.TextHeightText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ignored) ||
                     ignored <= 0 || ignored > 500))
                    return "图层文本字高必须是大于 0 且不超过 500 的毫米数，留空表示继承（图层：" + row.Name + "）。";
                if (!string.IsNullOrWhiteSpace(row.TextWidthText) &&
                    (!double.TryParse(row.TextWidthText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ignored) ||
                     ignored < 0.1 || ignored > 10))
                    return "图层文本宽度因子必须在 0.1 到 10 之间，留空表示继承（图层：" + row.Name + "）。";
                if (!string.IsNullOrWhiteSpace(row.TextObliqueText) &&
                    (!double.TryParse(row.TextObliqueText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ignored) ||
                     ignored < -85 || ignored > 85))
                    return "图层文本倾斜角必须在 -85 到 85 度之间，留空表示继承（图层：" + row.Name + "）。";
                string fontError = ValidateFontName(row.TextFont, "文本字体", row.Name);
                if (!string.IsNullOrEmpty(fontError)) return fontError;
                fontError = ValidateFontName(row.TextBigFont, "大字体", row.Name);
                if (!string.IsNullOrEmpty(fontError)) return fontError;
            }
            return null;
        }

        private static string ValidateFontName(string font, string fieldLabel, string layerName)
        {
            if (string.IsNullOrWhiteSpace(font)) return null;
            string trimmed = font.Trim();
            if (trimmed.Length > 120)
                return "图层" + fieldLabel + "名称过长（图层：" + layerName + "）。";
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                if (trimmed.IndexOf(c) >= 0)
                    return "图层" + fieldLabel + "不能包含路径或非法字符（图层：" + layerName + "）。";
            }
            return null;
        }

        private static double ParseLayerNumber(string text, double min, double max, double fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            double value;
            if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return fallback;
            if (value < min || value > max) return fallback;
            return value;
        }

        // text_oblique 的 -999 为「继承」哨兵（合法倾斜角为 -85..85，含显式 0 正体）。
        internal const double ObliqueInheritSentinel = -999;

        private static string TrimFont(string value)
        {
            return (value ?? "").Trim();
        }

        public static void Write(object profile,
            ObservableCollection<LayerMapRow> layers,
            ObservableCollection<FontMapRow> fonts,
            ObservableCollection<EntityMapRow> entities)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            var root = profile as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("样式配置根节点不是对象。");

            var layerArray = new object[layers == null ? 0 : layers.Count];
            if (layers != null)
            {
                for (int i = 0; i < layers.Count; i++)
                {
                    LayerMapRow row = layers[i];
                    int textColor = row.TextColorId;
                    if (textColor < 0 || textColor > 256) textColor = 256;
                    double textHeight = ParseLayerNumber(row.TextHeightText, 0.01, 500, 0);
                    double textWidth = ParseLayerNumber(row.TextWidthText, 0.1, 10, 0);
                    double textOblique = ParseLayerNumber(row.TextObliqueText, -85, 85, ObliqueInheritSentinel);
                    layerArray[i] = new Dictionary<string, object>
                    {
                        { "name", row.Name },
                        { "color", row.ColorId },
                        { "text_color", textColor },
                        { "text_font", TrimFont(row.TextFont) },
                        { "text_bigfont", TrimFont(row.TextBigFont) },
                        { "text_height", textHeight },
                        { "text_width", textWidth },
                        { "text_oblique", textOblique },
                        { "linetype", string.IsNullOrEmpty(row.Linetype) ? "Continuous" : row.Linetype },
                        { "lineweight", row.LineWeightMm },
                        { "description", row.Description ?? "" }
                    };
                }
            }
            root["layers"] = layerArray;

            var fontArray = new object[fonts == null ? 0 : fonts.Count];
            if (fonts != null)
            {
                for (int i = 0; i < fonts.Count; i++)
                {
                    FontMapRow row = fonts[i];
                    double width;
                    if (!double.TryParse(row.WidthText, NumberStyles.Float, CultureInfo.InvariantCulture, out width))
                        width = 1.0;
                    fontArray[i] = new Dictionary<string, object>
                    {
                        { "cad_font", row.CadFont ?? "" },
                        { "windows_font", row.WindowsFont ?? "" },
                        { "width", width },
                        { "description", row.Description ?? "" }
                    };
                }
            }
            root["fonts"] = fontArray;

            var entityArray = new object[entities == null ? 0 : entities.Count];
            if (entities != null)
            {
                for (int i = 0; i < entities.Count; i++)
                {
                    EntityMapRow row = entities[i];
                    entityArray[i] = new Dictionary<string, object>
                    {
                        { "entity", row.Entity },
                        { "layer", row.Layer ?? "" },
                        { "color", string.IsNullOrEmpty(row.Color) ? "BYLAYER" : row.Color },
                        { "linestyle", string.IsNullOrEmpty(row.Linestyle) ? "BYLAYER" : row.Linestyle },
                        { "description", row.Description ?? "" }
                    };
                }
            }
            root["entities"] = entityArray;
        }

        public static int GetInt(object profile, string section, string key, int fallback)
        {
            object node = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, section)));
            return ToolsJson.Int(node, key, fallback);
        }

        public static string GetString(object profile, string section, string key, string fallback)
        {
            object node = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, section)));
            return ToolsJson.Str(node, key, fallback);
        }

        public static bool GetBool(object profile, string section, string key, bool fallback)
        {
            string value = GetString(profile, section, key, fallback ? "true" : "false");
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        public static void SetExportValue(object profile, string key, object value)
        {
            var root = profile as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("样式配置根节点不是对象。");
            object node = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "export")));
            var export = node as Dictionary<string, object>;
            if (export == null) export = new Dictionary<string, object>();
            export[key] = value;
            root["export"] = export;
        }

        /// <summary>
        /// Ensure the active polish spec exists next to the profile before export. The mapping UI
        /// normally generates it via Apply(); this is a fallback for direct config edits or defaults.
        /// </summary>
        /// <summary>Read a value from the postprocess section of a profile.</summary>
        public static string GetPostValue(object profile, string group, string key, string fallback)
        {
            object node = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "postprocess")));
            if (string.IsNullOrEmpty(group))
                return ToolsJson.Str(node, key, fallback);
            object sub = GetValue(node, group);
            return ToolsJson.Str(sub, key, fallback);
        }

        /// <summary>Set a value in the postprocess section of a profile, creating nodes as needed.</summary>
        public static void SetPostValue(object profile, string group, string key, object value)
        {
            var root = profile as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("样式配置根节点不是对象。");
            object postNode = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "postprocess")));
            var post = postNode as Dictionary<string, object> ?? new Dictionary<string, object>();
            object subNode = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(post, group)));
            var sub = subNode as Dictionary<string, object> ?? new Dictionary<string, object>();
            sub[key] = value;
            post[group] = sub;
            root["postprocess"] = post;
        }

        /// <summary>Set a top-level boolean in the postprocess section.</summary>
        public static void SetPostFlag(object profile, string key, bool value)
        {
            var root = profile as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("样式配置根节点不是对象。");
            object postNode = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "postprocess")));
            var post = postNode as Dictionary<string, object> ?? new Dictionary<string, object>();
            post[key] = value;
            root["postprocess"] = post;
        }

        public static string EnsurePolishSpec(object profile, string profilePath)
        {
            return EnsurePolishSpec(profile, profilePath, 0, 0);
        }

        public static string EnsurePolishSpec(object profile, string profilePath,
            double scaleNumerator, double scaleDenominator)
        {
            string dir = string.IsNullOrEmpty(profilePath)
                ? ToolConfig.ConfigDir
                : Path.GetDirectoryName(profilePath);
            string path = Path.Combine(dir, "active-polish.json");
            // 必须每次按当前配置重写：UI 调整/恢复默认后 config 变了，旧缓存会让后处理沿用过期样式。
            ToolConfig.WriteTextUtf8(path, BuildPolishJson(profile, scaleNumerator, scaleDenominator));
            return path;
        }

        public static Dictionary<string, string> EntityLayers(object profile)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (object raw in ToolsJson.Array(profile, "entities"))
            {
                string entity = ToolsJson.Str(raw, "entity");
                string layer = ToolsJson.Str(raw, "layer");
                if (!string.IsNullOrEmpty(entity) && !string.IsNullOrEmpty(layer))
                    result[entity] = layer;
            }
            return result;
        }

        public static IList<string> Linetypes(object profile)
        {
            var result = new List<string>();
            foreach (string name in _standardLinetypes)
            {
                if (!result.Contains(name)) result.Add(name);
            }
            foreach (object raw in ToolsJson.Array(profile, "linetypes"))
            {
                string name = ToolsJson.Str(raw, "name");
                if (!string.IsNullOrEmpty(name) && !result.Contains(name))
                    result.Add(name);
            }
            return result;
        }

        public static ApplyResult Apply(object profile, string activeProfilePath)
        {
            ToolConfig.EnsureDirectories();
            return Apply(profile, activeProfilePath, ToolConfig.ConfigDir, ToolConfig.WorkspaceDir);
        }

        public static ApplyResult Apply(object profile, string activeProfilePath, string configDir, string workspaceDir)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            if (string.IsNullOrEmpty(activeProfilePath)) throw new ArgumentException("活动配置路径不能为空。", "activeProfilePath");
            Directory.CreateDirectory(configDir);
            string mapDir = Path.Combine(workspaceDir, "maps");
            string fontDir = Path.Combine(workspaceDir, "fonts");
            Directory.CreateDirectory(mapDir);
            Directory.CreateDirectory(fontDir);

            string json = PrettyJson(profile);
            ToolConfig.WriteTextUtf8(activeProfilePath, json);
            string mapPath = Path.Combine(mapDir, "active-map.txt");
            string fontPath = Path.Combine(fontDir, "active-drawfontmap.txt");
            DwgMappingBuilder.GenerateMapFile(profile, mapPath);
            DwgMappingBuilder.GenerateFontFragment(profile, fontPath);
            string lineWeightsPath = Path.Combine(configDir, "active-lineweights.json");
            ToolConfig.WriteTextUtf8(lineWeightsPath, BuildLineWeightsJson(profile));
            string polishPath = Path.Combine(configDir, "active-polish.json");
            ToolConfig.WriteTextUtf8(polishPath, BuildPolishJson(profile));

            return new ApplyResult
            {
                ProfilePath = activeProfilePath,
                MapPath = mapPath,
                FontFragmentPath = fontPath,
                LineWeightsPath = lineWeightsPath,
                PolishPath = polishPath,
                AppliedAt = DateTime.Now
            };
        }

        private static string BuildLineWeightsJson(object profile)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"layers\": {");
            bool first = true;
            foreach (object raw in ToolsJson.Array(profile, "layers"))
            {
                string name = ToolsJson.Str(raw, "name");
                if (string.IsNullOrEmpty(name)) continue;
                double mm = ToolsJson.Num(raw, "lineweight", 0.25);
                if (!first) sb.AppendLine(",");
                sb.Append("    ");
                WriteJsonString(sb, name);
                sb.Append(": ").Append(mm.ToString("0.##", CultureInfo.InvariantCulture));
                first = false;
            }
            sb.AppendLine();
            sb.AppendLine("  }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// Build the spec consumed by tools/polish_dwg.py. It merges the per-layer lineweight
        /// values with the postprocess options (font, dimension style, geometry regroup) so a
        /// single LibreDWG round-trip applies every style fix at export time.
        /// </summary>
        internal static string BuildPolishJson(object profile,
            double scaleNumerator = 0, double scaleDenominator = 0)
        {
            object node = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "postprocess")));
            var post = node as Dictionary<string, object> ?? new Dictionary<string, object>();

            // Defaults for text/dim so the spec is valid even when a custom profile omits postprocess.
            var textDefaults = new Dictionary<string, object>
            {
                { "font_kind", "shx" }, { "prefer_source_font", false },
                { "compensate_text_height", true },
                { "fallback_fonts", new object[0] },
                { "font_file", "gbenor.shx" }, { "font_display", "GBENOR.SHX + GBCBIG.SHX" },
                { "shx_font", "GBENOR.SHX" }, { "shx_bigfont", "GBCBIG.SHX" },
                { "style_prefix", "SLDTEXTSTYLE" }
            };
            var dimDefaults = new Dictionary<string, object>
            {
                { "decimals", 2 }, { "zero_suppress", 10 }, { "color_mode", "bylayer" },
                { "text_color", 2 }, { "text_height", 3.5 }, { "fit_text_height", false },
                { "decimal_separator", 46 }, { "linear_unit", 2 },
                { "style_prefix", "SLDDIMSTYLE" }, { "text_style", "SLDTEXTSTYLE0" },
                { "normalize_defaults", true }, { "default_dim_style", "auto" },
                { "default_text_style", "SLDTEXTSTYLE0" }, { "normalize_dim_styles", "Standard,ISO-25" },
                { "sync_standard_text_style", true }, { "force_horizontal_dim_text", false },
                { "freeze_note_dimensions", true }
            };
            object textNode;
            if (post.TryGetValue("text", out textNode))
            {
                var td = textNode as Dictionary<string, object>;
                if (td != null)
                    foreach (var kv in td) textDefaults[kv.Key] = kv.Value;
            }
            object dimNode;
            if (post.TryGetValue("dim", out dimNode))
            {
                var dd = dimNode as Dictionary<string, object>;
                if (dd != null)
                    foreach (var kv in dd) dimDefaults[kv.Key] = kv.Value;
            }
            // 固定模式：使用新建 A2/1:5 初始化图中“线性标注”的 DIMTXSTY=Standard 对应字体。
            // 实测该样式字体为 GBENOR.SHX + GBCBIG.SHX；不跟随配置字体或源字体。
            textDefaults["font_kind"] = "shx";
            textDefaults["prefer_source_font"] = false;
            textDefaults["font_file"] = "gbenor.shx";
            textDefaults["font_display"] = "GBENOR.SHX + GBCBIG.SHX";
            textDefaults["shx_font"] = "GBENOR.SHX";
            textDefaults["shx_bigfont"] = "GBCBIG.SHX";
            textDefaults["fallback_fonts"] = new object[0];
            textDefaults["style_prefix"] = "SLDTEXTSTYLE";
            dimDefaults["text_style"] = "SLDTEXTSTYLE0";
            dimDefaults["default_text_style"] = "SLDTEXTSTYLE0";
            post["text"] = textDefaults;
            post["dim"] = dimDefaults;

            var sb = new StringBuilder();
            sb.AppendLine("{");
            // layers -> {name: {color, linetype, lineweight(mm)}}
            // 国标 01-12 + 内/外框层：颜色、线型、线宽都要进入后处理，旧版本只有线宽。
            sb.AppendLine("  \"layers\": {");
            bool first = true;
            foreach (object raw in ToolsJson.Array(profile, "layers"))
            {
                string name = ToolsJson.Str(raw, "name");
                if (string.IsNullOrEmpty(name)) continue;
                if (!_polishLayerNames.Contains(name)) continue;
                int color = ToolsJson.Int(raw, "color", 7);
                if (color < 0 || color > 255) color = 7;
                int textColor = ToolsJson.Int(raw, "text_color", -1);
                if (textColor < 0) textColor = DefaultTextColorForLayer(name);
                if (textColor < 0 || textColor > 256) textColor = 256;
                string linetype = ToolsJson.Str(raw, "linetype", "Continuous");
                if (string.IsNullOrEmpty(linetype)) linetype = "Continuous";
                double mm = ToolsJson.Num(raw, "lineweight", 0.25);
                double textHeight = ParseLayerNumber(ToolsJson.Str(raw, "text_height", ""), 0.01, 500, 0);
                double textWidth = ParseLayerNumber(ToolsJson.Str(raw, "text_width", ""), 0.1, 10, 0);
                double textOblique = ParseLayerNumber(ToolsJson.Str(raw, "text_oblique", ""), -85, 85,
                    ObliqueInheritSentinel);
                if (!first) sb.AppendLine(",");
                sb.Append("    ");
                WriteJsonString(sb, name);
                sb.Append(": {\"color\": ").Append(color.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"text_color\": ").Append(textColor.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"text_font\": ");
                WriteJsonString(sb, TrimFont(ToolsJson.Str(raw, "text_font", "")));
                sb.Append(", \"text_bigfont\": ");
                WriteJsonString(sb, TrimFont(ToolsJson.Str(raw, "text_bigfont", "")));
                sb.Append(", \"text_height\": ").Append(textHeight.ToString("0.##", CultureInfo.InvariantCulture))
                  .Append(", \"text_width\": ").Append(textWidth.ToString("0.##", CultureInfo.InvariantCulture))
                  .Append(", \"text_oblique\": ").Append(textOblique.ToString("0.##", CultureInfo.InvariantCulture))
                  .Append(", \"linetype\": ");
                WriteJsonString(sb, linetype);
                sb.Append(", \"lineweight\": ").Append(mm.ToString("0.##", CultureInfo.InvariantCulture))
                  .Append("}");
                first = false;
            }
            sb.AppendLine();
            sb.AppendLine("  },");

            bool enabled = ParseBool(ToolsJson.Str(post, "enabled", "true"), true);
            sb.Append("  \"enabled\": ").Append(enabled ? "true" : "false").AppendLine(",");
            sb.Append("  \"regroup_layer0_geometry\": ")
                .Append(ParseBool(ToolsJson.Str(post, "regroup_layer0_geometry", "true"), true) ? "true" : "false").AppendLine(",");
            sb.Append("  \"entity_lineweight_bylayer\": ")
                .Append(ParseBool(ToolsJson.Str(post, "entity_lineweight_bylayer", "true"), true) ? "true" : "false").AppendLine(",");
            sb.Append("  \"normalize_dimension_text\": ")
                .Append(ParseBool(ToolsJson.Str(post, "normalize_dimension_text", "true"), true) ? "true" : "false").AppendLine(",");
            sb.Append("  \"hatch_color_bylayer\": ")
                .Append(ParseBool(ToolsJson.Str(post, "hatch_color_bylayer", "true"), true) ? "true" : "false").AppendLine(",");

            // keep_layer_lineweight array
            sb.Append("  \"keep_layer_lineweight\": [");
            object keepRaw;
            var keepList = new List<string>();
            if (post.TryGetValue("keep_layer_lineweight", out keepRaw))
            {
                object[] keepArray = ToolsJson.ParseAny(ToolsJson.Stringify(keepRaw)) as object[];
                if (keepArray != null)
                {
                    foreach (object item in keepArray)
                    {
                        string s = item as string;
                        if (!string.IsNullOrEmpty(s)) keepList.Add(s);
                    }
                }
            }
            if (keepList.Count == 0) { keepList.Add("图框层"); keepList.Add("Defpoints"); }
            for (int i = 0; i < keepList.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                WriteJsonString(sb, keepList[i]);
            }
            sb.AppendLine("],");

            AppendSubObject(sb, "text", post, new string[] { "font_kind", "prefer_source_font",
                "compensate_text_height",
                "fallback_fonts", "font_file", "font_display",
                "shx_font", "shx_bigfont", "style_prefix" }, true);
            AppendSubObject(sb, "dim", post, new string[] { "decimals", "zero_suppress", "color_mode",
                "text_color", "text_height", "fit_text_height", "decimal_separator", "linear_unit", "style_prefix", "text_style",
                "normalize_defaults", "default_dim_style", "default_text_style", "normalize_dim_styles",
                "sync_standard_text_style", "force_horizontal_dim_text", "freeze_note_dimensions" }, true);

            // SW 图纸比例以 numerator:denominator 传入，factor = denominator / numerator
            // （1:5 -> 5；2:1 -> 0.5），后处理据此同步 DIMSCALE/LTSCALE 与标注样式 dimscale。
            sb.Append("  \"drawing_scale\": {");
            if (scaleNumerator > 0 && scaleDenominator > 0)
            {
                double factor = scaleDenominator / scaleNumerator;
                sb.Append("\"numerator\": ").Append(scaleNumerator.ToString("0.######", CultureInfo.InvariantCulture))
                  .Append(", \"denominator\": ").Append(scaleDenominator.ToString("0.######", CultureInfo.InvariantCulture))
                  .Append(", \"factor\": ").Append(factor.ToString("0.######", CultureInfo.InvariantCulture));
            }
            sb.AppendLine("},");

            sb.Append("  \"template_styles\": ");
            object templateNode = GetValue(profile, "template_styles");
            if (templateNode == null)
            {
                sb.AppendLine("null");
            }
            else
            {
                WriteJsonValue(sb, templateNode, 1);
                sb.AppendLine();
            }
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static bool ParseBool(string text, bool fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        private static void AppendSubObject(StringBuilder sb, string name,
            Dictionary<string, object> parent, string[] keys, bool trailingComma)
        {
            // 对象键必须加引号，否则 active-polish.json 非法，Python json.load 直接失败。
            sb.Append("  \"").Append(name).Append("\": {");
            object node;
            var dict = new Dictionary<string, object>();
            if (parent.TryGetValue(name, out node))
                dict = node as Dictionary<string, object> ?? dict;
            bool first = true;
            foreach (string key in keys)
            {
                object value;
                if (!dict.TryGetValue(key, out value)) continue;
                if (!first) sb.Append(", ");
                sb.Append("\"").Append(key).Append("\": ");
                WriteJsonValue(sb, value, 0);
                first = false;
            }
            sb.AppendLine(trailingComma ? "}," : "}");
        }

        private static string PrettyJson(object value)
        {
            var sb = new StringBuilder();
            WriteJsonValue(sb, value, 0);
            sb.AppendLine();
            return sb.ToString();
        }

        private static void WriteJsonValue(StringBuilder sb, object value, int indent)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            if (value is string)
            {
                WriteJsonString(sb, (string)value);
                return;
            }
            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }
            if (value is int || value is long || value is short || value is byte ||
                value is double || value is float || value is decimal)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }

            var dict = value as Dictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.AppendLine("{");
                int index = 0;
                foreach (KeyValuePair<string, object> pair in dict)
                {
                    AppendIndent(sb, indent + 1);
                    WriteJsonString(sb, pair.Key);
                    sb.Append(": ");
                    WriteJsonValue(sb, pair.Value, indent + 1);
                    index++;
                    if (index < dict.Count) sb.Append(",");
                    sb.AppendLine();
                }
                AppendIndent(sb, indent);
                sb.Append("}");
                return;
            }

            var array = value as object[];
            if (array != null)
            {
                if (array.Length == 0)
                {
                    sb.Append("[]");
                    return;
                }
                sb.AppendLine("[");
                for (int i = 0; i < array.Length; i++)
                {
                    AppendIndent(sb, indent + 1);
                    WriteJsonValue(sb, array[i], indent + 1);
                    if (i < array.Length - 1) sb.Append(",");
                    sb.AppendLine();
                }
                AppendIndent(sb, indent);
                sb.Append("]");
                return;
            }

            WriteJsonString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void AppendIndent(StringBuilder sb, int indent)
        {
            for (int i = 0; i < indent; i++) sb.Append("  ");
        }

        private static void WriteJsonString(StringBuilder sb, string text)
        {
            if (text == null)
            {
                sb.Append("null");
                return;
            }
            sb.Append('"');
            foreach (char c in text)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
