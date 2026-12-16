using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace SwTplAddin
{
    /// <summary>直连模式配置：仅需要服务根目录与模板库根目录，不再依赖 Python 网关。</summary>
    public sealed class TplDirectConfig
    {
        public string ServiceRoot { get; private set; }
        public string LibraryRoot { get; private set; }
        public string DbPath { get; private set; }

        private sealed class Raw
        {
            public string service_root { get; set; }
            public string library_root { get; set; }
        }

        public static TplDirectConfig Load()
        {
            string dir = Path.GetDirectoryName(typeof(TplDirectConfig).Assembly.Location);
            string path = Path.Combine(dir, "direct.json");
            var serializer = new JavaScriptSerializer();
            if (!File.Exists(path))
                throw new FileNotFoundException("找不到直连配置：" + path);
            Raw raw = serializer.Deserialize<Raw>(ReadUtf8(path));
            if (raw == null || string.IsNullOrEmpty(raw.service_root))
                throw new InvalidDataException("direct.json 缺少 service_root");

            string env = Environment.GetEnvironmentVariable("TPLLIB_ROOT");
            string library = !string.IsNullOrEmpty(env)
                ? env
                : (!string.IsNullOrEmpty(raw.library_root)
                    ? raw.library_root
                    : Path.Combine(raw.service_root, "template_lib"));
            return new TplDirectConfig
            {
                ServiceRoot = Path.GetFullPath(raw.service_root),
                LibraryRoot = Path.GetFullPath(library),
                DbPath = Path.Combine(Path.GetFullPath(library), "templates.db")
            };
        }

        private static string ReadUtf8(string path)
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1);
            return text;
        }
    }
}
