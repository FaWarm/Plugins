using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 去 Python 化导出核验：用 ACadSharp 直接读 DWG，替代 verify_exported_dwg.py + LibreDWG 往返。
    /// 判据：实体数/图层数/标注样式数非零，图层线宽与 spec 一致，标注颜色无异常位编码。
    /// </summary>
    public static class AcadSharpDwgVerifier
    {
        public sealed class Result
        {
            public bool Ok;
            public string Detail;
            public string EvidencePath;
        }

        public static Result Verify(string dwgPath, string specJson)
        {
            Result result = new Result();
            StringBuilder evidence = new StringBuilder();
            evidence.AppendLine("{");
            evidence.AppendLine("  \"input\": " + Quote(dwgPath));
            if (string.IsNullOrEmpty(dwgPath) || !File.Exists(dwgPath))
            {
                result.Detail = "核验目标 DWG 不存在：" + dwgPath;
                evidence.AppendLine(",");
                evidence.AppendLine("  \"status\": \"failed\",");
                evidence.AppendLine("  \"error\": " + Quote(result.Detail));
                evidence.AppendLine("}");
                WriteEvidence(result, evidence.ToString());
                return result;
            }

            try
            {
                CadDocument doc;
                using (DwgReader reader = new DwgReader(dwgPath))
                    doc = reader.Read();

                int entities = doc.Entities.Count;
                int layers = doc.Layers.Count;
                int dimstyles = doc.DimensionStyles.Count;
                List<string> errors = new List<string>();

                // 实体线宽分布诊断：区分 ByLayer(-3)/ByBlock(-2)/Default(-1)/显式值，
                // 用于定位“图层线宽正确但实体显示默认粗细”的回归。
                Dictionary<string, int> entityLw = new Dictionary<string, int>();
                foreach (Entity e in doc.Entities)
                {
                    string key = e.LineWeight.ToString();
                    int n;
                    entityLw.TryGetValue(key, out n);
                    entityLw[key] = n + 1;
                }
                string entityLwText = "";
                foreach (KeyValuePair<string, int> kv in entityLw)
                {
                    if (entityLwText.Length > 0) entityLwText += ",";
                    entityLwText += kv.Key + "=" + kv.Value;
                }

                object specObject = ToolsJson.ParseAny(specJson);
                Dictionary<string, object> spec = specObject as Dictionary<string, object> ?? new Dictionary<string, object>();
                object layersNode;
                if (spec.TryGetValue("layers", out layersNode))
                {
                    Dictionary<string, object> rows = layersNode as Dictionary<string, object> ?? new Dictionary<string, object>();
                    foreach (KeyValuePair<string, object> kv in rows)
                    {
                        Layer layer = null;
                        try { layer = doc.Layers[kv.Key]; }
                        catch (Exception) { }
                        if (layer == null)
                        {
                            errors.Add(kv.Key + " 缺层");
                            continue;
                        }
                        double expected = ToolsJson.Num(kv.Value, "lineweight", -1);
                        if (expected < 0) continue;
                        double actual = AcadSharpDwgProcessor.WeightToMm(layer.LineWeight);
                        if (Math.Abs(actual - expected) > 0.006)
                            errors.Add(kv.Key + " 预期 " + expected.ToString("0.##", CultureInfo.InvariantCulture) +
                                " mm 实际 " + actual.ToString("0.##", CultureInfo.InvariantCulture) + " mm");
                    }
                }

                List<string> badColors = new List<string>();
                foreach (DimensionStyle style in doc.DimensionStyles)
                {
                    CheckColor(badColors, style.Name, "dimclrd", style.DimensionLineColor.Index);
                    CheckColor(badColors, style.Name, "dimclre", style.ExtensionLineColor.Index);
                    CheckColor(badColors, style.Name, "dimclrt", style.TextColor.Index);
                }

                if (entities == 0) errors.Add("DWG 模型空间没有实体");
                if (layers == 0) errors.Add("DWG 没有图层表");
                if (dimstyles == 0) errors.Add("DWG 没有标注样式");
                if (badColors.Count > 0) errors.Add("DIMSTYLE 颜色位编码异常：" + string.Join(", ", badColors.ToArray()));
                if (errors.Count > 0)
                {
                    result.Detail = string.Join("；", errors.ToArray());
                    evidence.AppendLine(",");
                    evidence.AppendLine("  \"status\": \"failed\",");
                    evidence.AppendLine("  \"error\": " + Quote(result.Detail));
                    evidence.AppendLine("}");
                    WriteEvidence(result, evidence.ToString());
                    return result;
                }

                result.Ok = true;
                result.Detail = "VERIFY_OK entities=" + entities.ToString(CultureInfo.InvariantCulture) +
                    " layers=" + layers.ToString(CultureInfo.InvariantCulture) +
                    " dimstyles=" + dimstyles.ToString(CultureInfo.InvariantCulture) +
                    " entitylw=" + entityLwText;
                evidence.AppendLine(",");
                evidence.AppendLine("  \"status\": \"passed\",");
                evidence.AppendLine("  \"entities\": " + entities.ToString(CultureInfo.InvariantCulture) + ",");
                evidence.AppendLine("  \"layers\": " + layers.ToString(CultureInfo.InvariantCulture) + ",");
                evidence.AppendLine("  \"dimstyles\": " + dimstyles.ToString(CultureInfo.InvariantCulture) + ",");
                evidence.AppendLine("  \"entity_lineweights\": " + Quote(entityLwText));
                evidence.AppendLine("}");
                WriteEvidence(result, evidence.ToString());
                return result;
            }
            catch (Exception exc)
            {
                result.Detail = exc.GetType().Name + ": " + exc.Message;
                evidence.AppendLine(",");
                evidence.AppendLine("  \"status\": \"failed\",");
                evidence.AppendLine("  \"error\": " + Quote(result.Detail));
                evidence.AppendLine("}");
                WriteEvidence(result, evidence.ToString());
                return result;
            }
        }

        private static void CheckColor(List<string> bad, string style, string field, int index)
        {
            if (index < 0 || index > 256)
                bad.Add(style + "." + field + "=" + index.ToString(CultureInfo.InvariantCulture));
        }

        private static string Quote(string text)
        {
            if (text == null) return "null";
            return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
        }

        private static void WriteEvidence(Result result, string text)
        {
            try
            {
                string dir = Path.Combine(ToolConfig.WorkspaceDir, "export");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "verify-" + Guid.NewGuid().ToString("N") + ".log");
                File.WriteAllText(path, text, new UTF8Encoding(false));
                result.EvidencePath = path;
            }
            catch (Exception)
            {
                result.EvidencePath = "";
            }
        }
    }
}
