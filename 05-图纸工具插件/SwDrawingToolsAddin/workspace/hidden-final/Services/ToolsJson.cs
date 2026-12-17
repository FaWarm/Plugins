using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace SwDrawingToolsAddin
{
    public static class ToolsJson
    {
        private static readonly JavaScriptSerializer Js = new JavaScriptSerializer
        {
            MaxJsonLength = 32 * 1024 * 1024,
            RecursionLimit = 100
        };

        public static Dictionary<string, object> Parse(string text)
        {
            if (string.IsNullOrEmpty(text))
                return new Dictionary<string, object>();
            object value = Js.DeserializeObject(text);
            return value as Dictionary<string, object> ?? new Dictionary<string, object>();
        }

        public static object ParseAny(string text)
        {
            if (string.IsNullOrEmpty(text))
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

        public static string Str(object value, string key, string fallback = null)
        {
            var dict = value as Dictionary<string, object>;
            object found;
            if (dict != null && dict.TryGetValue(key, out found) && found != null)
                return Convert.ToString(found, CultureInfo.InvariantCulture);
            return fallback;
        }

        public static int Int(object value, string key, int fallback = 0)
        {
            string s = Str(value, key);
            int result;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ? result : fallback;
        }

        public static double Num(object value, string key, double fallback = 0)
        {
            string s = Str(value, key);
            double result;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out result) ? result : fallback;
        }

        public static object[] Array(object value, string key)
        {
            var dict = value as Dictionary<string, object>;
            object found;
            if (dict == null || !dict.TryGetValue(key, out found) || found == null)
                return new object[0];
            return found as object[] ?? new object[0];
        }
    }
}
