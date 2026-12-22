using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 由 GB/T 14665-2012 样式配置生成 SolidWorks DXF/DWG 映射文件与字体映射片段。
    /// 映射文件格式参照 SOLIDWORKS to DXF/DWG Mapping（SW990001）。
    /// </summary>
    public static class DwgMappingBuilder
    {
        public static object LoadProfile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                throw new FileNotFoundException("样式配置文件不存在：" + path, path);
            string text = ToolConfig.ReadText(path);
            object profile;
            try
            {
                profile = ToolsJson.ParseAny(text);
            }
            catch (Exception exc)
            {
                string hint = text != null && text.TrimStart().StartsWith("[Version]", StringComparison.OrdinalIgnoreCase)
                    ? "（文件内容像 SOLIDWORKS 映射文件，可能被 SW 导出映射回写覆盖）"
                    : "";
                throw new InvalidDataException("样式配置文件不是有效 JSON：" + path + hint + "；" + exc.Message);
            }
            if (profile == null)
                throw new InvalidDataException("样式配置文件不是有效 JSON：" + path);
            return profile;
        }

        private static int LineCode(object profile, string linetype)
        {
            string key = string.IsNullOrEmpty(linetype) ? "Continuous" : linetype;
            object lines = ToolsJson.ParseAny(ToolsJson.Stringify(GetValue(profile, "lines")));
            int code = ToolsJson.Int(lines, key, -2);
            return code;
        }

        private static object GetValue(object value, string key)
        {
            var dict = value as Dictionary<string, object>;
            object found;
            if (dict != null && dict.TryGetValue(key, out found))
                return found;
            return null;
        }

        public static string BuildMapFile(object profile)
        {
            if (profile == null)
                throw new ArgumentNullException("profile");

            var sb = new StringBuilder();
            sb.AppendLine("[Version]");
            sb.AppendLine("SW990001");
            sb.AppendLine();
            sb.AppendLine("[Layers]");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object raw in ToolsJson.Array(profile, "layers"))
            {
                string name = ToolsJson.Str(raw, "name");
                if (string.IsNullOrEmpty(name) || !seen.Add(name))
                    continue;
                int color = ToolsJson.Int(raw, "color", 7);
                string lt = ToolsJson.Str(raw, "linetype", "Continuous");
                sb.Append(name).Append(" = ")
                  .Append(color.ToString(CultureInfo.InvariantCulture)).Append(", ")
                  .Append(LineCode(profile, lt).ToString(CultureInfo.InvariantCulture));
                sb.AppendLine();
            }

            sb.AppendLine();
            sb.AppendLine("[Entities]");
            foreach (object raw in ToolsJson.Array(profile, "entities"))
            {
                string entity = ToolsJson.Str(raw, "entity");
                string layer = ToolsJson.Str(raw, "layer");
                if (string.IsNullOrEmpty(entity) || string.IsNullOrEmpty(layer))
                    continue;
                string color = ToolsJson.Str(raw, "color", "BYLAYER");
                string style = ToolsJson.Str(raw, "linestyle", "BYLAYER");
                sb.Append(entity).Append(" = ").Append(color).Append(", ").Append(style).Append(", ").Append(layer);
                sb.AppendLine();
            }

            sb.AppendLine();
            sb.AppendLine("[Colors]");
            sb.AppendLine("0 -> 0");

            return sb.ToString();
        }

        public static string BuildFontFragment(object profile)
        {
            if (profile == null)
                throw new ArgumentNullException("profile");

            var sb = new StringBuilder();
            sb.AppendLine("* Added by SwDrawingToolsAddin from GB/T 14665-2012 style profile");
            foreach (object raw in ToolsJson.Array(profile, "fonts"))
            {
                string cad = ToolsJson.Str(raw, "cad_font");
                string win = ToolsJson.Str(raw, "windows_font");
                double w = ToolsJson.Num(raw, "width", 1.0);
                if (string.IsNullOrEmpty(cad) || string.IsNullOrEmpty(win))
                    continue;
                sb.Append(cad).Append(' ').Append(win).Append(' ')
                  .Append(w.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine();
            }
            return sb.ToString();
        }

        public static string GenerateMapFile(object profile, string outputPath)
        {
            ToolConfig.EnsureDirectories();
            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(outputPath, BuildMapFile(profile), Encoding.Default);
            return outputPath;
        }

        public static string GenerateFontFragment(object profile, string outputPath)
        {
            ToolConfig.EnsureDirectories();
            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(outputPath, BuildFontFragment(profile), Encoding.Default);
            return outputPath;
        }
    }
}
