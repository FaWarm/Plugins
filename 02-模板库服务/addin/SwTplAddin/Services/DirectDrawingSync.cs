using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SwTplAddin
{
    /// <summary>M3 图纸差异纯函数：与 tpl_lib/drawing_sync.py 同语义。</summary>
    public static class DirectDrawingSync
    {
        private static readonly Regex NameFromCode =
            new Regex(@"[（(]([^（）()]+)[）)]\s*$", RegexOptions.Compiled);
        private static readonly Regex BadDrawingNo =
            new Regex(@"[<>:""/\\|?*\x00-\x1f]", RegexOptions.Compiled);
        // 图纸视图上下文会把零件尺寸名污染成
        //   "D1@草图1@RP-11-6(15导轨)-1@工程图视图1"
        // 而图纸标注侧记录的是干净名 "D1@草图1"。
        // 若不归一，干净的尺寸会被误判为“孤儿”而从图纸删除。
        private static readonly Regex ViewQualifiedSuffix =
            new Regex(@"@[^@]*@工程图视图[^@]*$", RegexOptions.Compiled);
        private static readonly Regex PartQualifiedSuffix =
            new Regex(@"@[^@]+\.(SLDPRT|Part|SLDDRW)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>把带视图/零件上下文限定的尺寸名归一为 "D1@草图1" 形式。</summary>
        public static string CanonicalName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return name;
            string text = name.Trim();
            string before;
            do
            {
                before = text;
                text = ViewQualifiedSuffix.Replace(text, "");
                text = PartQualifiedSuffix.Replace(text, "");
            } while (!string.Equals(before, text, StringComparison.Ordinal));
            return text;
        }

        public static string DisplayName(string code, string name)
        {
            foreach (string text in new string[] { name, code })
            {
                if (string.IsNullOrEmpty(text))
                    continue;
                Match match = NameFromCode.Match(text);
                if (match.Success)
                    return match.Groups[1].Value.Trim();
            }
            return (name ?? code ?? "").Trim();
        }

        public static string WeightText(object massKg)
        {
            if (massKg == null)
                return null;
            try
            {
                double value = Convert.ToDouble(massKg, CultureInfo.InvariantCulture);
                return value.ToString("F3", CultureInfo.InvariantCulture);
            }
            catch (Exception) { return null; }
        }

        public static string SafeDrawingNo(string value)
        {
            string text = (value ?? "").Trim().Trim('.', ' ');
            if (text.Length == 0)
                throw new TplUserException("图号不能为空", "入参校验",
                    "请在“图号”输入框中填写新图号后再执行另存。");
            if (BadDrawingNo.IsMatch(text) || text.Length > 80)
                throw new TplUserException("图号含非法字符或超过 80 字符", "入参校验",
                    "图号不能包含 \\ / : * ? \" < > | 等字符，且长度不超过 80。");
            return text;
        }

        private static IEnumerable<object> Items(object profile, string key)
        {
            var dict = DirectJson.AsDict(profile);
            object section = DirectJson.Get(profile, key);
            var sectionDict = DirectJson.AsDict(section);
            if (sectionDict != null)
                section = DirectJson.Get(sectionDict, "items");
            return DirectJson.AsList(section);
        }

        private static Dictionary<string, Dictionary<string, object>> DimensionItems(object profile)
        {
            var result = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (object raw in Items(profile, "dimensions"))
            {
                var item = DirectJson.AsDict(raw);
                if (item == null)
                    continue;
                string name = CanonicalName(DirectJson.Str(item, "name"));
                if (!string.IsNullOrEmpty(name))
                    result[name] = item;
            }
            return result;
        }

        private static HashSet<string> FeatureNames(object profile)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (object raw in Items(profile, "features"))
            {
                var item = DirectJson.AsDict(raw);
                if (item != null)
                {
                    string name = DirectJson.Str(item, "name");
                    if (!string.IsNullOrEmpty(name))
                        result.Add(name);
                }
            }
            return result;
        }

        private static List<string> SortedKeys(Dictionary<string, Dictionary<string, object>> dict)
        {
            var list = new List<string>(dict.Keys);
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        public static Dictionary<string, object> ComputeDiff(
            object baseline, Dictionary<string, object> current, Dictionary<string, object> drawing,
            string templateCode, string templateName, string drawingNo)
        {
            // profile.json 基线缺失时，所有 curDims 会在下方被误判为“新增”、
            // 所有 curFeatures 被误判为“新特征”，进而触发整张图纸的尺寸补插，
            // 把重复标注叠加到已人工标注好的图纸上（布局错乱）。
            // 没有基线就没有可比对的“变化”，一律为空。
            bool hasBaseline = baseline != null;
            var baseDims = DimensionItems(baseline);
            var curDims = DimensionItems(current);
            var baseFeatures = FeatureNames(baseline);
            var curFeatures = FeatureNames(current);

            var added = new List<string>();
            var removed = new List<string>();
            var changed = new List<Dictionary<string, object>>();
            if (hasBaseline)
            {
                foreach (string key in SortedKeys(curDims))
                    if (!baseDims.ContainsKey(key)) added.Add(key);
                foreach (string key in SortedKeys(baseDims))
                    if (!curDims.ContainsKey(key)) removed.Add(key);
                foreach (string key in SortedKeys(curDims))
                {
                    if (!baseDims.ContainsKey(key))
                        continue;
                    double before = DirectJson.Num(baseDims[key], "value");
                    double after = DirectJson.Num(curDims[key], "value");
                    if (Math.Abs(before - after) > 1e-6)
                    {
                        changed.Add(DirectJson.Dict("name", key,
                            "feature", DirectJson.Get(curDims[key], "feature"),
                            "before", DirectJson.Get(baseDims[key], "value"),
                            "after", DirectJson.Get(curDims[key], "value"),
                            "unit", DirectJson.Str(curDims[key], "unit") ?? "mm"));
                    }
                }
            }

            var annotated = new Dictionary<string, object>();
            var annotatedViews = new HashSet<string>(StringComparer.Ordinal);
            int drawingDimTotal = 0;
            int drawingDimMapped = 0;
            foreach (object raw in DirectJson.AsList(DirectJson.Get(drawing, "dimensions")))
            {
                var dim = DirectJson.AsDict(raw);
                if (dim == null)
                    continue;
                drawingDimTotal++;
                string modelDim = CanonicalName(DirectJson.Str(dim, "model_dim"));
                if (string.IsNullOrEmpty(modelDim))
                    continue;
                drawingDimMapped++;
                List<object> list;
                if (!annotated.ContainsKey(modelDim))
                {
                    list = new List<object>();
                    annotated[modelDim] = list.ToArray();
                }
                else
                {
                    list = new List<object>(DirectJson.AsList(annotated[modelDim]));
                }
                list.Add(DirectJson.Dict("view", DirectJson.Get(dim, "view"),
                    "annotation", DirectJson.Get(dim, "annotation")));
                annotated[modelDim] = list.ToArray();
                string view = DirectJson.Str(dim, "view");
                if (!string.IsNullOrEmpty(view))
                    annotatedViews.Add(view);
            }

            var missing = new List<string>();
            foreach (string key in SortedKeys(curDims))
                if (!annotated.ContainsKey(key)) missing.Add(key);
            var orphan = new List<string>();
            foreach (string key in new List<string>(annotated.Keys))
                if (!curDims.ContainsKey(key)) orphan.Add(key);
            orphan.Sort(StringComparer.Ordinal);

            var newFeatures = new List<string>();
            var goneFeatures = new List<string>();
            if (hasBaseline)
            {
                foreach (string name in curFeatures)
                    if (!baseFeatures.Contains(name) && !string.IsNullOrEmpty(name)) newFeatures.Add(name);
                foreach (string name in baseFeatures)
                    if (!curFeatures.Contains(name) && !string.IsNullOrEmpty(name)) goneFeatures.Add(name);
                newFeatures.Sort(StringComparer.Ordinal);
                goneFeatures.Sort(StringComparer.Ordinal);
            }

            var changedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in changed)
                changedNames.Add(DirectJson.Str(item, "name"));
            var insert = new List<string>();
            // 图纸已有标注，但没有任何一条能映射回零件模型尺寸：
            // 说明这是一张人工标注/参考尺寸图纸（如 RD1@工程图视图、D1@草图20@图纸）。
            // 这类标注不随模型尺寸 ID 绑定，改 D1 后由 SolidWorks 参考尺寸自动更新；
            // 若按“全部 missing”补插，会把 24 个模型尺寸重复贴到图纸上，破坏原有布局。
            // 供判断的 drawing 侧数据：dimensions 总数与其中 model_dim 非空的数量。
            bool standaloneDrawing = drawingDimTotal > 0 && drawingDimMapped == 0;
            foreach (string key in missing)
            {
                if (standaloneDrawing)
                    break;
                // 零件快照在图纸上下文里可能带回视图标注名（含 @工程图视图N 后缀）。
                // 这类名字在零件中找不到 display dimension，标记出图会触发
                // RPC_E_SERVERFAULT，随后继续 rebuild/save 会导致 SW 进程崩溃。
                if (key.IndexOf("@工程图视图", StringComparison.Ordinal) >= 0)
                    continue;
                if (added.Contains(key) || changedNames.Contains(key) ||
                    newFeatures.Contains(DirectJson.Str(curDims[key], "feature")))
                    insert.Add(key);
            }

            var proposed = new Dictionary<string, object>();
            proposed["名称"] = DisplayName(templateCode, templateName);
            string weight = WeightText(DirectJson.Get(
                DirectJson.AsDict(DirectJson.Get(current, "mass_properties")), "mass_kg"));
            if (!string.IsNullOrEmpty(weight))
                proposed["重量"] = weight;
            if (!string.IsNullOrEmpty(drawingNo))
                proposed["图号"] = drawingNo;

            var currentFields = new Dictionary<string, object>();
            foreach (object raw in DirectJson.AsList(DirectJson.Get(drawing, "custom_properties")))
            {
                var item = DirectJson.AsDict(raw);
                if (item != null)
                    currentFields[DirectJson.Str(item, "name")] = DirectJson.Get(item, "value");
            }
            var info = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> pair in proposed)
            {
                if (pair.Value == null || string.IsNullOrEmpty(Convert.ToString(pair.Value, CultureInfo.InvariantCulture)))
                    continue;
                object before;
                currentFields.TryGetValue(pair.Key, out before);
                info[pair.Key] = DirectJson.Dict("before", before, "after", pair.Value);
            }

            return DirectJson.Dict(
                "part_changes", DirectJson.Dict("added", added.ToArray(), "removed", removed.ToArray(),
                    "changed", changed.ToArray(), "new_features", newFeatures.ToArray(),
                    "gone_features", goneFeatures.ToArray()),
                "drawing", DirectJson.Dict("annotated", annotated, "missing", missing.ToArray(),
                    "orphan", orphan.ToArray(), "annotated_views", new List<string>(annotatedViews).ToArray(),
                    "dim_total", drawingDimTotal, "dim_mapped", drawingDimMapped,
                    "standalone", standaloneDrawing),
                "planned", DirectJson.Dict("delete", orphan.ToArray(), "insert", insert.ToArray(),
                    "sync_fields", info),
                "current", DirectJson.Dict("dimensions", curDims.Count, "features", curFeatures.Count,
                    "mass_kg", DirectJson.Get(DirectJson.AsDict(DirectJson.Get(current, "mass_properties")), "mass_kg"),
                    "material", DirectJson.Get(current, "material")),
                "baseline", DirectJson.Dict("dimensions", baseDims.Count, "features", baseFeatures.Count));
        }

        public static Dictionary<string, object> KeepInserted(List<object> added, HashSet<string> planned)
        {
            var keep = new List<object>();
            var drop = new List<object>();
            foreach (object raw in added)
            {
                var item = DirectJson.AsDict(raw);
                if (item == null)
                    continue;
                if (planned.Contains(DirectJson.Str(item, "model_dim")))
                    keep.Add(item);
                else
                    drop.Add(item);
            }
            return DirectJson.Dict("keep", keep.ToArray(), "drop", drop.ToArray());
        }

        public static Dictionary<string, object> SyncSummary(Dictionary<string, object> diff,
                                                              Dictionary<string, object> actions)
        {
            return DirectJson.Dict("part_changes", DirectJson.Get(diff, "part_changes"),
                "drawing", DirectJson.Get(diff, "drawing"),
                "planned", DirectJson.Get(diff, "planned"),
                "actions", actions ?? new Dictionary<string, object>());
        }
    }
}
