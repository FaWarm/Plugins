using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>
    /// 离线冒烟：不连接 SolidWorks，验证尺寸布局算法、样式映射生成、字体映射合并。
    /// </summary>
    public static class CoreSmoke
    {
        public static int Main(string[] args)
        {
            string temp = Path.Combine(Path.GetTempPath(), "SwDrawingToolsSmoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var export = new ExportResult();
                if (!export.Summary.StartsWith("导出失败")) throw new Exception("Missing DWG");
                export.OutputPath = "sample.dwg";
                if (!export.Summary.StartsWith("部分成功")) throw new Exception("Incomplete polish");
                export.PolishComplete = true;
                if (!export.Summary.StartsWith("导出完成")) throw new Exception("Completed export");
                export.RecoveryFailed = true;
                if (!export.Summary.StartsWith("部分成功")) throw new Exception("Recovery failure");
                var defaults = DwgExportOptions.FromProfile(ToolsJson.Parse("{}"));
                if (!defaults.UseMapping || defaults.FontMode != 0 || defaults.LineStyles != 0)
                    throw new Exception("Export defaults");
                var config = ToolsJson.Parse("{'export':{'fonts':1,'use_mapping':false}}");
                var snapshot = DwgExportOptions.FromProfile(config);
                config.Clear();
                if (snapshot.UseMapping || snapshot.FontMode != 1) throw new Exception("Export snapshot");
                foreach (string bad in new[] { "[]", "{'fonts':'bad'}", "{'line_styles':-1}",
                    "{'dwg_version':'invalid'}", "{'use_mapping':'maybe'}" })
                {
                    try { DwgExportOptions.FromProfile(ToolsJson.Parse("{'export':" + bad + "}")); }
                    catch (InvalidDataException) { continue; }
                    throw new Exception("Invalid export accepted: " + bad);
                }
                TestLayout();
                TestLayoutSpace();
                TestMapping(temp);
                TestProfileEditor(temp);
                TestTemplateStyles(temp);
                TestFontMap(temp);
                TestCheckRules();
                var axis = new CheckRules.Axis(false, 5, 10, 0);
                Check(axis.Crosses(new CheckRules.Axis(true, 3, 0, 10)), "Interior crossing");
                Check(!axis.Crosses(new CheckRules.Axis(true, 0, 0, 10)), "Endpoint contact");
                Check(axis.TooClose(new CheckRules.Axis(false, 9, 4, 12), 5), "Spacing below limit");
                Check(!axis.TooClose(new CheckRules.Axis(false, 10, 4, 12), 5), "Gap at threshold");
                Check(!axis.TooClose(new CheckRules.Axis(false, 8, 12, 16), 5), "Disjoint span");
                TestPythonOutputEncoding(temp);
                Console.WriteLine("CoreSmoke OK");
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine(exc.ToString());
                return 1;
            }
            finally
            {
                if (Environment.GetEnvironmentVariable("SWSMOKE_KEEP") == "1")
                {
                    Console.WriteLine("Smoke temp kept: " + temp);
                }
                else
                {
                    try { Directory.Delete(temp, true); }
                    catch (Exception) { }
                }
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static bool Close(double a, double b)
        {
            return Math.Abs(a - b) < 0.01;
        }

        private static DimItem Add(List<DimItem> items, string name, string text, double x, double y)
        {
            var item = new DimItem();
            item.Name = name;
            item.Text = text;
            item.OldX = x;
            item.OldY = y;
            item.NewX = x;
            item.NewY = y;
            items.Add(item);
            return item;
        }

        private static void TestLayoutSpace()
        {
            var items = new List<DimItem>();
            var a = Add(items, "D1", "25", 50, 85);
            var b = Add(items, "D2", "25", 50, 85);
            var opts = new LayoutOptions();
            var outline = new double[] { 0, 0, 100, 80 };
            var space = new LayoutSpace { Bounds = new double[] { 5, 5, 95, 94 } };
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!b.Moved && b.Reason.Contains("留边"), "Full text box must stay on sheet");
            space.Bounds = null;
            space.Neighbors.Add(new double[] { 48, 90, 70, 94 });
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!b.Moved && b.Reason.Contains("相邻"), "Neighbor guard failed");
            space.Neighbors.Clear();
            b.Hidden = true;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!a.Moved && !b.Moved && b.Skipped, "Hidden dimension must not cause a collision");
            b.Hidden = false;
            opts.MaxMoveMm = 5;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!b.Moved && b.Skipped && b.NewY == 85, "Travel cap failed");
            opts.MaxMoveMm = 15;
            Check(!space.ReadPolylines(new double[] { 0, 0, 1 }), "Truncated polyline");
            Check(space.ReadPolylines(new double[] { 0,17,0,0,0,0,0,0,2,.1,.015,0,.4,.015,0,0,0,0 },
                new double[] { 1,0,0,0,1,0,0,0,1,0,.09,0,.2 }), "Line parse");
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(b.Moved && b.NewY > 94.75 && b.NewY <= 100, "Candidate crosses a line");
            items.Remove(b);
            a.OldY = 93;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!a.Moved, "Existing line conflicts require opt-in");
            opts.FixLineConflicts = true;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(a.Moved && a.NewY > 94.75, "Line avoidance failed");
            a.OldOffsetText = true;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!a.Moved && a.Skipped && a.NewY == 93, "Offset dimension was changed");
        }

        private static void TestLayout()
        {
            var items = new List<DimItem>();
            DimItem topKeep = Add(items, "D1", "25", 30, 85);
            DimItem topOverlap = Add(items, "D2", "25", 31, 85);
            DimItem topFar = Add(items, "D3", "70", 70, 85);
            DimItem bottom = Add(items, "D4", "60", 50, -5);
            DimItem left = Add(items, "D5", "40", -5, 40);
            DimItem radius = Add(items, "R1", "R6", 50, 85);

            var options = new LayoutOptions();
            options.GapMm = 4;
            options.TextHeightMm = 3.5;
            options.IncludeNonLinear = false;

            DimLayoutEngine.Plan(items, new double[] { 0, 0, 100, 80 }, options);

            int moved = 0;
            int skipped = 0;
            foreach (DimItem item in items)
            {
                if (item.Moved) moved++;
                if (item.Skipped) skipped++;
            }

            Check(moved == 1, "仅应移动真正重叠的 1 个尺寸，实际=" + moved.ToString(CultureInfo.InvariantCulture));
            Check(skipped == 1, "布局算法应跳过半径尺寸，实际=" + skipped.ToString(CultureInfo.InvariantCulture));
            Check(!topKeep.Moved && Close(topKeep.NewX, topKeep.OldX) && Close(topKeep.NewY, topKeep.OldY),
                "未重叠尺寸必须保持原位置。");
            Check(topOverlap.Moved && Close(topOverlap.NewX, topOverlap.OldX) && topOverlap.NewY > topOverlap.OldY,
                "重叠的上方尺寸应仅向外移动 Y，保留原 X。");
            Check(topOverlap.Requested && !topKeep.Requested, "Only proposed moves selected");
            topOverlap.Included = false;
            Check(!topOverlap.Requested, "Unchecked dimensions must not move");
            topOverlap.Included = true;
            Check(!topFar.Moved, "远处尺寸不应被重排。");
            Check(!bottom.Moved && !left.Moved, "未冲突的下方/左侧尺寸不应被重排。");
            Check(radius.Skipped && Close(radius.NewX, radius.OldX) && Close(radius.NewY, radius.OldY),
                "非线性尺寸应保持原位。");
        }

        private static string FindProfile()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "config", "dwg-style-profile.json"),
                ToolConfig.ProfilePath,
                Path.Combine(baseDir, "dwg-style-profile.json")
            };
            foreach (string path in candidates)
            {
                if (File.Exists(path))
                    return path;
            }
            return candidates[0];
        }

        private static bool HasDataLine(string text)
        {
            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("*"))
                    continue;
                string[] parts = trimmed.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                    return true;
            }
            return false;
        }

        private static void TestMapping(string temp)
        {
            string profilePath = FindProfile();
            Check(File.Exists(profilePath), "未找到样式配置文件：" + profilePath);

            object profile = DwgMappingBuilder.LoadProfile(profilePath);
            Check(ToolsJson.Array(profile, "layers").Length > 0, "样式配置缺少图层。");
            Check(ToolsJson.Array(profile, "entities").Length > 0, "样式配置缺少实体映射。");
            Check(ToolsJson.Array(profile, "fonts").Length > 0, "样式配置缺少字体映射。");

            string mapPath = Path.Combine(temp, "map.txt");
            string fontPath = Path.Combine(temp, "font.fragment.txt");
            DwgMappingBuilder.GenerateMapFile(profile, mapPath);
            DwgMappingBuilder.GenerateFontFragment(profile, fontPath);

            string map = File.ReadAllText(mapPath, Encoding.Default);
            Check(map.Contains("[Version]") && map.Contains("SW990001"), "映射文件缺少版本段。");
            Check(map.Contains("[Layers]") && map.Contains("[Entities]") && map.Contains("[Colors]"),
                "映射文件缺少必要段。");
            Check(map.Contains("05中心线层"), "映射文件缺少参考图层。");

            string font = File.ReadAllText(fontPath, Encoding.Default);
            Check(HasDataLine(font), "字体映射片段没有有效映射行。");
        }

        private static T FindRow<T>(IEnumerable<T> rows, Func<T, bool> predicate)
        {
            foreach (T row in rows)
            {
                if (predicate(row)) return row;
            }
            return default(T);
        }

        private static void TestProfileEditor(string temp)
        {
            string profilePath = FindProfile();
            object profile = DwgMappingBuilder.LoadProfile(profilePath);

            var layers = new ObservableCollection<LayerMapRow>();
            var fonts = new ObservableCollection<FontMapRow>();
            var entities = new ObservableCollection<EntityMapRow>();
            DwgProfileService.Read(profile, layers, fonts, entities);
            Check(layers.Count > 0 && fonts.Count > 0 && entities.Count > 0, "映射编辑器未读到配置行。");

            LayerMapRow center = FindRow(layers, r => r.Name == "05中心线层");
            Check(center != null, "配置中缺少 05中心线层。");
            center.ColorId = 5;
            center.LineWeightMm = 0.35;

            FontMapRow hz = FindRow(fonts, r => r.CadFont == "hztxt");
            Check(hz != null, "配置中缺少 hztxt 字体映射。");
            hz.WindowsFont = "SmokeFont";

            EntityMapRow dim = FindRow(entities, r => r.Entity == "尺寸");
            Check(dim != null, "配置中缺少尺寸实体映射。");
            dim.Layer = "11文本层";

            DwgProfileService.SetExportValue(profile, "output_font", "SimSun");
            DwgProfileService.SetPostValue(profile, "text", "font_kind", "shx");
            Check(string.IsNullOrEmpty(DwgProfileService.Validate(fonts, layers)), "字体宽度/图层线宽校验不应报错。");

            bool hasDefaultShx = false;
            foreach (string file in DwgProfileService.ShxFontFiles)
                if (string.Equals(file, "gbenor.shx", StringComparison.OrdinalIgnoreCase)) hasDefaultShx = true;
            Check(hasDefaultShx, "SHX 字形扫描结果缺少默认 gbenor.shx。");
            DwgProfileService.Write(profile, layers, fonts, entities);

            string activeDir = Path.Combine(temp, "active-config");
            string activeProfile = Path.Combine(activeDir, "dwg-style-profile.json");
            DwgProfileService.ApplyResult applied = DwgProfileService.Apply(
                profile, activeProfile, activeDir, Path.Combine(temp, "active-workspace"));

            Check(File.Exists(applied.ProfilePath), "立即生效未写入活动配置。");
            Check(File.Exists(applied.MapPath) && File.Exists(applied.FontFragmentPath),
                "立即生效未重新生成活动映射/字体片段。");
            Check(File.Exists(applied.LineWeightsPath),
                "立即生效未重新生成活动线宽配置。");
            Check(File.Exists(applied.PolishPath),
                "立即生效未重新生成活动样式后处理配置。");
            string activePolish = File.ReadAllText(applied.PolishPath, Encoding.UTF8);
            Check(activePolish.Contains("regroup_layer0_geometry") &&
                  activePolish.Contains("zero_suppress") && activePolish.Contains("font_file"),
                  "活动样式后处理配置缺少字体/标注/归层设置。");
            Check(activePolish.Contains("\"font_kind\": \"shx\"") &&
                  activePolish.Contains("\"shx_font\": \"gbenor.shx\"") &&
                  activePolish.Contains("\"shx_bigfont\": \"gbcbig.shx\""),
                  "活动样式后处理配置缺少 SHX 字形/大字体设置；实际：" + activePolish);
            Check(activePolish.Contains("\"prefer_source_font\": true") &&
                  activePolish.Contains("\"fallback_fonts\"") &&
                  activePolish.Contains("hyswlongfangsong.ttf") &&
                  activePolish.Contains("simfang.ttf"),
                  "活动样式后处理配置缺少 SolidWorks 字体优先/长仿宋回退设置；实际：" + activePolish);
            Check(activePolish.Contains("\"color\": 246") &&
                  activePolish.Contains("\"linetype\": \"PHANTOM\"") &&
                  activePolish.Contains("\"lineweight\": 1") &&
                  activePolish.Contains("\"内框层\"") && activePolish.Contains("\"外框层\""),
                  "活动样式后处理配置缺少国标图层颜色/线型/线宽和内/外框层；实际：" + activePolish);
            Check(activePolish.Contains("\"text_color\": 2"),
                  "标注文本颜色未设为黄色（ACI 2）；实际：" + activePolish);
            // 回归：text/dim 对象键必须有引号，否则 Python json.load 失败、后处理整条链路被跳过。
            var parsedPolish = ToolsJson.ParseAny(activePolish) as Dictionary<string, object>;
            Check(parsedPolish != null && parsedPolish.ContainsKey("text") && parsedPolish.ContainsKey("dim"),
                  "活动样式后处理配置不是合法 JSON（text/dim 键缺少引号）；实际：" + activePolish);
            Check(parsedPolish.ContainsKey("normalize_dimension_text") &&
                  parsedPolish.ContainsKey("hatch_color_bylayer"),
                  "活动样式后处理配置缺少数值去尾0/剖面线ByLayer开关；实际：" + activePolish);
            // 回归：EnsurePolishSpec 必须每次按当前配置重写，不能沿用旧缓存。
            string specPath = DwgProfileService.EnsurePolishSpec(profile, activeProfile);
            string specText = File.ReadAllText(specPath, Encoding.UTF8);
            Check(specText.Contains("\"font_kind\": \"shx\"") && specText.Contains("\"shx_font\": \"gbenor.shx\""),
                  "EnsurePolishSpec 未刷新为当前配置。");

            string activeJson = File.ReadAllText(applied.ProfilePath, Encoding.UTF8);
            Check(activeJson.Contains("\"color\": 5"), "活动配置未保存新颜色。");
            Check(activeJson.Contains("SmokeFont"), "活动配置未保存新字体。");
            Check(activeJson.Contains("\"output_font\": \"SimSun\""), "活动配置未保存输出字体。");
            Check(activeJson.Contains("\"lineweight\": 0.35"), "活动配置未保存新线宽。");
            string activeLineWeights = File.ReadAllText(applied.LineWeightsPath, Encoding.UTF8);
            Check(activeLineWeights.Contains("\"05中心线层\": 0.35"), "活动线宽文件未使用新线宽。");

            string activeMap = File.ReadAllText(applied.MapPath, Encoding.Default);
            Check(activeMap.Contains("05中心线层 = 5, 7"), "活动映射文件未使用新颜色；实际内容：" + activeMap);
            string activeFont = File.ReadAllText(applied.FontFragmentPath, Encoding.Default);
            Check(activeFont.Contains("hztxt SmokeFont"), "活动字体片段未使用新字体。");

            Dictionary<string, string> entityLayers = DwgProfileService.EntityLayers(profile);
            string dimLayer;
            Check(entityLayers.TryGetValue("尺寸", out dimLayer) && dimLayer == "11文本层",
                "实体图层映射未写回配置。");
        }

        private static void TestTemplateStyles(string temp)
        {
            object profile = DwgMappingBuilder.LoadProfile(FindProfile());
            var textRows = new ObservableCollection<TextStyleRow>();
            var dimRows = new ObservableCollection<DimStyleRow>();
            var leaderRows = new ObservableCollection<LeaderStyleRow>();
            var tableRows = new ObservableCollection<TableStyleRow>();
            DwgProfileService.ReadTemplateStyles(profile, textRows, dimRows, leaderRows, tableRows);
            Check(textRows.Count >= 12 && dimRows.Count >= 17 && leaderRows.Count >= 2 && tableRows.Count >= 1,
                "模板样式读取不完整：文字 " + textRows.Count + " 标注 " + dimRows.Count +
                " 引线 " + leaderRows.Count + " 表格 " + tableRows.Count);

            DimStyleRow line = FindRow(dimRows, r => r.Name == "线性标注");
            Check(line != null && line.DimTxtText == "4" && line.DimTxSty == "Standard",
                "模板标注样式‘线性标注’参数未正确解析。");
            line.DimTxtText = "4.5";
            LeaderStyleRow leader = FindRow(leaderRows, r => r.Name == "Standard");
            Check(leader != null && leader.CharHeightText == "4" && leader.DoglegText == "8",
                "模板引线样式 Standard 参数未正确解析。");
            leader.DoglegText = "6";
            TableStyleRow table = tableRows[0];
            Check(table.Name == "Standard" && table.HorizontalMarginText == "1.5" && table.VerticalMarginText == "1.5",
                "模板表格样式边距参数未正确解析：水平=" + table.HorizontalMarginText + " 垂直=" + table.VerticalMarginText);
            table.HorizontalMarginText = "2";

            DwgProfileService.WriteTemplateStyles(profile, textRows, dimRows, leaderRows, tableRows);
            string dir = Path.Combine(temp, "template-styles");
            Directory.CreateDirectory(dir);
            string profilePath = Path.Combine(dir, "dwg-style-profile.json");
            DwgProfileService.Apply(profile, profilePath, dir, Path.Combine(dir, "workspace"));

            string polishPath = DwgProfileService.EnsurePolishSpec(profile, profilePath, 1, 5);
            string polishText = File.ReadAllText(polishPath, Encoding.UTF8);
            var parsed = ToolsJson.ParseAny(polishText) as Dictionary<string, object>;
            Check(parsed != null && parsed.ContainsKey("template_styles") && parsed.ContainsKey("drawing_scale"),
                "活动后处理配置缺少 template_styles 或 drawing_scale。");
            Check(polishText.Contains("\"numerator\": 1") && polishText.Contains("\"denominator\": 5") &&
                  polishText.Contains("\"factor\": 5"), "活动后处理配置未写入 SW 图纸比例 1:5 → 系数 5。");

            object reloaded = DwgMappingBuilder.LoadProfile(profilePath);
            var text2 = new ObservableCollection<TextStyleRow>();
            var dim2 = new ObservableCollection<DimStyleRow>();
            var leader2 = new ObservableCollection<LeaderStyleRow>();
            var table2 = new ObservableCollection<TableStyleRow>();
            DwgProfileService.ReadTemplateStyles(reloaded, text2, dim2, leader2, table2);
            Check(FindRow(dim2, r => r.Name == "线性标注").DimTxtText == "4.5", "标注样式编辑未写回配置。");
            Check(FindRow(leader2, r => r.Name == "Standard").DoglegText == "6", "引线样式编辑未写回配置。");
            Check(table2[0].HorizontalMarginText == "2" && table2[0].VerticalMarginText == "1.5",
                "表格样式边距编辑未写回配置。");
        }

        private static void TestFontMap(string temp)
        {
            string target = Path.Combine(temp, "drawfontmap.txt");
            string fragment = Path.Combine(temp, "drawfontmap.fragment.txt");
            string backup = Path.Combine(temp, "drawfontmap.backup.txt");
            string cadFont = "SMOKEFONT" + Guid.NewGuid().ToString("N").Substring(0, 6);

            File.WriteAllText(target, "EXISTINGFONTSMOKE SimSun 1.0" + Environment.NewLine, Encoding.Default);
            File.WriteAllText(fragment,
                "* Added by SwDrawingToolsAddin smoke test" + Environment.NewLine +
                cadFont + " SimSun 1" + Environment.NewLine,
                Encoding.Default);

            string first = FontMapInstaller.Apply(fragment, target, backup);
            Check(File.Exists(backup), "字体映射安装未生成备份。");
            string after = File.ReadAllText(target, Encoding.Default);
            Check(after.Contains(cadFont + " SimSun"), "字体映射未追加到目标文件。");

            string second = FontMapInstaller.Apply(fragment, target, backup);
            Check(second.Contains("无需修改"), "字体映射安装应保持幂等；实际结果：" + second);
        }

        private static void TestCheckRules()
        {
            double[] outline = { 0, 0, 100, 80 };
            DimItem a = Add(new List<DimItem>(), "D1", "50", 50, 85);
            a.WidthM = DimLayoutEngine.EstimateWidth("50", 3.5);
            a.Side = CheckRules.Side(a, outline);
            DimItem b = Add(new List<DimItem>(), "D2", "50", 51, 85);
            b.WidthM = DimLayoutEngine.EstimateWidth("50", 3.5);
            b.Side = CheckRules.Side(b, outline);
            Check(CheckRules.IsOverlap(a, b, 3.5, 0.8), "几乎重合尺寸应判定为 D01 重叠。");
            Check(CheckRules.IsDuplicate(a, b, 2.0), "文字相同且位置接近应判定为 C01 重复。");

            DimItem c = Add(new List<DimItem>(), "D3", "50", 10, -5);
            c.WidthM = DimLayoutEngine.EstimateWidth("50", 3.5);
            c.Side = CheckRules.Side(c, outline);
            Check(!CheckRules.IsOverlap(a, c, 3.5, 0.8), "远处尺寸不应判定为重叠。");
            Check(!CheckRules.IsDuplicate(a, c, 2.0), "远处同文字尺寸不应判定为重复。");

            Check(CheckRules.UnitIssue("50 mm") != null, "显式长度单位应判定为 A05 问题。");
            Check(CheckRules.UnitIssue("(20)") == null, "(20) 属参考尺寸 C05，不应判定为单位问题。");
        }

        private static void TestPythonOutputEncoding(string temp)
        {
            var psi = DwgExportService.CreatePythonProcess("python", "-c \"print('样式后处理完成')\"");
            Check(psi.StandardOutputEncoding != null && psi.StandardOutputEncoding.WebName == "utf-8",
                "Python 子进程 stdout 必须按 UTF-8 解码。");
            Check(psi.StandardErrorEncoding != null && psi.StandardErrorEncoding.WebName == "utf-8",
                "Python 子进程 stderr 必须按 UTF-8 解码。");
            Check(psi.EnvironmentVariables["PYTHONIOENCODING"] == "utf-8" &&
                  psi.EnvironmentVariables["PYTHONUTF8"] == "1",
                "Python 子进程必须强制 UTF-8 输出。");

            try
            {
                // 端到端：真正启动 Python，验证中文不被解码成“鏍峰紡…”。
                using (var process = System.Diagnostics.Process.Start(psi))
                {
                    if (process == null) return;
                    string stdout = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(10000);
                    Check(stdout.Contains("样式后处理完成"),
                        "Python 中文输出应按 UTF-8 解码；实际：" + stdout);
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // 未安装 Python 时跳过端到端部分，编码契约断言仍然生效。
            }
        }
    }
}
