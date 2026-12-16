using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace SwTplAddin
{
    /// <summary>直连服务共用的 JSON / 字典工具，返回结构与原 HTTP 网关保持一致。</summary>
    public static class DirectJson
    {
        private static readonly JavaScriptSerializer Js = new JavaScriptSerializer
        {
            MaxJsonLength = 32 * 1024 * 1024,
            RecursionLimit = 100
        };

        public static Dictionary<string, object> Dict(params object[] kv)
        {
            var result = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2)
                result[Convert.ToString(kv[i])] = kv[i + 1];
            return result;
        }

        public static Dictionary<string, object> Parse(string text)
        {
            if (string.IsNullOrEmpty(text))
                return new Dictionary<string, object>();
            object value = Js.DeserializeObject(text);
            return value as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        public static object ParseAny(string text)
        {
            if (text == null)
                return null;
            text = text.Trim();
            if (text.Length == 0)
                return null;
            return Js.DeserializeObject(text);
        }

        public static string Stringify(object value)
        {
            return Js.Serialize(value);
        }

        public static string Str(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict != null && dict.TryGetValue(key, out value) && value != null)
                return Convert.ToString(value, CultureInfo.InvariantCulture);
            return null;
        }

        public static bool Bool(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict == null || !dict.TryGetValue(key, out value) || value == null)
                return false;
            if (value is bool)
                return (bool)value;
            if (value is string)
                return string.Equals((string)value, "true", StringComparison.OrdinalIgnoreCase) ||
                       (string)value == "1";
            try { return Convert.ToInt64(value, CultureInfo.InvariantCulture) != 0; }
            catch (Exception) { return false; }
        }

        public static double Num(Dictionary<string, object> dict, string key, double fallback = 0)
        {
            object value;
            if (dict == null || !dict.TryGetValue(key, out value) || value == null)
                return fallback;
            try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); }
            catch (Exception) { return fallback; }
        }

        public static int Int(Dictionary<string, object> dict, string key, int fallback = 0)
        {
            return (int)Num(dict, key, fallback);
        }

        public static object Get(object value, string key)
        {
            var dict = value as Dictionary<string, object>;
            if (dict == null)
                return null;
            object result;
            return dict.TryGetValue(key, out result) ? result : null;
        }

        public static Dictionary<string, object> AsDict(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static List<object> AsList(object value)
        {
            var result = new List<object>();
            if (value == null || value is string)
                return result;
            if (value is object[])
            {
                result.AddRange((object[])value);
                return result;
            }
            var enumerable = value as IEnumerable;
            if (enumerable == null)
                return result;
            foreach (object item in enumerable)
                result.Add(item);
            return result;
        }

        public static List<Dictionary<string, object>> Rows(Dictionary<string, object> dict, string key)
        {
            return Rows(dict == null ? null : Get(dict, key));
        }

        public static List<Dictionary<string, object>> Rows(object value)
        {
            var result = new List<Dictionary<string, object>>();
            foreach (object item in AsList(value))
            {
                var dict = item as Dictionary<string, object>;
                if (dict != null)
                    result.Add(dict);
            }
            return result;
        }

        public static List<string> Strings(object value)
        {
            var result = new List<string>();
            foreach (object item in AsList(value))
                result.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
            return result;
        }

        /// <summary>COM 返回的 SAFEARRAY 有时嵌套一层 object[]，统一摊平。</summary>
        public static List<object> ComArray(object value)
        {
            var items = AsList(value);
            if (items.Count == 1 && !(items[0] is string) && !(items[0] is Dictionary<string, object>))
            {
                var nested = AsList(items[0]);
                if (nested.Count > 1 || (items[0] is object[]))
                    return nested;
            }
            return items;
        }

        public static string Sha256(string path)
        {
            // SolidWorks 保存后仍会短暂持有文件句柄；允许共享写/删除，避免误判“正由另一进程使用”。
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                var builder = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                    builder.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return builder.ToString();
            }
        }

        public static string Now()
        {
            return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        public static string Stamp()
        {
            return DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        }

        public static string SafeUser(string user)
        {
            string text = (user ?? "default").Trim();
            var builder = new StringBuilder();
            foreach (char ch in text)
            {
                bool ok = (ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'Z') ||
                          (ch >= 'a' && ch <= 'z') || ch == '_' || ch == '-' ||
                          (ch >= '\u4e00' && ch <= '\u9fff');
                builder.Append(ok ? ch : '_');
            }
            string result = builder.ToString();
            if (result.Length > 40)
                result = result.Substring(0, 40);
            return string.IsNullOrEmpty(result) ? "default" : result;
        }
    }
}
