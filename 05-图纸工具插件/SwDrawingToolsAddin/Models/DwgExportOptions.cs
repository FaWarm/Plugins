using System;
using System.Collections.Generic;
using System.IO;
using SolidWorks.Interop.swconst;

namespace SwDrawingToolsAddin
{
    public sealed class DwgExportOptions
    {
        public int FontMode { get; private set; }
        public int LineStyles { get; private set; }
        public int Version { get; private set; }
        public bool UseMapping { get; private set; }
        public string OutputFont { get; private set; }

        private DwgExportOptions() { }

        public static DwgExportOptions FromProfile(object profile)
        {
            var root = profile as Dictionary<string, object>;
            object node;
            if (root == null) throw new InvalidDataException("DWG 配置根节点必须为对象。");
            if (root.TryGetValue("export", out node) && !(node is Dictionary<string, object>))
                throw new InvalidDataException("export 必须为对象。");

            bool mapping;
            if (!bool.TryParse(ToolsJson.Str(node, "use_mapping", "true"), out mapping))
                throw new InvalidDataException("export.use_mapping 必须为 true 或 false。");
            swDxfFormat_e version;
            string name = ToolsJson.Str(node, "dwg_version", "swDxfFormat_R2010");
            if (!Enum.TryParse(name, true, out version) || !Enum.IsDefined(typeof(swDxfFormat_e), version))
                throw new InvalidDataException("无法识别 export.dwg_version：" + name);

            return new DwgExportOptions
            {
                FontMode = ReadMode(node, "fonts"),
                LineStyles = ReadMode(node, "line_styles"),
                Version = (int)version,
                UseMapping = mapping,
                OutputFont = ToolsJson.Str(node, "output_font", "")
            };
        }

        private static int ReadMode(object node, string key)
        {
            int value = ToolsJson.Int(node, key, ToolsJson.Str(node, key) == null ? 0 : -1);
            if (value < 0 || value > 1)
                throw new InvalidDataException("export." + key + " 必须为 0 或 1。");
            return value;
        }
    }
}
