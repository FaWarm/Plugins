using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Objects;
using ACadSharp.Tables;
using ACadSharp.Types.Units;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 去 Python 化 DWG 后处理：用 ACadSharp 在进程内完成原 polish_dwg.py 的核心修复。
    /// 保留原 spec.json 契约，输出仍为 AC1032 DWG。
    /// </summary>
    public static class AcadSharpDwgProcessor
    {
        public sealed class Result
        {
            public bool Ok;
            public string Message;
            public string Stats;
        }

        private static readonly Dictionary<double, LineWeightType> WeightByMm =
            new Dictionary<double, LineWeightType>
            {
                {0.00, LineWeightType.W0}, {0.05, LineWeightType.W5}, {0.09, LineWeightType.W9},
                {0.13, LineWeightType.W13}, {0.15, LineWeightType.W15}, {0.18, LineWeightType.W18},
                {0.20, LineWeightType.W20}, {0.25, LineWeightType.W25}, {0.30, LineWeightType.W30},
                {0.35, LineWeightType.W35}, {0.40, LineWeightType.W40}, {0.50, LineWeightType.W50},
                {0.53, LineWeightType.W53}, {0.60, LineWeightType.W60}, {0.70, LineWeightType.W70},
                {0.80, LineWeightType.W80}, {0.90, LineWeightType.W90}, {1.00, LineWeightType.W100},
                {1.06, LineWeightType.W106}, {1.20, LineWeightType.W120}, {1.40, LineWeightType.W140},
                {1.58, LineWeightType.W158}, {2.00, LineWeightType.W200}, {2.11, LineWeightType.W211}
            };

        private static Dictionary<string, object> AsDict(object value)
        {
            return value as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        private static string Str(object value, string key, string fallback)
        {
            return ToolsJson.Str(value, key, fallback);
        }

        private static int Int(object value, string key, int fallback)
        {
            return ToolsJson.Int(value, key, fallback);
        }

        private static double Num(object value, string key, double fallback)
        {
            return ToolsJson.Num(value, key, fallback);
        }

        private static bool Bool(object value, string key, bool fallback)
        {
            string s = Str(value, key, null);
            if (string.IsNullOrEmpty(s)) return fallback;
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        // NotificationEventArgs.ToString() 只返回类型名；反射取 Message/Frequency 等可读文本。
        private static string NoteText(object e)
        {
            if (e == null) return "";
            try
            {
                System.Reflection.PropertyInfo p = e.GetType().GetProperty("Message");
                if (p != null)
                {
                    string msg = p.GetValue(e, null) as string;
                    if (!string.IsNullOrEmpty(msg))
                    {
                        msg = msg.Replace(';', ' ');
                        // ACadSharp 对 DWG 中未知非图形对象（如 SUN 阴影）的读取是提示而非错误；
                        // 原英文文案含 "read as an Unknown..."，容易被误读为导出报错，统一改为中性中文提示。
                        if (msg.IndexOf("UnknownNonGraphicalObject", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            msg.IndexOf("Unlisted object", StringComparison.OrdinalIgnoreCase) >= 0)
                            return "读取提示：忽略未知非图形对象（不影响导出）";
                        return msg;
                    }
                }
            }
            catch (Exception) { }
            return e.GetType().Name;
        }

        private static Color IndexColor(int index)
        {
            int v = index < 0 ? 0 : (index > 255 ? 7 : index);
            return new Color((short)v);
        }

        // 备份轮转：只保留最近 N 份，避免每次后处理都在输出目录累积 .bak。
        private const int MaxBackups = 5;

        /// <summary>
        /// 把原 DWG 备份到 workspace/backup（不是用户输出目录），并按修改时间轮转，
        /// 只保留最近 MaxBackups 份。返回备份路径；失败时抛异常以阻止后续覆盖原文件。
        /// </summary>
        private static string BackupWithRotation(string targetPath)
        {
            ToolConfig.EnsureDirectories();
            string dir = Path.Combine(ToolConfig.WorkspaceDir, "backup");
            Directory.CreateDirectory(dir);
            string prefix = Path.GetFileName(targetPath) + ".";
            string backup = Path.Combine(dir, prefix + Guid.NewGuid().ToString("N") + ".bak");
            File.Copy(targetPath, backup, false);

            try
            {
                var files = new List<FileInfo>();
                foreach (string file in Directory.GetFiles(dir, "*.bak"))
                {
                    if (!Path.GetFileName(file).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        continue;
                    files.Add(new FileInfo(file));
                }
                files.Sort(delegate(FileInfo a, FileInfo b)
                {
                    int byTime = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                    return byTime != 0 ? byTime : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
                for (int i = 0; i < files.Count - MaxBackups; i++)
                {
                    try { files[i].Delete(); }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return backup;
        }

        private static LineWeightType WeightFromMm(double mm)
        {
            if (mm <= 0) return LineWeightType.Default;
            double best = 0.25;
            foreach (KeyValuePair<double, LineWeightType> kv in WeightByMm)
                if (Math.Abs(kv.Key - mm) < Math.Abs(best - mm)) best = kv.Key;
            LineWeightType result;
            return WeightByMm.TryGetValue(best, out result) ? result : LineWeightType.W25;
        }

        internal static double WeightToMm(LineWeightType weight)
        {
            foreach (KeyValuePair<double, LineWeightType> kv in WeightByMm)
                if (kv.Value == weight) return kv.Key;
            if (weight == LineWeightType.ByLayer || weight == LineWeightType.ByBlock ||
                weight == LineWeightType.Default || weight == LineWeightType.ByDIPs)
                return -1;
            return 0;
        }

        private static LineWeightType WeightFromCode(int code)
        {
            if (code == -3) return LineWeightType.ByLayer;
            if (code == -2) return LineWeightType.ByBlock;
            if (code == -1) return LineWeightType.Default;
            if (code <= 0) return LineWeightType.Default;
            return WeightFromMm(code / 100.0);
        }

        private static ZeroHandling ZeroFromInt(int value)
        {
            if (value >= 0 && value <= 15) return (ZeroHandling)value;
            return ZeroHandling.SuppressDecimalTrailingZeroes;
        }

        private static void ApplyLayerSpec(CadDocument doc, object spec, StringBuilder stats)
        {
            object layersNode;
            if (!AsDict(spec).TryGetValue("layers", out layersNode)) return;
            Dictionary<string, object> layers = AsDict(layersNode);
            int changed = 0;
            foreach (KeyValuePair<string, object> kv in layers)
            {
                Layer layer = null;
                try { layer = doc.Layers[kv.Key]; }
                catch (Exception) { continue; }
                if (layer == null) continue;
                int color = Int(kv.Value, "color", -1);
                if (color >= 0 && color <= 255) layer.Color = IndexColor(color);
                string linetype = Str(kv.Value, "linetype", null);
                if (!string.IsNullOrEmpty(linetype))
                {
                    try { layer.LineType = doc.LineTypes[linetype]; }
                    catch (Exception) { }
                }
                double lw = Num(kv.Value, "lineweight", -1);
                if (lw >= 0) layer.LineWeight = WeightFromMm(lw);
                changed++;
            }
            stats.Append("layers=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // GB/T 14665-2012 标准层名（与 polish_dwg.py 常量一致）。
        private const string LayerCoarse = "01粗实线层";
        private const string LayerFine = "02细实线层";
        private const string LayerHidden = "04细虚线层";
        private const string LayerCenter = "05中心线层";
        private const string LayerDim = "08标注层";
        private const string LayerLeader = "09参考引线层";
        private const string LayerHatch = "10剖面线层";
        private const string LayerText = "11文本层";
        private const string LayerFrame = "图框层";
        private const string LayerInnerFrame = "内框层";
        private const string LayerOuterFrame = "外框层";

        // 遗留非标层 -> 标准层（与 polish_dwg.py LEGACY_LAYER_MAP 一致）。
        private static readonly Dictionary<string, string> LegacyLayers =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                {"粗实线层", LayerCoarse}, {"细实线层", LayerFine},
                {"中心线层", LayerCenter}, {"虚线层", LayerHidden},
                {"03虚线层", LayerHidden}, {"剖面线层", LayerHatch},
                {"文本层", LayerText}, {"标注层", LayerDim},
                {"双点划线层", "07细双点画线层"}
            };

        // 线型 -> 标准层（隐藏线/中心线随实体线型归层）。
        private static readonly Dictionary<string, string> LineTypeLayers =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                {"DASHED", LayerHidden}, {"HIDDEN", LayerHidden},
                {"CENTER", LayerCenter}, {"CENTER2", LayerCenter}, {"CENTERX2", LayerCenter}
            };

        // 保证图层存在；缺失时按标准层默认颜色/线型补建（与 polish_dwg.py ensure_layer 一致）。
        private static Layer EnsureLayer(CadDocument doc, string name)
        {
            Layer layer;
            if (doc.Layers.TryGetValue(name, out layer) && layer != null) return layer;
            layer = new Layer(name);
            LineType lt;
            if (doc.LineTypes.TryGetValue("Continuous", out lt) && lt != null) layer.LineType = lt;
            doc.Layers.Add(layer);
            return layer;
        }

        private static string LayerName(Entity entity)
        {
            return entity.Layer == null ? "" : (entity.Layer.Name ?? "");
        }

        // 反射读取线端点：避免不同 ACadSharp 版本 Vector3/Point 类型名差异。
        private static object Prop(object target, string name)
        {
            if (target == null) return null;
            try
            {
                PropertyInfo pi = target.GetType().GetProperty(name);
                return pi == null ? null : pi.GetValue(target, null);
            }
            catch (Exception) { return null; }
        }

        private static double Coord(object point, string name)
        {
            object v = Prop(point, name);
            if (v == null) return 0;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return 0; }
        }

        private sealed class FrameLine
        {
            public Line Entity;
            public bool Horizontal;
            public double Level; // 水平线=Y，竖直线=X
            public double Span;
        }

        private static bool NearLevel(double value, List<double> levels, double tol)
        {
            foreach (double lv in levels) if (Math.Abs(value - lv) <= tol) return true;
            return false;
        }

        // 把图框层里的“幅面边界线”归外框层、“内框线”归内框层，标题栏/信息栏/残留线保留图框层。
        // 判据：图框层所有线的 bbox 即幅面；沿 bbox 边且跨度≥70% 的线为外框；
        // 严格在幅面内、跨度≥70%、且落在内缩矩形候选水平/竖直标高上的线为内框。
        private static void RegroupFrameLines(CadDocument doc, object spec, StringBuilder stats)
        {
            if (!Bool(spec, "regroup_frame_lines", true)) { stats.Append("frame=off;"); return; }
            var lines = new List<FrameLine>();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (Entity e in doc.Entities)
            {
                Line line = e as Line;
                if (line == null || !string.Equals(LayerName(line), LayerFrame, StringComparison.OrdinalIgnoreCase)) continue;
                object sp = Prop(line, "StartPoint"), ep = Prop(line, "EndPoint");
                double x1 = Coord(sp, "X"), y1 = Coord(sp, "Y"), x2 = Coord(ep, "X"), y2 = Coord(ep, "Y");
                if (x1 < minX) minX = x1; if (x1 > maxX) maxX = x1;
                if (x2 < minX) minX = x2; if (x2 > maxX) maxX = x2;
                if (y1 < minY) minY = y1; if (y1 > maxY) maxY = y1;
                if (y2 < minY) minY = y2; if (y2 > maxY) maxY = y2;
                bool horizontal = Math.Abs(y2 - y1) <= Math.Abs(x2 - x1);
                double span = horizontal ? Math.Abs(x2 - x1) : Math.Abs(y2 - y1);
                if (span <= 0) continue;
                lines.Add(new FrameLine { Entity = line, Horizontal = horizontal, Level = horizontal ? y1 : x1, Span = span });
            }
            if (lines.Count == 0) { stats.Append("frame=0;"); return; }
            double w = maxX - minX, h = maxY - minY;
            if (w <= 0 || h <= 0) { stats.Append("frame=degenerate;"); return; }

            double tol = Math.Max(1.0, Math.Max(w, h) * 0.0005);
            double minSpanH = w * 0.70, minSpanV = h * 0.70;
            // 内框候选标高：严格在幅面内、跨度达 70% 的线；取最靠内的一组作为内框矩形。
            var innerY = new List<double>();
            var innerX = new List<double>();
            foreach (FrameLine fl in lines)
            {
                if (fl.Horizontal && fl.Span >= minSpanH && fl.Level > minY + tol && fl.Level < maxY - tol)
                    innerY.Add(fl.Level);
                if (!fl.Horizontal && fl.Span >= minSpanV && fl.Level > minX + tol && fl.Level < maxX - tol)
                    innerX.Add(fl.Level);
            }
            innerY.Sort(); innerX.Sort();
            // 只保留内框矩形的两条边界（最小/最大候选），避免标题栏长线干扰。
            var innerYLevels = new List<double>();
            var innerXLevels = new List<double>();
            if (innerY.Count > 0) { innerYLevels.Add(innerY[0]); innerYLevels.Add(innerY[innerY.Count - 1]); }
            if (innerX.Count > 0) { innerXLevels.Add(innerX[0]); innerXLevels.Add(innerX[innerX.Count - 1]); }

            Layer outerLayer = EnsureLayer(doc, LayerOuterFrame);
            Layer innerLayer = EnsureLayer(doc, LayerInnerFrame);
            int movedOuter = 0, movedInner = 0;
            foreach (FrameLine fl in lines)
            {
                bool isOuter = false, isInner = false;
                if (fl.Horizontal && fl.Span >= minSpanH)
                {
                    if (NearLevel(fl.Level, new List<double> { minY, maxY }, tol)) isOuter = true;
                    else if (NearLevel(fl.Level, innerYLevels, tol)) isInner = true;
                }
                else if (!fl.Horizontal && fl.Span >= minSpanV)
                {
                    if (NearLevel(fl.Level, new List<double> { minX, maxX }, tol)) isOuter = true;
                    else if (NearLevel(fl.Level, innerXLevels, tol)) isInner = true;
                }
                if (isOuter) { fl.Entity.Layer = outerLayer; movedOuter++; }
                else if (isInner) { fl.Entity.Layer = innerLayer; movedInner++; }
            }
            stats.Append("frame_outer=").Append(movedOuter.ToString(CultureInfo.InvariantCulture))
                 .Append(";frame_inner=").Append(movedInner.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        private static string LineTypeName(Entity entity)
        {
            return entity.LineType == null ? "" : (entity.LineType.Name ?? "");
        }

        private static void ApplyEntities(CadDocument doc, object spec, StringBuilder stats)
        {
            object root = AsDict(spec);
            bool regroup = Bool(root, "regroup_layer0_geometry", true);
            bool byLayer = Bool(root, "entity_lineweight_bylayer", true);
            int regrouped = 0;
            int normalized = 0;
            int legacyMoved = 0;

            // 先补建目标标准层，保证归层目标一定存在（旧版用短名 "11"/"09"/"01" 会抛异常被吞）。
            EnsureLayer(doc, LayerCoarse);
            EnsureLayer(doc, LayerFine);
            EnsureLayer(doc, LayerHidden);
            EnsureLayer(doc, LayerCenter);
            EnsureLayer(doc, LayerDim);
            EnsureLayer(doc, LayerLeader);
            EnsureLayer(doc, LayerHatch);
            EnsureLayer(doc, LayerText);

            foreach (Entity entity in doc.Entities)
            {
                if (byLayer)
                {
                    entity.LineWeight = LineWeightType.ByLayer;
                    entity.Color = Color.ByLayer;
                    normalized++;
                }

                string current = LayerName(entity);

                // 遗留层实体并入标准层（图框层保持不动，用于图幅识别）。
                string legacyTarget;
                if (LegacyLayers.TryGetValue(current, out legacyTarget) &&
                    !string.Equals(current, legacyTarget, StringComparison.OrdinalIgnoreCase))
                {
                    entity.Layer = EnsureLayer(doc, legacyTarget);
                    legacyMoved++;
                    current = legacyTarget;
                }

                if (!regroup) continue;

                // 引线：所有 LEADER/MULTILEADER 归 09参考引线层。
                if (entity is Leader || entity is MultiLeader)
                {
                    if (!string.Equals(current, LayerLeader, StringComparison.OrdinalIgnoreCase))
                    {
                        entity.Layer = doc.Layers[LayerLeader];
                        regrouped++;
                    }
                    continue;
                }

                // 剖面线层上的文字归 11文本层。
                if ((entity is TextEntity || entity is MText) &&
                    string.Equals(current, LayerHatch, StringComparison.OrdinalIgnoreCase))
                {
                    entity.Layer = doc.Layers[LayerText];
                    regrouped++;
                    continue;
                }

                // 尺寸标注/公差归 08标注层（否则随 0 层白色而非黄色标注层）。
                if (entity is Dimension || entity is Tolerance)
                {
                    if (!string.Equals(current, LayerDim, StringComparison.OrdinalIgnoreCase))
                    {
                        entity.Layer = doc.Layers[LayerDim];
                        regrouped++;
                    }
                    continue;
                }

                if (!string.Equals(current, "0", StringComparison.Ordinal)) continue;

                // INSERT 块：按块名前缀归 10剖面线层 / 09参考引线层，其余归粗实线层。
                Insert insert = entity as Insert;
                if (insert != null)
                {
                    string blockName = insert.Block == null ? "" : (insert.Block.Name ?? "");
                    string upper = blockName.ToUpperInvariant();
                    string target;
                    if (upper.StartsWith("SW_HATCH", StringComparison.Ordinal)) target = LayerHatch;
                    else if (upper.StartsWith("SW_PROJECTIONARROW", StringComparison.Ordinal) ||
                             upper.StartsWith("SW_BROKENVIEW", StringComparison.Ordinal) ||
                             upper.StartsWith("SW_BROKEN_VIEW", StringComparison.Ordinal)) target = LayerLeader;
                    else target = LayerCoarse;
                    entity.Layer = doc.Layers[target];
                    regrouped++;
                    continue;
                }

                // 0 层文字/多行文字归 11文本层。
                if (entity is TextEntity || entity is MText)
                {
                    entity.Layer = doc.Layers[LayerText];
                    regrouped++;
                    continue;
                }

                // 几何实体：按线型归 04细虚线层/05中心线层，其余归 01粗实线层。
                bool geometry = entity is Line || entity is LwPolyline || entity is IPolyline ||
                                entity is Circle || entity is Arc || entity is Spline ||
                                entity is Ellipse || entity is Point || entity is Solid;
                if (!geometry) continue;
                string byLineType;
                string targetLayer = LineTypeLayers.TryGetValue(LineTypeName(entity), out byLineType)
                    ? byLineType : LayerCoarse;
                entity.Layer = doc.Layers[targetLayer];
                regrouped++;
            }

            // 合并遗留层后删除空层记录（与 polish_dwg.py merge_legacy_layers 一致）。
            int purged = 0;
            foreach (string oldName in LegacyLayers.Keys)
            {
                Layer oldLayer;
                if (!doc.Layers.TryGetValue(oldName, out oldLayer) || oldLayer == null) continue;
                bool stillUsed = false;
                foreach (Entity e in doc.Entities)
                    if (string.Equals(LayerName(e), oldName, StringComparison.OrdinalIgnoreCase))
                    { stillUsed = true; break; }
                if (!stillUsed)
                {
                    try { doc.Layers.Remove(oldName); purged++; }
                    catch (Exception) { }
                }
            }

            stats.Append("entities=").Append(normalized.ToString(CultureInfo.InvariantCulture))
                  .Append(";regroup=").Append(regrouped.ToString(CultureInfo.InvariantCulture))
                  .Append(";legacy=").Append(legacyMoved.ToString(CultureInfo.InvariantCulture))
                  .Append(";purged=").Append(purged.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 图框层 bbox（归层前计算，复刻 polish_dwg.py frame_bounds）：仅取图框层图线端点。
        // 返回 null 表示无图框层几何，跳过清理。
        private static double[] FrameBounds(CadDocument doc)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            bool found = false;
            foreach (Entity e in doc.Entities)
            {
                if (!string.Equals(LayerName(e), LayerFrame, StringComparison.OrdinalIgnoreCase)) continue;
                CSMath.BoundingBox box;
                try { box = e.GetBoundingBox(); } catch (Exception) { continue; }
                found = true;
                minX = Math.Min(minX, box.Min.X); minY = Math.Min(minY, box.Min.Y);
                maxX = Math.Max(maxX, box.Max.X); maxY = Math.Max(maxY, box.Max.Y);
            }
            return found ? new double[] { minX, minY, maxX, maxY } : null;
        }

        // 删除完全落在图框外的实体（复刻 polish_dwg.py remove_off_sheet_entities）：
        // 与图框仍有交叠的实体保留；只处理模型空间顶层实体。
        private static void RemoveOffSheetEntities(CadDocument doc, object spec, double[] bounds, StringBuilder stats)
        {
            if (!Bool(spec, "remove_off_sheet_entities", true) || bounds == null) return;
            double tol = 0.5;
            var doomed = new List<Entity>();
            foreach (Entity e in doc.Entities)
            {
                CSMath.BoundingBox box;
                try { box = e.GetBoundingBox(); } catch (Exception) { continue; }
                if (box.Max.X < bounds[0] - tol || box.Min.X > bounds[2] + tol ||
                    box.Max.Y < bounds[1] - tol || box.Min.Y > bounds[3] + tol)
                    doomed.Add(e);
            }
            foreach (Entity e in doomed)
            {
                try { doc.Entities.Remove(e); } catch (Exception) { }
            }
            stats.Append("off_sheet_removed=").Append(doomed.Count.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 数值去尾 0（复刻 polish_dwg.py normalize_number_text/fix_dimension_text）：
        // "187,50"→"187.5"、"170.00"→"170"；只处理单行纯数值 MTEXT，跳过格式码/多行/中文。
        private static readonly Regex NumTextRe = new Regex(@"^(\d+)[.,](\d+)$", RegexOptions.Compiled);
        private static readonly Regex IntTextRe = new Regex(@"^\d+$", RegexOptions.Compiled);
        private static string NormalizeNumberText(string text)
        {
            if (text == null) return null;
            string s = text.Trim();
            Match m = NumTextRe.Match(s);
            if (!m.Success) return IntTextRe.IsMatch(s) ? s : text;
            string whole = m.Groups[1].Value;
            string frac = m.Groups[2].Value.TrimEnd('0');
            return frac.Length == 0 ? whole : whole + "." + frac;
        }

        private static void NormalizeDimensionText(CadDocument doc, StringBuilder stats)
        {
            int changed = 0;
            foreach (BlockRecord br in doc.BlockRecords)
            {
                foreach (Entity e in br.Entities)
                {
                    MText mt = e as MText;
                    if (mt == null) continue;
                    string raw = mt.Value;
                    if (string.IsNullOrEmpty(raw) || raw.IndexOf('\\') >= 0 || raw.IndexOf('\n') >= 0) continue;
                    if (!NumTextRe.IsMatch(raw.Trim()) && !IntTextRe.IsMatch(raw.Trim())) continue;
                    string normalized = NormalizeNumberText(raw);
                    if (string.Equals(normalized, raw, StringComparison.Ordinal)) continue;
                    mt.Value = normalized;
                    changed++;
                }
            }
            stats.Append("dimtext=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 说明类尺寸（直径/半径标注里塞了 M5/深/配作等文字）在 AutoCAD 跨图粘贴时会被重建，
        // 引线和文字横线位置随之改变。把这类尺寸按已有 _D 块原样固化成普通线段/文字，避免二次重建。
        private static readonly Regex DescriptiveDimTextRe =
            new Regex(@"[A-Za-z\u4e00-\u9fff]", RegexOptions.Compiled);

        private static bool IsDescriptiveDimText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Replace("<>", "")
                            .Replace("\\P", "")
                            .Replace("%%c", "")
                            .Replace("%%C", "")
                            .Replace("\\A0", "")
                            .Replace("\\A1", "");
            if (DescriptiveDimTextRe.IsMatch(s)) return true;
            // 自定义文字替代（如 9×60（=<>）/12×50（=<>）/7×84=<>）去掉 <> 后只剩数字+乘号+括号，
            // 不含字母/汉字。这类尺寸跨图复制时 AutoCAD 会把（=<>）求值成（=[540]）或移位，
            // 同样需要冻结成普通几何。含全角括号或乘号即视为自定义格式；纯 <> 不处理。
            if (s.IndexOf('（') >= 0 || s.IndexOf('）') >= 0 || s.IndexOf('×') >= 0 || s.IndexOf('x') >= 0)
                return true;
            return false;
        }

        // 说明尺寸块里紧贴文字下方的水平段是 AutoCAD 重建时新增的“下划线”，
        // 源图渲染时它与文字底线重合不可见；固化时丢弃这段，只保留斜引线和文字。
        private static bool IsLeaderUnderline(Line line, CSMath.XYZ textMid, double textHeight)
        {
            if (line == null || textMid == null) return false;
            double y1 = line.StartPoint.Y, y2 = line.EndPoint.Y;
            if (Math.Abs(y1 - y2) > 0.5) return false;
            double y = (y1 + y2) / 2.0;
            double tol = Math.Max(textHeight, 5.0);
            if (Math.Abs(y - textMid.Y) > tol) return false;
            return Math.Abs(line.EndPoint.X - line.StartPoint.X) > 20.0;
        }

        // 说明类尺寸的块内文字是多段 MTEXT 碎片（"2-锥销孔" / "%%c" / "8深 16" / "配作"）。
        // 正常尺寸实体由 AutoCAD 按这些碎片渲染；<> 已在块内碎片中固化为实际值（如 16），
        // 不能用 dim.Measurement（半径标注测的是半径 3.4，与显示的 16 不符）。
        // 直接克隆碎片会把独立的 "%%c"（特殊字体）显示成绿色三角，故按 Y 分行、X 排序拼成一个
        // 完整 MTEXT，%%c 合并到同一行后即可正确解析为直径符号。
        private sealed class DimTextFrag
        {
            public string Text;
            public double X, Y, Rotation;
        }

        private static string BuildFullDimText(Dimension dim, out CSMath.XYZ firstIns, out double rotation, bool vertical)
        {
            firstIns = dim == null ? default(CSMath.XYZ) : dim.TextMiddlePoint;
            rotation = 0;
            if (dim == null || dim.Block == null) return "";
            var frags = new List<DimTextFrag>();
            foreach (Entity child in dim.Block.Entities)
            {
                string val = null;
                CSMath.XYZ ins = default(CSMath.XYZ);
                bool hasIns = false;
                double rot = 0;
                MText mt = child as MText;
                if (mt != null) { val = mt.Value; ins = mt.InsertPoint; hasIns = true; rot = mt.Rotation; }
                else
                {
                    TextEntity te = child as TextEntity;
                    if (te != null) { val = te.Value; ins = te.InsertPoint; hasIns = true; rot = te.Rotation; }
                }
                if (string.IsNullOrEmpty(val) || !hasIns) continue;
                frags.Add(new DimTextFrag { Text = val, X = ins.X, Y = ins.Y, Rotation = rot });
            }
            if (frags.Count == 0)
            {
                // 兜底：块内无碎片时用 TextOverride，<> 用测量值替换。
                string t = dim.Text ?? "";
                if (t.IndexOf("<>") >= 0)
                    t = t.Replace("<>", dim.Measurement.ToString("0.##", CultureInfo.InvariantCulture));
                while (t.EndsWith("\\P", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 2);
                return t;
            }
            rotation = frags[0].Rotation;

            if (vertical)
            {
                // 竖排：碎片沿 Y 排列，按 Y 升序（从下往上）拼成单行，无 \P。
                // 插入点取最底部（Y 最小）碎片的插入点，旋转角沿用碎片（90°）。
                frags.Sort(delegate(DimTextFrag a, DimTextFrag b) { return a.Y.CompareTo(b.Y); });
                DimTextFrag bottom = frags[0];
                firstIns = new CSMath.XYZ(bottom.X, bottom.Y, 0);
                StringBuilder sb = new StringBuilder();
                foreach (DimTextFrag f in frags) sb.Append(f.Text);
                return sb.ToString();
            }

            // 横排：按 Y 聚类成行（容差 2.0），行内按 X 排序。
            frags.Sort(delegate(DimTextFrag a, DimTextFrag b)
            {
                // Y 降序：AutoCAD 文字 Y 越大越靠上，第一行应是 Y 最大的碎片。
                int cy = b.Y.CompareTo(a.Y);
                if (Math.Abs(a.Y - b.Y) <= 2.0) cy = 0;
                return cy != 0 ? cy : a.X.CompareTo(b.X);
            });
            // 第一行（Y 最大）中最左碎片的插入点作为合并 MTEXT 的插入点。
            double topY = frags[0].Y;
            bool hasFirst = false;
            DimTextFrag first = frags[0];
            foreach (DimTextFrag f in frags)
            {
                if (f.Y > topY + 2.0) break;
                if (!hasFirst || f.X < first.X) { first = f; hasFirst = true; }
            }
            if (hasFirst) firstIns = new CSMath.XYZ(first.X, first.Y, 0);

            var lines = new List<string>();
            string curLine = "";
            double curY = double.NaN;
            foreach (DimTextFrag f in frags)
            {
                if (double.IsNaN(curY) || Math.Abs(f.Y - curY) > 2.0)
                {
                    if (curLine.Length > 0) lines.Add(curLine);
                    curLine = f.Text;
                    curY = f.Y;
                }
                else
                {
                    curLine += f.Text;
                }
            }
            if (curLine.Length > 0) lines.Add(curLine);
            return string.Join("\\P", lines.ToArray());
        }

        // 取块内第一个文字碎片的文字样式（多为 SLDTEXTSTYLE0），用于重建完整 MTEXT。
        private static TextStyle FindNoteTextStyle(Dimension dim)
        {
            if (dim == null || dim.Block == null) return null;
            foreach (Entity child in dim.Block.Entities)
            {
                TextEntity te = child as TextEntity;
                if (te != null && te.Style != null) return te.Style;
                MText mt = child as MText;
                if (mt != null && mt.Style != null) return mt.Style;
            }
            return dim.Style == null ? null : dim.Style.Style;
        }

        // 取块内第一个文字碎片的颜色，避免合并后文字随尺寸实体 ByLayer 变色。
        private static Color FindNoteTextColor(Dimension dim)
        {
            if (dim == null || dim.Block == null) return dim == null ? Color.ByLayer : dim.Color;
            foreach (Entity child in dim.Block.Entities)
            {
                TextEntity te = child as TextEntity;
                if (te != null) return te.Color;
                MText mt = child as MText;
                if (mt != null) return mt.Color;
            }
            return dim.Color;
        }

        // 判断块内文字碎片是否竖排（插入点 X 基本相同、Y 分散）。竖排尺寸（如 9×60（=540））
        // 的碎片沿 Y 逐个排列形成竖排效果，且都是普通文字，直接克隆原样即可，不能合并成一行。
        private static bool IsVerticalTextFragments(Dimension dim)
        {
            if (dim == null || dim.Block == null) return false;
            var pts = new List<CSMath.XYZ>();
            foreach (Entity child in dim.Block.Entities)
            {
                MText mt = child as MText;
                if (mt != null) { pts.Add(mt.InsertPoint); continue; }
                TextEntity te = child as TextEntity;
                if (te != null) pts.Add(te.InsertPoint);
            }
            if (pts.Count < 2) return false;
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;
            foreach (CSMath.XYZ p in pts)
            {
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
            // X 跨度很小（同一列）且 Y 跨度明显大于 X 跨度 → 竖排。
            double spanX = maxX - minX, spanY = maxY - minY;
            return spanX < 2.0 && spanY > spanX * 3.0 && spanY > 20.0;
        }

        private static void FreezeNoteDimensions(CadDocument doc, object spec, StringBuilder stats)
        {
            if (!Bool(spec, "freeze_note_dimensions", true))
            {
                stats.Append("note_freeze=off;");
                return;
            }
            var doomed = new List<Dimension>();
            var additions = new List<Entity>();
            foreach (Entity e in doc.Entities)
            {
                Dimension dim = e as Dimension;
                if (dim == null || dim.Block == null) continue;
                double styleScale = dim.Style == null || dim.Style.ScaleFactor <= 0
                    ? 1.0 : dim.Style.ScaleFactor;
                double textHeight = dim.Style == null ? 17.5 : dim.Style.TextHeight * styleScale;

                // 全部尺寸都固化：AutoCAD 跨图粘贴会重建 DIMENSION 匿名块，
                // 即使方向变量正确也会重新计算文字位置，导致逐项比对出现偏移。
                foreach (Entity child in dim.Block.Entities)
                {
                    if (child is TextEntity || child is MText) continue;
                    Entity clone = child.Clone() as Entity;
                    if (clone != null) additions.Add(clone);
                }

                var textFrags = new List<Entity>();
                foreach (Entity child in dim.Block.Entities)
                    if (child is TextEntity || child is MText) textFrags.Add(child);

                if (textFrags.Count == 1)
                {
                    // 单段文字直接克隆，保留 SolidWorks 原块中的旋转、插入点和字体样式。
                    Entity clone = textFrags[0].Clone() as Entity;
                    if (clone != null)
                    {
                        clone.Layer = doc.Layers[LayerText];
                        additions.Add(clone);
                    }
                }
                else if (textFrags.Count > 1 && IsVerticalTextFragments(dim))
                {
                    // 竖排多段碎片按完整文本 + 90° 旋转重建，避免碎片间距/重叠问题。
                    CSMath.XYZ mergeIns;
                    double mergeRot;
                    string fullText = BuildFullDimText(dim, out mergeIns, out mergeRot, true);
                    if (fullText.Length > 0)
                    {
                        TextEntity merged = new TextEntity();
                        merged.Value = fullText;
                        merged.InsertPoint = mergeIns;
                        merged.Height = textHeight;
                        merged.Rotation = mergeRot;
                        merged.Style = FindNoteTextStyle(dim);
                        merged.Layer = doc.Layers[LayerText];
                        merged.Color = FindNoteTextColor(dim);
                        additions.Add(merged);
                    }
                }
                else
                {
                    // 横排多段碎片或无碎片：合并为单个 MTEXT，%%c 等控制符在同一实体内正确解析。
                    CSMath.XYZ mergeIns;
                    double mergeRot;
                    string fullText = BuildFullDimText(dim, out mergeIns, out mergeRot, false);
                    if (fullText.Length > 0)
                    {
                        MText merged = new MText();
                        merged.Value = fullText;
                        merged.InsertPoint = mergeIns;
                        merged.Height = textHeight;
                        merged.Style = FindNoteTextStyle(dim);
                        merged.Layer = doc.Layers[LayerText];
                        merged.Color = FindNoteTextColor(dim);
                        merged.AttachmentPoint = AttachmentPointType.TopLeft;
                        additions.Add(merged);
                    }
                }
                doomed.Add(dim);
            }
            foreach (Entity child in additions)
            {
                try { doc.Entities.Add(child); }
                catch (Exception) { }
            }
            foreach (Dimension dim in doomed)
            {
                try { doc.Entities.Remove(dim); }
                catch (Exception) { }
            }
            stats.Append("note_freeze=").Append(doomed.Count.ToString(CultureInfo.InvariantCulture))
                 .Append(";note_freeze_entities=").Append(additions.Count.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 实体线型与所在层一致时改 ByLayer（复刻 polish_dwg.py 0.5 步）。
        private static void NormalizeEntityLineType(CadDocument doc, object spec, StringBuilder stats)
        {
            if (!Bool(spec, "entity_linetype_bylayer", true)) return;
            int changed = 0;
            LineType byLayer = null;
            try { byLayer = doc.LineTypes["ByLayer"]; } catch (Exception) { }
            foreach (BlockRecord br in doc.BlockRecords)
            {
                foreach (Entity e in br.Entities)
                {
                    if (e.LineType == null) continue;
                    string lt = (e.LineType.Name ?? "").ToUpperInvariant();
                    if (lt == "BYLAYER" || lt == "BYBLOCK") continue;
                    Layer layer = e.Layer;
                    if (layer == null || layer.LineType == null) continue;
                    string layerLt = (layer.LineType.Name ?? "CONTINUOUS").ToUpperInvariant();
                    if (!string.Equals(lt, layerLt, StringComparison.Ordinal)) continue;
                    if (byLayer == null) continue;
                    try { e.LineType = byLayer; changed++; }
                    catch (Exception) { }
                }
            }
            stats.Append("linetype_bylayer=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 剖面线 INSERT 改 ByLayer（复刻 polish_dwg.py fix_hatch_colors）：
        // 块内几何保留 ByBlock，只把 INSERT 颜色改 ByLayer 让其继承 10剖面线层颜色。
        private static void FixHatchInsertColor(CadDocument doc, object spec, StringBuilder stats)
        {
            if (!Bool(spec, "hatch_color_bylayer", true)) return;
            Color byLayer = Color.ByLayer;
            int changed = 0;
            foreach (BlockRecord br in doc.BlockRecords)
            {
                foreach (Entity e in br.Entities)
                {
                    Insert insert = e as Insert;
                    if (insert == null || insert.Block == null) continue;
                    string blockName = (insert.Block.Name ?? "").ToUpperInvariant();
                    if (!blockName.StartsWith("SW_HATCH", StringComparison.Ordinal)) continue;
                    if (insert.Color.Index == 256) continue;
                    insert.Color = byLayer;
                    changed++;
                }
            }
            stats.Append("hatch_color=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 标注文字固定黄（复刻 polish_dwg.py apply_annotation_text_color）：
        // DIMENSION 关联的 anonymous block（_D*）内文字不参与 doc.Entities 的 ByLayer 规范化，
        // AutoCAD 渲染标注文字用 block 内实体颜色而非 DIMSTYLE.dimclrt，因此必须在此显式设色。
        // 线/箭头仍随 08标注层（绿），仅文字固定色，与国标"线绿、文字黄"一致。
        private static void ApplyAnnotationTextColor(CadDocument doc, object spec, StringBuilder stats)
        {
            object dimNode;
            if (!AsDict(spec).TryGetValue("dim", out dimNode)) return;
            string mode = Str(dimNode, "color_mode", "bylayer");
            if (string.Equals(mode, "bylayer", StringComparison.OrdinalIgnoreCase)) return;
            int textColor = Int(dimNode, "text_color", 2);
            Color fixedColor = IndexColor(textColor);

            int changed = 0;
            // 遍历所有块记录：模型空间 + 图纸空间 + DIMENSION 的 anonymous block（_D*）。
            foreach (BlockRecord br in doc.BlockRecords)
            {
                foreach (Entity e in br.Entities)
                {
                    if (!(e is TextEntity) && !(e is MText)) continue;
                    string ln = LayerName(e);
                    if (!string.Equals(ln, LayerDim, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(ln, LayerLeader, StringComparison.OrdinalIgnoreCase)) continue;
                    if (e.Color.Index == textColor) continue;
                    try { e.Color = fixedColor; changed++; }
                    catch (Exception) { }
                }
            }
            stats.Append("annotation_text_color=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 按图层配置文本颜色（复刻 UI「图层/颜色/线型」→文本颜色列）。
        // 每个图层的 TEXT/MTEXT（含人工标注、DIMENSION 关联 anonymous block 内文字）统一按该层 text_color 设色；
        // 256=随层 ByLayer。调用点在 ApplyAnnotationTextColor 之后，故图层配置优先于全局 dim.text_color。
        // 只改颜色，不改字体/字高/位置——保证 SW 人工标注放对应图层后，导出 DWG 字体/样式与该层一致。
        private static void ApplyLayerTextColors(CadDocument doc, object spec, StringBuilder stats)
        {
            object layersNode;
            if (!AsDict(spec).TryGetValue("layers", out layersNode)) return;
            Dictionary<string, object> layers = AsDict(layersNode);
            if (layers.Count == 0) return;

            // 归一化：层名 -> 显式色（null=随层 ByLayer）。仅保留 text_color 有配置的层。
            var targets = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, object> kv in layers)
            {
                int tc = Int(kv.Value, "text_color", -1);
                if (tc < 0) continue;                       // 未配置：不干预该层文字
                targets[kv.Key] = tc == 256 ? Color.ByLayer : IndexColor(tc);
            }
            if (targets.Count == 0) return;

            int changed = 0;
            foreach (BlockRecord br in doc.BlockRecords)
            {
                foreach (Entity e in br.Entities)
                {
                    if (!(e is TextEntity) && !(e is MText)) continue;
                    Color wanted;
                    if (!targets.TryGetValue(LayerName(e), out wanted)) continue;
                    if (e.Color.Index == wanted.Index) continue;
                    try { e.Color = wanted; changed++; }
                    catch (Exception) { }
                }
            }
            stats.Append("layer_text_color=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 按图层配置文本样式（复刻 UI「图层/颜色/线型」→ 文本字体/大字体/字高/宽度/倾斜列）。
        // 每个配置了样式的图层生成独立 TextStyle（SLDLAYER_TEXT_n），该层所有 TEXT/MTEXT（含人工标注、
        // DIMENSION 关联 anonymous block 内文字）切换为该样式并按配置改字高；标注层额外同步 DIMSTYLE 的
        // 文字样式/字高（dimtxt 为纸面 mm，DIMSCALE 再放大；实体字高按图纸比例放大）。
        // 未配置的图层不建样式、不改实体，保持原排版。
        private const string LayerTextStylePrefix = "SLDLAYER_TEXT_";
        private const double LayerObliqueInherit = -999;

        private static TextStyle FindTextStyle(CadDocument doc, string name)
        {
            foreach (TextStyle item in doc.TextStyles)
                if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)) return item;
            return null;
        }

        private static string NextLayerTextStyleName(CadDocument doc, int seq)
        {
            int n = seq;
            while (FindTextStyle(doc, LayerTextStylePrefix + n.ToString(CultureInfo.InvariantCulture)) != null) n++;
            return LayerTextStylePrefix + n.ToString(CultureInfo.InvariantCulture);
        }

        private static void ApplyLayerTextStyles(CadDocument doc, object spec, double scale, StringBuilder stats)
        {
            object layersNode;
            if (!AsDict(spec).TryGetValue("layers", out layersNode)) return;
            Dictionary<string, object> layers = AsDict(layersNode);
            if (layers.Count == 0) return;

            double factor = scale > 0 ? scale : 1.0;
            int styleCount = 0, styleEntities = 0, heightEntities = 0, dimStylesChanged = 0;

            int seq = 0;
            foreach (KeyValuePair<string, object> kv in layers)
            {
                string layerName = kv.Key;
                object cfg = kv.Value;
                string font = (Str(cfg, "text_font", "") ?? "").Trim();
                string bigFont = (Str(cfg, "text_bigfont", "") ?? "").Trim();
                double height = Num(cfg, "text_height", 0);
                if (height < 0 || height > 500) height = 0;
                double width = Num(cfg, "text_width", 0);
                if (width < 0.1 || width > 10) width = 0;
                double oblique = Num(cfg, "text_oblique", LayerObliqueInherit);
                if (oblique < -85 || oblique > 85) oblique = LayerObliqueInherit;

                bool hasFont = font.Length > 0 || bigFont.Length > 0;
                bool hasHeight = height > 0;
                bool hasShape = width > 0 || oblique > LayerObliqueInherit;
                if (!hasFont && !hasHeight && !hasShape) continue;

                // 以同层第一个文字实体的样式为基样式（保留其字体/宽度/倾斜/大字体等未覆盖项）。
                TextStyle baseStyle = null;
                bool hasLayerText = false;
                foreach (BlockRecord br in doc.BlockRecords)
                {
                    foreach (Entity e in br.Entities)
                    {
                        if (!(e is TextEntity) && !(e is MText)) continue;
                        if (!string.Equals(LayerName(e), layerName, StringComparison.OrdinalIgnoreCase)) continue;
                        hasLayerText = true;
                        if (baseStyle == null)
                        {
                            MText mtBase = e as MText;
                            baseStyle = mtBase != null ? mtBase.Style : ((TextEntity)e).Style;
                        }
                        if (baseStyle != null) break;
                    }
                    if (baseStyle != null) break;
                }
                if (!hasLayerText) continue; // 该层没有文字实体，无需建样式/改字高

                TextStyle layerStyle = null;
                seq++;
                if (hasFont || hasShape)
                {
                    string styleName = NextLayerTextStyleName(doc, seq);
                    try
                    {
                        var created = new TextStyle(styleName);
                        if (baseStyle != null)
                        {
                            created.Filename = baseStyle.Filename ?? "";
                            created.BigFontFilename = baseStyle.BigFontFilename ?? "";
                            created.Width = baseStyle.Width > 0 ? baseStyle.Width : 1.0;
                            created.ObliqueAngle = baseStyle.ObliqueAngle;
                        }
                        else
                        {
                            created.Filename = "hyswlongfangsong.ttf";
                            created.Width = 1.0;
                            created.ObliqueAngle = 0.0;
                        }
                        // 样式本身不固定字高，字高由图层配置逐实体/DIMSTYLE 控制。
                        created.Height = 0.0;
                        created.LastHeight = 2.5;
                        if (font.Length > 0) created.Filename = font;
                        if (bigFont.Length > 0)
                            created.BigFontFilename = bigFont;
                        else if (font.Length > 0 &&
                                 !font.EndsWith(".shx", StringComparison.OrdinalIgnoreCase))
                            created.BigFontFilename = ""; // 改用 TTF 时不保留 SHX 大字体
                        if (width > 0) created.Width = width;
                        if (oblique > LayerObliqueInherit) created.ObliqueAngle = oblique;
                        doc.TextStyles.Add(created);
                        layerStyle = created;
                        styleCount++;
                    }
                    catch (Exception exc)
                    {
                        ToolConfig.LogError("创建图层文字样式失败：" + layerName, exc);
                        layerStyle = null;
                    }
                }

                foreach (BlockRecord br in doc.BlockRecords)
                {
                    foreach (Entity e in br.Entities)
                    {
                        if (!(e is TextEntity) && !(e is MText)) continue;
                        if (!string.Equals(LayerName(e), layerName, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            if (layerStyle != null)
                            {
                                MText mt = e as MText;
                                if (mt != null)
                                {
                                    if (!ReferenceEquals(mt.Style, layerStyle)) { mt.Style = layerStyle; styleEntities++; }
                                }
                                else
                                {
                                    TextEntity te = (TextEntity)e;
                                    if (!ReferenceEquals(te.Style, layerStyle)) { te.Style = layerStyle; styleEntities++; }
                                }
                            }
                            if (hasHeight)
                            {
                                double target = height * factor;
                                MText mt2 = e as MText;
                                if (mt2 != null)
                                {
                                    if (Math.Abs(mt2.Height - target) > 1e-6) { mt2.Height = target; heightEntities++; }
                                }
                                else
                                {
                                    TextEntity te2 = (TextEntity)e;
                                    if (Math.Abs(te2.Height - target) > 1e-6) { te2.Height = target; heightEntities++; }
                                }
                            }
                        }
                        catch (Exception) { }
                    }
                }

                // 标注层的字体/字高同步到全部标注样式（dimtxt 为纸面高度，DIMSCALE 自动放大），
                // 保证人工在 AutoCAD 新建标注（当前标注样式）与导出标注同字体同字号；
                // 非标注层上的尺寸仅更新其实际引用的标注样式。
                if (hasFont || hasHeight)
                {
                    var dimStyles = new HashSet<DimensionStyle>();
                    if (string.Equals(layerName, LayerDim, StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (DimensionStyle ds in doc.DimensionStyles) dimStyles.Add(ds);
                    }
                    else
                    {
                        foreach (Entity e in doc.Entities)
                        {
                            Dimension dim = e as Dimension;
                            if (dim == null || dim.Style == null) continue;
                            if (!string.Equals(LayerName(e), layerName, StringComparison.OrdinalIgnoreCase)) continue;
                            dimStyles.Add(dim.Style);
                        }
                    }
                    foreach (DimensionStyle ds in dimStyles)
                    {
                        try
                        {
                            bool changed = false;
                            if (layerStyle != null)
                            {
                                ds.Style = layerStyle;
                                changed = true;
                            }
                            if (hasHeight && Math.Abs(ds.TextHeight - height) > 1e-6)
                            {
                                ds.TextHeight = height;
                                changed = true;
                            }
                            if (changed) dimStylesChanged++;
                        }
                        catch (Exception) { }
                    }
                    // 标注层显式配置了字体/宽度/倾斜时，默认 STANDARD 文字样式同步为其字体，人工新建标注/文字一致。
                    if (layerStyle != null && string.Equals(layerName, LayerDim, StringComparison.OrdinalIgnoreCase))
                    {
                        TextStyle stdLayer = FindTextStyle(doc, "Standard");
                        if (stdLayer != null && !ReferenceEquals(stdLayer, layerStyle))
                        {
                            try
                            {
                                stdLayer.Filename = layerStyle.Filename ?? "";
                                stdLayer.BigFontFilename = layerStyle.BigFontFilename ?? "";
                                if (layerStyle.Width > 0) stdLayer.Width = layerStyle.Width;
                                stdLayer.ObliqueAngle = layerStyle.ObliqueAngle;
                            }
                            catch (Exception) { }
                        }
                    }
                }
            }

            stats.Append("layer_text_style=").Append(styleCount.ToString(CultureInfo.InvariantCulture))
                 .Append(";layer_text_styled_entities=").Append(styleEntities.ToString(CultureInfo.InvariantCulture))
                 .Append(";layer_text_height_entities=").Append(heightEntities.ToString(CultureInfo.InvariantCulture))
                 .Append(";layer_dimstyle_text=").Append(dimStylesChanged.ToString(CultureInfo.InvariantCulture))
                 .Append(";");
        }

        private static void ApplyTextStyles(CadDocument doc, object spec, StringBuilder stats)
        {
            object textNode;
            if (!AsDict(spec).TryGetValue("text", out textNode)) return;
            string font = Str(textNode, "font_file", "hyswlongfangsong.ttf");
            string shx = Str(textNode, "shx_font", "gbenor.shx");
            string big = Str(textNode, "shx_bigfont", "gbcbig.shx");
            bool ttf = string.Equals(Str(textNode, "font_kind", "ttf"), "ttf", StringComparison.OrdinalIgnoreCase);
            bool preferSource = Bool(textNode, "prefer_source_font", true);
            string prefix = Str(textNode, "style_prefix", "SLDTEXTSTYLE");
            int changed = 0, preserved = 0, fallback = 0, xdataCleared = 0;
            foreach (TextStyle style in doc.TextStyles)
            {
                bool targeted = string.IsNullOrEmpty(prefix) ||
                    style.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(style.Name, "STANDARD", StringComparison.OrdinalIgnoreCase) ||
                    (!ttf && style.Filename.EndsWith(".shx", StringComparison.OrdinalIgnoreCase));
                if (!targeted) continue;
                if (ttf && preferSource)
                {
                    // source-first：源字体名非空则保留（复刻 polish_dwg.py 1) 步），否则回退配置字体。
                    string source = (style.Filename ?? "").Trim();
                    if (source.Length == 0)
                    {
                        style.Filename = font;
                        fallback++;
                    }
                    else preserved++;
                    style.BigFontFilename = "";
                }
                else if (ttf)
                {
                    style.Filename = font;
                    style.BigFontFilename = "";
                    fallback++;
                }
                else
                {
                    style.Filename = shx;
                    style.BigFontFilename = big;
                }
                // 清 SW 在样式 XDATA 缓存的旧字体中文名，避免 AutoCAD 另存时字体被清空。
                try
                {
                    if (style.ExtendedData.ContainsKeyName("ACAD"))
                    {
                        style.ExtendedData.Clear();
                        xdataCleared++;
                    }
                }
                catch (Exception) { }
                changed++;
            }
            stats.Append("textstyles=").Append(changed.ToString(CultureInfo.InvariantCulture))
                  .Append(";font_preserved=").Append(preserved.ToString(CultureInfo.InvariantCulture))
                  .Append(";font_fallback=").Append(fallback.ToString(CultureInfo.InvariantCulture))
                  .Append(";font_xdata_cleared=").Append(xdataCleared.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 配置 decimal_separator 既可能是 ASCII 码（46='.' / 44=','，与 Python 版一致），
        // 也可能是单字符（"." / ","）；不能直接取字符串首字符，否则 46 会被当成 '4'。
        private static char DecimalSeparatorFromConfig(object dimNode, char fallback)
        {
            if (dimNode == null) return fallback;
            string raw = Str(dimNode, "decimal_separator", null);
            if (string.IsNullOrEmpty(raw)) return fallback;
            bool allDigits = true;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] < '0' || raw[i] > '9') { allDigits = false; break; }
            }
            if (allDigits)
            {
                int code;
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out code) && code >= 32 && code <= 126)
                    return (char)code;
                return fallback;
            }
            return raw[0];
        }

        private static void ApplyDimSpec(CadDocument doc, object spec, object dimNode, DimensionStyle style, double scale, StringBuilder stats)
        {
            if (style == null || dimNode == null) return;
            int decimals = Int(dimNode, "decimals", style.DecimalPlaces);
            style.DecimalPlaces = (short)decimals;
            style.ZeroHandling = ZeroFromInt(Int(dimNode, "zero_suppress", (int)style.ZeroHandling));
            double height = Num(dimNode, "text_height", -1);
            if (height > 0) style.TextHeight = height;
            style.DecimalSeparator = DecimalSeparatorFromConfig(dimNode, '.');
            int linearUnit = Int(dimNode, "linear_unit", -1);
            if (linearUnit >= 0) style.LinearUnitFormat = (LinearUnitFormat)linearUnit;
            string mode = Str(dimNode, "color_mode", "bylayer");
            if (string.Equals(mode, "bylayer", StringComparison.OrdinalIgnoreCase))
            {
                style.DimensionLineColor = Color.ByLayer;
                style.ExtensionLineColor = Color.ByLayer;
                style.TextColor = Color.ByLayer;
            }
            else
            {
                int textColor = Int(dimNode, "text_color", 2);
                style.TextColor = IndexColor(textColor);
            }
            if (scale > 0) style.ScaleFactor = scale;
            // 复制粘贴时 AutoCAD 会按 DIMTIH/DIMTOH 重建尺寸块；默认保持 0（文字随尺寸线方向），
            // 否则竖向尺寸会被强制改成横向。说明类文字已由 freeze_note_dimensions 固化为普通几何。
            if (Bool(dimNode, "force_horizontal_dim_text", false))
            {
                style.TextInsideHorizontal = true;
                style.TextOutsideHorizontal = true;
            }
            // 配置的标注文字样式（dim.text_style）：所有标注样式统一引用，含原 SW 标注样式未指向目标样式的情况。
            string textStyleName = Str(dimNode, "text_style", null);
            if (!string.IsNullOrEmpty(textStyleName))
            {
                TextStyle targetStyle = FindTextStyle(doc, textStyleName);
                if (targetStyle != null && !ReferenceEquals(style.Style, targetStyle))
                {
                    style.Style = targetStyle;
                }
            }
            stats.Append("dimstyle=").Append(style.Name).Append(";");
        }

        private static DimensionStyle FindDimStyle(CadDocument doc, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (DimensionStyle ds in doc.DimensionStyles)
                if (string.Equals(ds.Name, name, StringComparison.OrdinalIgnoreCase)) return ds;
            return null;
        }

        // 默认标注/文字样式与导出一致（保证在 AutoCAD 中人工新建标注/文字与导出实体同字体同字号）：
        // 1) 当前/默认标注样式（header 当前样式、模板默认、normalize_dim_styles 列表）写入同一 dim 规格与目标文字样式；
        // 2) sync_standard_text_style=true 时 STANDARD 文字样式字体/大字体/宽度/倾斜同步为目标文字样式（配置 dim.text_style 或图层配置），
        //    避免 STANDARD 仍停留在 SHX/其它字体导致人工标注字体风格与导出不同；
        // 3) header 当前标注样式：default_dim_style=auto 时指向导出实体实际用的 SLDDIMSTYLE*（数量最多者），
        //    也可显式配置为具体样式名；header 当前文字样式由 default_text_style 控制（auto=STANDARD）。
        private static DimensionStyle FindDominantDimensionStyle(CadDocument doc, string prefix)
        {
            var counts = new Dictionary<DimensionStyle, int>();
            DimensionStyle best = null;
            int bestCount = 0;
            foreach (Entity e in doc.Entities)
            {
                Dimension dim = e as Dimension;
                if (dim == null || dim.Style == null) continue;
                if (!string.IsNullOrEmpty(prefix) &&
                    !dim.Style.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                int c;
                counts.TryGetValue(dim.Style, out c);
                c++;
                counts[dim.Style] = c;
                if (c > bestCount) { bestCount = c; best = dim.Style; }
            }
            return best;
        }

        private static void ApplyDefaultAnnotationStyles(CadDocument doc, Dictionary<string, object> spec, double scale, StringBuilder stats)
        {
            ACadSharp.Header.CadHeader h = doc.Header;
            object dimNode = null;
            bool hasDim = spec.TryGetValue("dim", out dimNode) && dimNode != null;
            if (hasDim && !Bool(dimNode, "normalize_defaults", true))
            {
                stats.Append("default_dimstyle=disabled;");
                return;
            }
            string dimPrefix = hasDim ? Str(dimNode, "style_prefix", "SLDDIMSTYLE") : "SLDDIMSTYLE";
            string targetTsName = hasDim ? Str(dimNode, "text_style", null) : null;
            object templateNode = null;
            string templateDefault = null, templateDefaultText = null;
            if (spec.TryGetValue("template_styles", out templateNode))
            {
                templateDefault = Str(templateNode, "default_dim_style", null);
                templateDefaultText = Str(templateNode, "default_text_style", null);
            }
            // 未配置时回退到模板默认样式（线性标注 / Standard），与之前 Python 版一致；显式 auto 仍为自动。
            string cfgDimRaw = hasDim ? Str(dimNode, "default_dim_style", null) : null;
            string cfgDim = string.IsNullOrEmpty(cfgDimRaw)
                ? (string.IsNullOrEmpty(templateDefault) ? "auto" : templateDefault.Trim())
                : cfgDimRaw.Trim();
            string cfgTextRaw = hasDim ? Str(dimNode, "default_text_style", null) : null;
            string cfgText = string.IsNullOrEmpty(cfgTextRaw)
                ? (string.IsNullOrEmpty(templateDefaultText) ? "Standard" : templateDefaultText.Trim())
                : cfgTextRaw.Trim();
            string cfgNormNames = hasDim ? (Str(dimNode, "normalize_dim_styles", "Standard,ISO-25") ?? "") : "Standard,ISO-25";
            bool syncStd = !hasDim || Bool(dimNode, "sync_standard_text_style", true);
            TextStyle targetText = FindTextStyle(doc, targetTsName);
            if (targetText == null && h != null && !string.IsNullOrEmpty(h.CurrentTextStyleName))
                targetText = FindTextStyle(doc, h.CurrentTextStyleName);
            if (targetText == null) targetText = FindTextStyle(doc, "Standard");

            var names = new List<string>();
            if (h != null && !string.IsNullOrEmpty(h.CurrentDimensionStyleName)) names.Add(h.CurrentDimensionStyleName);
            if (!string.IsNullOrEmpty(templateDefault)) names.Add(templateDefault);
            if (!string.IsNullOrEmpty(cfgNormNames))
            {
                foreach (string part in cfgNormNames.Split(new char[] { ',', ';', '，', '；' }))
                {
                    string nm = part.Trim();
                    if (nm.Length > 0) names.Add(nm);
                }
            }

            var done = new HashSet<DimensionStyle>();
            int normalized = 0;
            foreach (string nm in names)
            {
                DimensionStyle ds = FindDimStyle(doc, nm);
                if (ds == null || !done.Add(ds)) continue;
                try
                {
                    ApplyDimSpec(doc, spec, dimNode, ds, scale, stats);
                    if (targetText != null) ds.Style = targetText;
                    normalized++;
                }
                catch (Exception) { }
            }

            int stdSynced = 0;
            TextStyle std = FindTextStyle(doc, "Standard");
            if (syncStd && std != null && targetText != null && !ReferenceEquals(std, targetText))
            {
                try
                {
                    if (!string.Equals(std.Filename ?? "", targetText.Filename ?? "", StringComparison.OrdinalIgnoreCase))
                    { std.Filename = targetText.Filename ?? ""; stdSynced++; }
                    if (!string.Equals(std.BigFontFilename ?? "", targetText.BigFontFilename ?? "", StringComparison.OrdinalIgnoreCase))
                    { std.BigFontFilename = targetText.BigFontFilename ?? ""; stdSynced++; }
                    if (std.Width > 0 && targetText.Width > 0 && Math.Abs(std.Width - targetText.Width) > 1e-6)
                    { std.Width = targetText.Width; stdSynced++; }
                    if (Math.Abs(std.ObliqueAngle - targetText.ObliqueAngle) > 1e-6)
                    { std.ObliqueAngle = targetText.ObliqueAngle; stdSynced++; }
                }
                catch (Exception) { }
            }

            string chosenDim = null;
            if (!string.IsNullOrEmpty(cfgDim) && !string.Equals(cfgDim, "auto", StringComparison.OrdinalIgnoreCase))
            {
                DimensionStyle explicitDs = FindDimStyle(doc, cfgDim);
                if (explicitDs != null) chosenDim = explicitDs.Name;
            }
            DimensionStyle dominant = FindDominantDimensionStyle(doc, dimPrefix);
            if (dominant != null && !done.Contains(dominant))
            {
                // 主导样式也统一到配置的文字样式/规格，避免个别 SLDDIMSTYLE 仍引用 STANDARD/其它样式。
                try
                {
                    ApplyDimSpec(doc, spec, dimNode, dominant, scale, stats);
                    if (targetText != null) dominant.Style = targetText;
                    done.Add(dominant);
                }
                catch (Exception) { }
            }
            if (string.IsNullOrEmpty(chosenDim) && dominant != null) chosenDim = dominant.Name;
            if (string.IsNullOrEmpty(chosenDim) && !string.IsNullOrEmpty(templateDefault))
            {
                DimensionStyle tplDs = FindDimStyle(doc, templateDefault);
                if (tplDs != null) chosenDim = tplDs.Name;
            }
            if (string.IsNullOrEmpty(chosenDim) && h != null) chosenDim = h.CurrentDimensionStyleName;

            TextStyle chosenText = null;
            if (!string.IsNullOrEmpty(cfgText) && !string.Equals(cfgText, "auto", StringComparison.OrdinalIgnoreCase))
                chosenText = FindTextStyle(doc, cfgText);
            if (chosenText == null)
            {
                // 自动：当前文字样式保持 STANDARD（已同步为目标字体）；若无 STANDARD 则指向目标样式。
                if (std != null && !ReferenceEquals(std, targetText)) chosenText = std;
                else if (std == null) chosenText = targetText;
                else chosenText = std;
            }

            if (h != null)
            {
                try
                {
                    if (!string.IsNullOrEmpty(chosenDim)) h.CurrentDimensionStyleName = chosenDim;
                    if (chosenText != null) h.CurrentTextStyleName = chosenText.Name;
                }
                catch (Exception) { }
            }
            stats.Append("default_dimstyle=").Append(chosenDim ?? "").Append(";default_dimstyles=")
                 .Append(normalized.ToString(CultureInfo.InvariantCulture))
                 .Append(";default_text_style=").Append(chosenText == null ? "" : chosenText.Name)
                 .Append(";default_text_synced=").Append(stdSynced.ToString(CultureInfo.InvariantCulture))
                 .Append(";dim_text_style=").Append(targetText == null ? "" : targetText.Name)
                 .Append(";cfg_default_dim=").Append(cfgDim)
                 .Append(";cfg_default_text=").Append(cfgText)
                 .Append(";cfg_norm=").Append(cfgNormNames)
                 .Append(";cfg_sync_std=").Append(syncStd ? "true" : "false").Append(";");
        }

        private static bool HasKey(object def, string key)
        {
            return AsDict(def).ContainsKey(key);
        }

        private static BlockRecord FindBlockRecord(CadDocument doc, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (BlockRecord br in doc.BlockRecords)
                if (string.Equals(br.Name, name, StringComparison.OrdinalIgnoreCase)) return br;
            return null;
        }

        private static Color BlockColor(int idx)
        {
            if (idx == 256) return Color.ByLayer;
            if (idx == 0) return Color.ByBlock;
            return IndexColor(idx);
        }

        private static LineWeightType DimWeightFromCode(int code)
        {
            if (code == -1) return LineWeightType.ByLayer;
            if (code == -2) return LineWeightType.ByBlock;
            if (code == -3) return LineWeightType.Default;
            if (code <= 0) return LineWeightType.ByLayer;
            return WeightFromMm(code / 100.0);
        }

        // 模板自定义箭头块（_Open30/_Oblique 等）缺失时按模板几何补建，避免标注样式引用不存在块。
        private static void EnsureTemplateArrowBlocks(CadDocument doc, object templateNode, StringBuilder stats)
        {
            object[] defs = ToolsJson.Array(templateNode, "arrow_blocks");
            int created = 0;
            foreach (object def in defs)
            {
                string name = Str(def, "name", null);
                if (string.IsNullOrEmpty(name) || FindBlockRecord(doc, name) != null) continue;
                try
                {
                    var rec = new BlockRecord(name);
                    doc.BlockRecords.Add(rec);
                    double bx = 0, by = 0, bz = 0;
                    object[] baseArr = HasKey(def, "base") ? AsDict(def)["base"] as object[] : null;
                    if (baseArr != null && baseArr.Length >= 2)
                    {
                        bx = Convert.ToDouble(baseArr[0], CultureInfo.InvariantCulture);
                        by = Convert.ToDouble(baseArr[1], CultureInfo.InvariantCulture);
                        if (baseArr.Length > 2) bz = Convert.ToDouble(baseArr[2], CultureInfo.InvariantCulture);
                    }
                    try
                    {
                        ACadSharp.Blocks.Block block = rec.BlockEntity;
                        if (block != null) block.BasePoint = new CSMath.XYZ(bx, by, bz);
                    }
                    catch (Exception) { }
                    Layer layer0 = null;
                    try { layer0 = doc.Layers["0"]; } catch (Exception) { }
                    foreach (object ent in ToolsJson.Array(def, "entities"))
                    {
                        if (!string.Equals(Str(ent, "type", ""), "LINE", StringComparison.OrdinalIgnoreCase)) continue;
                        object[] s = HasKey(ent, "start") ? AsDict(ent)["start"] as object[] : null;
                        object[] e = HasKey(ent, "end") ? AsDict(ent)["end"] as object[] : null;
                        if (s == null || e == null || s.Length < 2 || e.Length < 2) continue;
                        var line = new Line();
                        line.StartPoint = new CSMath.XYZ(
                            Convert.ToDouble(s[0], CultureInfo.InvariantCulture),
                            Convert.ToDouble(s[1], CultureInfo.InvariantCulture),
                            s.Length > 2 ? Convert.ToDouble(s[2], CultureInfo.InvariantCulture) : 0.0);
                        line.EndPoint = new CSMath.XYZ(
                            Convert.ToDouble(e[0], CultureInfo.InvariantCulture),
                            Convert.ToDouble(e[1], CultureInfo.InvariantCulture),
                            e.Length > 2 ? Convert.ToDouble(e[2], CultureInfo.InvariantCulture) : 0.0);
                        if (layer0 != null) line.Layer = layer0;
                        try { line.Color = BlockColor(Int(ent, "color", 256)); } catch (Exception) { }
                        rec.Entities.Add(line);
                    }
                    created++;
                }
                catch (Exception exc) { ToolConfig.LogError("创建模板箭头块失败：" + name, exc); }
            }
            stats.Append("arrow_blocks=").Append(created.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        private static void SetDimBlock(CadDocument doc, object def, DimensionStyle style, string key, int slot)
        {
            if (!HasKey(def, key)) return;
            string name = Str(def, key, "");
            BlockRecord br = string.IsNullOrEmpty(name) ? null : FindBlockRecord(doc, name);
            try
            {
                if (slot == 0) style.ArrowBlock = br;
                else if (slot == 1) style.DimArrow1 = br;
                else if (slot == 2) style.DimArrow2 = br;
                else style.LeaderArrow = br;
            }
            catch (Exception) { }
        }

        // 按模板标注样式（DXF 键）写全 ACadSharp DimensionStyle 属性（复刻 Python 版通用属性复制）。
        private static void ApplyTemplateDimFields(CadDocument doc, object def, DimensionStyle style)
        {
            double dv;
            int iv;
            string sv;
            dv = Num(def, "dimasz", double.NaN); if (!double.IsNaN(dv)) style.ArrowSize = dv;
            dv = Num(def, "dimcen", double.NaN); if (!double.IsNaN(dv)) style.CenterMarkSize = dv;
            iv = Int(def, "dimdec", int.MinValue); if (iv != int.MinValue) style.DecimalPlaces = (short)iv;
            sv = Str(def, "dimdsep", null); if (!string.IsNullOrEmpty(sv)) style.DecimalSeparator = sv[0];
            dv = Num(def, "dimdle", double.NaN); if (!double.IsNaN(dv)) style.DimensionLineExtension = dv;
            dv = Num(def, "dimgap", double.NaN); if (!double.IsNaN(dv)) style.DimensionLineGap = dv;
            dv = Num(def, "dimdli", double.NaN); if (!double.IsNaN(dv)) style.DimensionLineIncrement = dv;
            dv = Num(def, "dimexe", double.NaN); if (!double.IsNaN(dv)) style.ExtensionLineExtension = dv;
            dv = Num(def, "dimexo", double.NaN); if (!double.IsNaN(dv)) style.ExtensionLineOffset = dv;
            dv = Num(def, "dimlfac", double.NaN); if (!double.IsNaN(dv)) style.LinearScaleFactor = dv;
            dv = Num(def, "dimrnd", double.NaN); if (!double.IsNaN(dv)) style.Rounding = dv;
            dv = Num(def, "dimtp", double.NaN); if (!double.IsNaN(dv)) style.PlusTolerance = dv;
            dv = Num(def, "dimtm", double.NaN); if (!double.IsNaN(dv)) style.MinusTolerance = dv;
            dv = Num(def, "dimtvp", double.NaN); if (!double.IsNaN(dv)) style.TextVerticalPosition = dv;
            dv = Num(def, "dimtsz", double.NaN); if (!double.IsNaN(dv)) style.TickSize = dv;
            dv = Num(def, "dimtfac", double.NaN); if (!double.IsNaN(dv)) style.ToleranceScaleFactor = dv;
            dv = Num(def, "dimaltf", double.NaN); if (!double.IsNaN(dv)) style.AlternateUnitScaleFactor = dv;
            dv = Num(def, "dimaltrnd", double.NaN); if (!double.IsNaN(dv)) style.AlternateUnitRounding = dv;
            dv = Num(def, "dimfxl", double.NaN); if (!double.IsNaN(dv)) style.FixedExtensionLineLength = dv;
            dv = Num(def, "dimjogang", double.NaN); if (!double.IsNaN(dv)) style.JoggedRadiusDimensionTransverseSegmentAngle = dv * Math.PI / 180.0;
            iv = Int(def, "dimadec", int.MinValue); if (iv != int.MinValue) style.AngularDecimalPlaces = (short)iv;
            iv = Int(def, "dimtdec", int.MinValue); if (iv != int.MinValue) style.ToleranceDecimalPlaces = (short)iv;
            iv = Int(def, "dimaltd", int.MinValue); if (iv != int.MinValue) style.AlternateUnitDecimalPlaces = (short)iv;
            iv = Int(def, "dimalttd", int.MinValue); if (iv != int.MinValue) style.AlternateUnitToleranceDecimalPlaces = (short)iv;
            if (HasKey(def, "dimtol")) style.GenerateTolerances = Int(def, "dimtol", 0) != 0;
            if (HasKey(def, "dimlim")) style.LimitsGeneration = Int(def, "dimlim", 0) != 0;
            if (HasKey(def, "dimsah")) style.SeparateArrowBlocks = Int(def, "dimsah", 0) != 0;
            if (HasKey(def, "dimtih")) style.TextInsideHorizontal = Int(def, "dimtih", 0) != 0;
            if (HasKey(def, "dimtoh")) style.TextOutsideHorizontal = Int(def, "dimtoh", 0) != 0;
            if (HasKey(def, "dimtix")) style.TextInsideExtensions = Int(def, "dimtix", 0) != 0;
            if (HasKey(def, "dimsd1")) style.SuppressFirstDimensionLine = Int(def, "dimsd1", 0) != 0;
            if (HasKey(def, "dimsd2")) style.SuppressSecondDimensionLine = Int(def, "dimsd2", 0) != 0;
            if (HasKey(def, "dimse1")) style.SuppressFirstExtensionLine = Int(def, "dimse1", 0) != 0;
            if (HasKey(def, "dimse2")) style.SuppressSecondExtensionLine = Int(def, "dimse2", 0) != 0;
            if (HasKey(def, "dimsoxd")) style.SuppressOutsideExtensions = Int(def, "dimsoxd", 0) != 0;
            if (HasKey(def, "dimfxlon")) style.IsExtensionLineLengthFixed = Int(def, "dimfxlon", 0) != 0;
            if (HasKey(def, "dimupt")) style.CursorUpdate = Int(def, "dimupt", 0) != 0;
            if (HasKey(def, "dimalt")) style.AlternateUnitDimensioning = Int(def, "dimalt", 0) != 0;
            if (HasKey(def, "dimlunit")) style.LinearUnitFormat = (LinearUnitFormat)Int(def, "dimlunit", 2);
            if (HasKey(def, "dimzin")) style.ZeroHandling = ZeroFromInt(Int(def, "dimzin", 8));
            if (HasKey(def, "dimazin")) style.AngularZeroHandling = (AngularZeroHandling)Int(def, "dimazin", 0);
            if (HasKey(def, "dimtzin")) style.ToleranceZeroHandling = ZeroFromInt(Int(def, "dimtzin", 0));
            if (HasKey(def, "dimaltz")) style.AlternateUnitZeroHandling = ZeroFromInt(Int(def, "dimaltz", 0));
            if (HasKey(def, "dimalttz")) style.AlternateUnitToleranceZeroHandling = ZeroFromInt(Int(def, "dimalttz", 0));
            if (HasKey(def, "dimaltu")) style.AlternateUnitFormat = (LinearUnitFormat)Int(def, "dimaltu", 2);
            if (HasKey(def, "dimaunit")) style.AngularUnit = (AngularUnitFormat)Int(def, "dimaunit", 0);
            if (HasKey(def, "dimfrac")) style.FractionFormat = (FractionFormat)Int(def, "dimfrac", 0);
            if (HasKey(def, "dimatfit")) style.DimensionTextArrowFit = (TextArrowFitType)Int(def, "dimatfit", 3);
            if (HasKey(def, "dimtad")) style.TextVerticalAlignment = (DimensionTextVerticalAlignment)Int(def, "dimtad", 1);
            if (HasKey(def, "dimjust")) style.TextHorizontalAlignment = (DimensionTextHorizontalAlignment)Int(def, "dimjust", 0);
            if (HasKey(def, "dimtmove")) style.TextMovement = (TextMovement)Int(def, "dimtmove", 0);
            if (HasKey(def, "dimtolj")) style.ToleranceAlignment = (ToleranceAlignment)Int(def, "dimtolj", 0);
            if (HasKey(def, "dimarcsym")) style.ArcLengthSymbolPosition = (ArcLengthSymbolPosition)Int(def, "dimarcsym", 0);
            if (HasKey(def, "dimtfill")) style.TextBackgroundFillMode = (DimensionTextBackgroundFillMode)Int(def, "dimtfill", 0);
            if (HasKey(def, "dimtfillclr")) style.TextBackgroundColor = BlockColor(Int(def, "dimtfillclr", 0));
            if (HasKey(def, "dimlwd")) style.DimensionLineWeight = DimWeightFromCode(Int(def, "dimlwd", -1));
            if (HasKey(def, "dimlwe")) style.ExtensionLineWeight = DimWeightFromCode(Int(def, "dimlwe", -1));
            sv = Str(def, "dimpost", null); if (sv != null) style.PostFix = sv;
            sv = Str(def, "dimapost", null); if (sv != null) style.AlternateDimensioningSuffix = sv;
            sv = Str(def, "dimtxsty", null);
            if (!string.IsNullOrEmpty(sv))
            {
                TextStyle ts = FindTextStyle(doc, sv);
                if (ts != null) style.Style = ts;
            }
            SetDimBlock(doc, def, style, "dimblk", 0);
            SetDimBlock(doc, def, style, "dimblk1", 1);
            SetDimBlock(doc, def, style, "dimblk2", 2);
            SetDimBlock(doc, def, style, "dimldrblk", 3);
        }

        // 模板标注样式写入（复刻 polish_dwg.py apply_template_styles 3) 步）：
        // 同名样式更新、缺失样式补建（线性标注/直径标注等），并统一套用图纸比例/纸面字高/颜色规则。
        private static void ApplyTemplateDimStyles(CadDocument doc, object spec, double scale, StringBuilder stats)
        {
            object templateNode;
            if (!AsDict(spec).TryGetValue("template_styles", out templateNode)) return;
            object[] defs = ToolsJson.Array(templateNode, "dim_styles");
            object dimNode = null;
            AsDict(spec).TryGetValue("dim", out dimNode);
            bool syncScale = Bool(templateNode, "sync_dimscale_to_sheet", true);
            double paperLetter = dimNode != null ? Num(dimNode, "text_height", 3.5) : 3.5;
            if (paperLetter <= 0) paperLetter = 3.5;
            bool fixedColor = dimNode == null || string.Equals(Str(dimNode, "color_mode", "fixed"), "fixed", StringComparison.OrdinalIgnoreCase);
            int textColor = dimNode != null ? Int(dimNode, "text_color", 2) : 2;
            char dsepCfg = DecimalSeparatorFromConfig(dimNode, '\0');
            EnsureTemplateArrowBlocks(doc, templateNode, stats);
            int changed = 0, created = 0;
            foreach (object def in defs)
            {
                string name = Str(def, "name", null);
                if (string.IsNullOrEmpty(name)) continue;
                DimensionStyle style = FindDimStyle(doc, name);
                try
                {
                    if (style == null)
                    {
                        style = new DimensionStyle(name);
                        doc.DimensionStyles.Add(style);
                        created++;
                    }
                    ApplyTemplateDimFields(doc, def, style);
                    if (syncScale && scale > 0)
                    {
                        style.ScaleFactor = scale;
                        style.TextHeight = paperLetter;
                    }
                    if (dsepCfg != '\0') style.DecimalSeparator = dsepCfg;
                    if (dimNode != null && Bool(dimNode, "force_horizontal_dim_text", false))
                    {
                        style.TextInsideHorizontal = true;
                        style.TextOutsideHorizontal = true;
                    }
                    style.DimensionLineColor = Color.ByLayer;
                    style.ExtensionLineColor = Color.ByLayer;
                    style.TextColor = fixedColor ? IndexColor(textColor) : Color.ByLayer;
                    changed++;
                }
                catch (Exception exc) { ToolConfig.LogError("写模板标注样式失败：" + name, exc); }
            }
            stats.Append("templatedims=").Append(changed.ToString(CultureInfo.InvariantCulture))
                 .Append(";templatedims_created=").Append(created.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 重复实体清理（复刻 polish_dwg.py dedupe_annotation_entities）：
        // 只清理标注/引线层上的完全重复副本（SW 包装块拆分残留），其它层允许重叠图线。
        private static string EntitySignature(Entity e)
        {
            string layer = LayerName(e);
            string col = e.Color.Index.ToString(CultureInfo.InvariantCulture);
            string lt = LineTypeName(e);
            object p;
            Line line = e as Line;
            if (line != null)
                return "LINE|" + layer + "|" + col + "|" + lt + "|" + Pt(line.StartPoint) + "|" + Pt(line.EndPoint);
            Circle circle = e as Circle;
            if (circle != null)
                return "CIRCLE|" + layer + "|" + col + "|" + lt + "|" + Pt(circle.Center) + "|" + R(circle.Radius);
            Arc arc = e as Arc;
            if (arc != null)
                return "ARC|" + layer + "|" + col + "|" + lt + "|" + Pt(arc.Center) + "|" + R(arc.Radius) + "|" + R(arc.StartAngle) + "|" + R(arc.EndAngle);
            MText mt = e as MText;
            if (mt != null)
                return "MTEXT|" + layer + "|" + col + "|" + lt + "|" + (mt.Value ?? "") + "|" + Pt(mt.InsertPoint) + "|" + R(mt.Height);
            TextEntity te = e as TextEntity;
            if (te != null)
            {
                p = Prop(te, "InsertPoint");
                string ptStr = p == null ? "?" : PtFromObject(p);
                return "TEXT|" + layer + "|" + col + "|" + lt + "|" + (te.Value ?? "") + "|" + ptStr + "|" + R(te.Height);
            }
            return null;
        }
        private static string Pt(CSMath.XYZ p)
        {
            if (p == null) return "?";
            return p.X.ToString("0.00", CultureInfo.InvariantCulture) + "," + p.Y.ToString("0.00", CultureInfo.InvariantCulture);
        }
        private static string PtFromObject(object p)
        {
            if (p == null) return "?";
            object x = Prop(p, "X"), y = Prop(p, "Y");
            if (x == null || y == null) return "?";
            double dx, dy;
            try { dx = Convert.ToDouble(x, CultureInfo.InvariantCulture); dy = Convert.ToDouble(y, CultureInfo.InvariantCulture); }
            catch (Exception) { return "?"; }
            return dx.ToString("0.00", CultureInfo.InvariantCulture) + "," + dy.ToString("0.00", CultureInfo.InvariantCulture);
        }
        private static string R(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }

        private static void DedupeAnnotationEntities(CadDocument doc, object spec, StringBuilder stats)
        {
            if (!Bool(spec, "dedupe_annotation_entities", true)) return;
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var doomed = new List<Entity>();
            foreach (Entity e in doc.Entities)
            {
                string layer = LayerName(e);
                if (!string.Equals(layer, LayerDim, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(layer, LayerLeader, StringComparison.OrdinalIgnoreCase)) continue;
                string sig = EntitySignature(e);
                if (sig == null) continue;
                if (!seen.Add(sig)) doomed.Add(e);
            }
            foreach (Entity e in doomed) { try { doc.Entities.Remove(e); } catch (Exception) { } }
            stats.Append("dup_removed=").Append(doomed.Count.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 图纸比例与当前标注变量（复刻 polish_dwg.py apply_drawing_scale_vars）：
        // 写 header，保证 AutoCAD 手工标注字高/比例与 SW 一致；DIMTXT 是纸面字高，DIMSCALE 会再乘一次。
        private static void ApplyDrawingScaleVars(CadDocument doc, object spec, object dimNode, double scale, StringBuilder stats)
        {
            if (scale <= 0 || dimNode == null) return;
            ACadSharp.Header.CadHeader h = doc.Header;
            if (h == null) return;
            int changed = 0;
            try
            {
                double paperLetter = Num(dimNode, "text_height", 3.5);
                h.DimensionScaleFactor = scale;
                h.LineTypeScale = scale;
                h.CurrentEntityLinetypeScale = 1.0;
                h.DimensionTextHeight = paperLetter;
                h.TextHeightDefault = paperLetter * scale;
                h.DimensionArrowSize = 3.0;
                h.DimensionDecimalPlaces = (short)Int(dimNode, "decimals", 2);
                h.DimensionZeroHandling = ZeroFromInt(Int(dimNode, "zero_suppress", 10));
                h.DimensionLinearUnitFormat = (LinearUnitFormat)Int(dimNode, "linear_unit", 2);
                h.DimensionDecimalSeparator = DecimalSeparatorFromConfig(dimNode, '.');
                bool fixedColor = string.Equals(Str(dimNode, "color_mode", "bylayer"), "fixed", StringComparison.OrdinalIgnoreCase);
                Color byLayer = Color.ByLayer;
                h.DimensionLineColor = byLayer;
                h.DimensionExtensionLineColor = byLayer;
                h.DimensionTextColor = fixedColor ? IndexColor(Int(dimNode, "text_color", 2)) : byLayer;
                changed++;
            }
            catch (Exception exc)
            {
                ToolConfig.LogError("写 DIMSCALE/LTSCALE header 变量失败:", exc);
            }
            // 当前标注/文字样式指向模板默认样式。
            string templateDefaultDim = null;
            try
            {
                object templateNode;
                if (AsDict(spec).TryGetValue("template_styles", out templateNode))
                {
                    string dimStyle = Str(templateNode, "default_dim_style", null);
                    templateDefaultDim = dimStyle;
                    if (!string.IsNullOrEmpty(dimStyle))
                        foreach (DimensionStyle ds in doc.DimensionStyles)
                            if (string.Equals(ds.Name, dimStyle, StringComparison.OrdinalIgnoreCase))
                            { h.CurrentDimensionStyleName = ds.Name; changed++; break; }
                    string textStyle = Str(templateNode, "default_text_style", null);
                    if (!string.IsNullOrEmpty(textStyle))
                        foreach (TextStyle ts in doc.TextStyles)
                            if (string.Equals(ts.Name, textStyle, StringComparison.OrdinalIgnoreCase))
                            { h.CurrentTextStyleName = ts.Name; changed++; break; }
                }
            }
            catch (Exception) { }
            // 全部标注样式的文字样式统一到配置 dim.text_style（复刻 Python 版 dim_txsty_aligned）。
            try
            {
                string wantTxStyle = Str(dimNode, "text_style", null);
                TextStyle targetTx = FindTextStyle(doc, wantTxStyle);
                if (targetTx != null)
                {
                    int aligned = 0;
                    foreach (DimensionStyle ds in doc.DimensionStyles)
                    {
                        try
                        {
                            if (!ReferenceEquals(ds.Style, targetTx)) { ds.Style = targetTx; aligned++; }
                        }
                        catch (Exception) { }
                    }
                    stats.Append("dim_txsty_aligned=").Append(aligned.ToString(CultureInfo.InvariantCulture)).Append(";");
                }
            }
            catch (Exception) { }
            // 当前标注变量 $DIM* 逐个对齐到模板默认标注样式最终值（复刻 Python 版 sync_current_dim_vars）。
            SyncCurrentDimVars(doc, spec, templateDefaultDim, stats);
            stats.Append("dimscale_vars=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        // 复刻 polish_dwg.py sync_current_dim_vars：把当前标注样式（模板默认“线性标注”）的最终参数
        // 反射同步到 header $DIM* 变量，保证 AutoCAD 手工新建标注与模板样式/已有标注一致。
        private static void SyncCurrentDimVars(CadDocument doc, object spec, string defaultDimName, StringBuilder stats)
        {
            ACadSharp.Header.CadHeader h = doc.Header;
            if (h == null) return;
            string activeName = defaultDimName;
            if (string.IsNullOrEmpty(activeName) && !string.IsNullOrEmpty(h.CurrentDimensionStyleName))
                activeName = h.CurrentDimensionStyleName;
            DimensionStyle target = FindDimStyle(doc, activeName);
            if (target == null)
            {
                stats.Append("dim_vars_synced=0;dim_vars_style=;");
                return;
            }
            try { h.CurrentDimensionStyleName = target.Name; } catch (Exception) { }
            if (target.Style != null)
            {
                try { h.DimensionTextStyleName = target.Style.Name; } catch (Exception) { }
            }
            var hProps = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (PropertyInfo hp in typeof(ACadSharp.Header.CadHeader).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (hp.CanWrite && hp.GetIndexParameters().Length == 0) hProps[hp.Name] = hp;
            int synced = 0;
            foreach (PropertyInfo sp in typeof(DimensionStyle).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!sp.CanRead || !sp.CanWrite || sp.GetIndexParameters().Length > 0) continue;
                string n = sp.Name;
                if (n == "Name" || n == "Handle" || n == "Owner" || n == "Document" || n == "ExtendedData" ||
                    n == "XDictionary" || n == "Reactors" || n == "Flags" || n == "ObjectName" || n == "Style") continue;
                try
                {
                    object value = sp.GetValue(target, null);
                    if (n == "ArrowBlock" || n == "DimArrow1" || n == "DimArrow2" || n == "LeaderArrow")
                    {
                        string hn = n == "ArrowBlock" ? "DimensionBlockName" : n == "DimArrow1" ? "DimensionBlockNameFirst" :
                                    n == "DimArrow2" ? "DimensionBlockNameSecond" : "ArrowBlockName";
                        PropertyInfo bp;
                        if (!hProps.TryGetValue(hn, out bp)) continue;
                        bp.SetValue(h, value == null ? "" : (((BlockRecord)value).Name ?? ""), null);
                        synced++;
                        continue;
                    }
                    PropertyInfo hp;
                    if (!hProps.TryGetValue("Dimension" + n, out hp) && !hProps.TryGetValue(n, out hp)) continue;
                    if (value != null && !hp.PropertyType.IsInstanceOfType(value)) continue;
                    if (value == null && hp.PropertyType.IsValueType) continue;
                    hp.SetValue(h, value, null);
                    synced++;
                }
                catch (Exception) { }
            }
            stats.Append("dim_vars_synced=").Append(synced.ToString(CultureInfo.InvariantCulture))
                 .Append(";dim_vars_style=").Append(target.Name).Append(";");
        }

        // 复刻 polish_dwg.py sync_dimstyles_to_sheet_scale：把 SW 原生 SLDDIMSTYLE* 的外观字段
        // 统一到模板默认标注样式（线性标注），保留各样式测量语义字段（比例/公差/前后缀等），
        // 避免 dimscale 二次放大导致箭头/间隙等与手工默认标注不一致。
        private static void SyncDimStylesToSheetScale(CadDocument doc, object spec, object dimNode, double scale, StringBuilder stats)
        {
            object templateNode = null;
            AsDict(spec).TryGetValue("template_styles", out templateNode);
            string activeName = templateNode != null ? Str(templateNode, "default_dim_style", null) : null;
            if (string.IsNullOrEmpty(activeName)) activeName = "线性标注";
            DimensionStyle target = FindDimStyle(doc, activeName);
            string prefix = dimNode != null ? Str(dimNode, "style_prefix", "SLDDIMSTYLE") : "SLDDIMSTYLE";
            if (target == null)
            {
                stats.Append("dimstyle_normalized=0;dimstyle_normalize_style=;");
                return;
            }
            var skip = new HashSet<string>(StringComparer.Ordinal)
            {
                "Name", "Handle", "Owner", "Document", "ExtendedData", "XDictionary", "Reactors", "Flags",
                "ObjectName", "ScaleFactor",
                "LinearScaleFactor", "GenerateTolerances", "LimitsGeneration", "PlusTolerance", "MinusTolerance",
                "ToleranceDecimalPlaces", "ToleranceAlignment", "AlternateUnitDimensioning", "AlternateUnitScaleFactor",
                "AlternateUnitDecimalPlaces", "AlternateUnitFormat", "AlternateUnitRounding", "AlternateUnitZeroHandling",
                "AlternateUnitToleranceZeroHandling", "AlternateUnitToleranceDecimalPlaces", "PostFix",
                "AlternateDimensioningSuffix", "AngularUnit", "ArcLengthSymbolPosition"
            };
            var copies = new List<KeyValuePair<PropertyInfo, object>>();
            foreach (PropertyInfo sp in typeof(DimensionStyle).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!sp.CanRead || !sp.CanWrite || sp.GetIndexParameters().Length > 0) continue;
                if (skip.Contains(sp.Name)) continue;
                try { copies.Add(new KeyValuePair<PropertyInfo, object>(sp, sp.GetValue(target, null))); }
                catch (Exception) { }
            }
            int normalized = 0;
            foreach (DimensionStyle ds in doc.DimensionStyles)
            {
                if (ReferenceEquals(ds, target)) continue;
                if (string.IsNullOrEmpty(prefix) || !ds.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (ds.Name.EndsWith("_LDR", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    foreach (var kv in copies)
                    {
                        try
                        {
                            if (kv.Value != null && !kv.Key.PropertyType.IsInstanceOfType(kv.Value)) continue;
                            if (kv.Value == null && kv.Key.PropertyType.IsValueType) continue;
                            kv.Key.SetValue(ds, kv.Value, null);
                        }
                        catch (Exception) { }
                    }
                    ds.ScaleFactor = scale > 0 ? scale : target.ScaleFactor;
                    normalized++;
                }
                catch (Exception) { }
            }
            stats.Append("dimstyle_normalized=").Append(normalized.ToString(CultureInfo.InvariantCulture))
                 .Append(";dimstyle_normalize_style=").Append(target.Name).Append(";");
        }

        // 模板文字样式写入（复刻 polish_dwg.py apply_template_styles 2) 步）：
        // 同名（大小写不敏感）更新，缺失样式补建；TrueType 模式下 Standard/仿宋/TemplText 强制为配置字体。
        private static void ApplyTemplateTextStyles(CadDocument doc, object spec, StringBuilder stats)
        {
            object templateNode;
            if (!AsDict(spec).TryGetValue("template_styles", out templateNode)) return;
            object[] defs = ToolsJson.Array(templateNode, "text_styles");
            int changed = 0, created = 0;
            foreach (object def in defs)
            {
                string name = Str(def, "name", null);
                if (string.IsNullOrEmpty(name)) continue;
                TextStyle style = FindTextStyle(doc, name);
                try
                {
                    if (style == null)
                    {
                        style = new TextStyle(name);
                        doc.TextStyles.Add(style);
                        created++;
                    }
                    double h = Num(def, "height", -1);
                    if (h >= 0) style.Height = h;
                    double w = Num(def, "width", -1);
                    if (w > 0) style.Width = w;
                    double obl = Num(def, "oblique", -1);
                    if (obl >= 0) style.ObliqueAngle = obl;
                    string fontFile = Str(def, "font", null);
                    if (fontFile != null) style.Filename = fontFile;
                    string bigFont = Str(def, "bigfont", null);
                    if (bigFont != null) style.BigFontFilename = bigFont;
                    changed++;
                }
                catch (Exception exc) { ToolConfig.LogError("写模板文字样式失败：" + name, exc); }
            }
            int forced = 0;
            try
            {
                object textNode = null;
                AsDict(spec).TryGetValue("text", out textNode);
                string fontKind = textNode != null ? Str(textNode, "font_kind", "ttf") : "ttf";
                string fontFile = textNode != null ? Str(textNode, "font_file", "") : "";
                if (string.Equals(fontKind, "ttf", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(fontFile))
                {
                    foreach (string nm in new string[] { "Standard", "仿宋", "TemplText" })
                    {
                        TextStyle st = FindTextStyle(doc, nm);
                        if (st == null) continue;
                        try
                        {
                            if (!string.Equals(st.Filename ?? "", fontFile, StringComparison.OrdinalIgnoreCase) ||
                                !string.IsNullOrEmpty(st.BigFontFilename))
                            {
                                st.Filename = fontFile;
                                st.BigFontFilename = "";
                                forced++;
                            }
                        }
                        catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
            stats.Append("template_textstyles=").Append(changed.ToString(CultureInfo.InvariantCulture))
                 .Append(";template_textstyles_created=").Append(created.ToString(CultureInfo.InvariantCulture))
                 .Append(";template_text_forced=").Append(forced.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        private static void ApplyTableStyles(CadDocument doc, object spec, StringBuilder stats)
        {
            object templateNode;
            if (!AsDict(spec).TryGetValue("template_styles", out templateNode)) return;
            object[] defs = ToolsJson.Array(templateNode, "table_styles");
            int changed = 0;
            foreach (object def in defs)
            {
                string name = Str(def, "name", null);
                if (string.IsNullOrEmpty(name)) continue;
                TableStyle style = null;
                foreach (TableStyle item in doc.TableStyles)
                {
                    if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(item.Description, name, StringComparison.OrdinalIgnoreCase))
                    {
                        style = item;
                        break;
                    }
                }
                if (style == null)
                {
                    foreach (TableStyle item in doc.TableStyles) { style = item; break; }
                }
                if (style == null) continue;
                style.Description = name;
                int direction = Int(def, "direction", 0);
                style.FlowDirection = (TableFlowDirectionType)direction;
                object[] margins = ToolsJson.Array(def, "margins");
                if (margins.Length > 0) style.HorizontalCellMargin = ToolsJson.Num(margins[0], "value", 1.5);
                if (margins.Length > 1) style.VerticalCellMargin = ToolsJson.Num(margins[1], "value", 1.5);
                changed++;
            }
            stats.Append("tablestyles=").Append(changed.ToString(CultureInfo.InvariantCulture)).Append(";");
        }

        public static Result Process(string targetPath, string specJson)
        {
            Result result = new Result();
            result.Stats = "";
            if (string.IsNullOrEmpty(targetPath) || !File.Exists(targetPath))
            {
                result.Message = "DWG 不存在：" + targetPath;
                return result;
            }
            object specObject = ToolsJson.ParseAny(specJson);
            Dictionary<string, object> spec = AsDict(specObject);
            if (Bool(spec, "enabled", true) == false)
            {
                result.Ok = true;
                result.Message = "已按配置关闭样式后处理。";
                result.Stats = "disabled";
                return result;
            }

            StringBuilder stats = new StringBuilder();
            string staged = null;
            try
            {
                CadDocument doc;
                int readNotes = 0;
                using (DwgReader reader = new DwgReader(targetPath))
                {
                    reader.OnNotification += delegate(object sender, NotificationEventArgs e)
                    {
                        if (readNotes++ < 8) stats.Append("read:").Append(NoteText(e)).Append(";");
                    };
                    doc = reader.Read();
                }

                double scale = 0;
                object scaleNode;
                if (spec.TryGetValue("drawing_scale", out scaleNode))
                    scale = Num(scaleNode, "factor", 0);

                // 图框 bbox 须在归层前算（图框线随后移入内/外框层）。
                double[] frameBbox = FrameBounds(doc);
                // 图框归层先行：让内框层/外框层在 ApplyLayerSpec 前即存在，随后按配置写入线宽/颜色。
                RegroupFrameLines(doc, spec, stats);
                ApplyLayerSpec(doc, spec, stats);
                ApplyEntities(doc, spec, stats);
                RemoveOffSheetEntities(doc, spec, frameBbox, stats);
                ApplyTextStyles(doc, spec, stats);

                object dimNode;
                if (spec.TryGetValue("dim", out dimNode))
                {
                    string prefix = Str(dimNode, "style_prefix", "SLDDIMSTYLE");
                    foreach (DimensionStyle style in doc.DimensionStyles)
                    {
                        if (string.IsNullOrEmpty(prefix) ||
                            style.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            ApplyDimSpec(doc, spec, dimNode, style, scale, stats);
                    }
                }
                // 模板样式写入顺序对齐 Python 版：先文字样式（供标注样式引用 dimtxsty/箭头块），再标注样式。
                ApplyTemplateTextStyles(doc, spec, stats);
                ApplyTemplateDimStyles(doc, spec, scale, stats);
                ApplyDrawingScaleVars(doc, spec, dimNode, scale, stats);
                // 统一 SW 原生 SLDDIMSTYLE* 外观到模板默认标注样式（线性标注），保留语义字段。
                SyncDimStylesToSheetScale(doc, spec, dimNode, scale, stats);
                ApplyDefaultAnnotationStyles(doc, spec, scale, stats);
                // 按图层字体/字高/宽度/倾斜覆盖（在全局文字样式/模板标注样式/比例变量之后，图层配置优先）。
                ApplyLayerTextStyles(doc, spec, scale, stats);
                ApplyAnnotationTextColor(doc, spec, stats);
                ApplyLayerTextColors(doc, spec, stats);
                NormalizeDimensionText(doc, stats);
                NormalizeEntityLineType(doc, spec, stats);
                FixHatchInsertColor(doc, spec, stats);
                DedupeAnnotationEntities(doc, spec, stats);
                FreezeNoteDimensions(doc, spec, stats);
                ApplyTableStyles(doc, spec, stats);

                string dir = Path.GetDirectoryName(targetPath);
                staged = Path.Combine(dir, Path.GetFileName(targetPath) + "." +
                    Guid.NewGuid().ToString("N") + ".acadsharp.tmp");
                int writeNotes = 0;
                using (DwgWriter writer = new DwgWriter(staged, doc))
                {
                    writer.OnNotification += delegate(object sender, NotificationEventArgs e)
                    {
                        if (writeNotes++ < 8) stats.Append("write:").Append(NoteText(e)).Append(";");
                    };
                    writer.Write();
                }
                if (!File.Exists(staged) || new FileInfo(staged).Length == 0)
                {
                    result.Message = "ACadSharp 未生成有效 DWG。";
                    return result;
                }
                // 备份到 workspace/backup 并轮转；先备份成功再覆盖，保证失败可回退。
                string backup = BackupWithRotation(targetPath);
                File.Copy(staged, targetPath, true);
                result.Ok = true;
                result.Message = "ACadSharp 进程内后处理完成；备份：" + backup;
                result.Stats = stats.ToString();
                return result;
            }
            catch (Exception exc)
            {
                result.Message = exc.GetType().Name + ": " + exc.Message;
                result.Stats = stats.ToString();
                ToolConfig.LogError("ACadSharp 后处理失败：" + targetPath, exc);
                return result;
            }
            finally
            {
                // staged 中间文件无论成功/失败/返回都无条件清理。
                if (staged != null)
                {
                    try { if (File.Exists(staged)) File.Delete(staged); }
                    catch (Exception) { }
                }
            }
        }
    }
}
