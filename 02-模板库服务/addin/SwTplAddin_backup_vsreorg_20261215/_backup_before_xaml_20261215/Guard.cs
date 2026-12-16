using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace SwTplAddin
{
    /// <summary>
    /// 可直接展示给用户的异常：除原因外必须携带操作阶段和处理建议。
    /// 目标是把“进程崩溃/日志里找线索”变成“当场提示并告知下一步怎么做”。
    /// </summary>
    public sealed class TplUserException : Exception
    {
        public string Stage { get; private set; }
        public string Remedy { get; private set; }
        public string Detail { get; private set; }

        public TplUserException(string message, string stage, string remedy, Exception inner)
            : base(message, inner)
        {
            Stage = string.IsNullOrEmpty(stage) ? "未标注阶段" : stage;
            Remedy = string.IsNullOrEmpty(remedy) ? TplGuard.DefaultRemedy : remedy;
            Detail = inner == null
                ? ""
                : inner.GetType().Name + ": " + inner.Message;
        }

        public TplUserException(string message, string stage, string remedy)
            : this(message, stage, remedy, null)
        {
        }
    }

    /// <summary>
    /// 公共防御层：入参校验、出参校验、异常归一化。
    /// 该文件同时被插件与 MCP 服务编译，禁止引用 WinForms。
    /// </summary>
    public static class TplGuard
    {
        public const string DefaultRemedy =
            "请检查输入后重试；若反复出现，请把 %LOCALAPPDATA%\\SwTplAddin\\logs 下的日志发给维护人员。";
        public const string SwRestartRemedy =
            "SolidWorks COM 服务端已故障，继续操作可能导致进程崩溃。请先保存其它文档，退出并重启 SolidWorks 后重试。";
        public const string SessionRemedy =
            "请先在左侧模板列表选择模板并点击“打开副本”，再执行当前操作。";
        public const string LibraryRemedy =
            "请在“模板管理”中核对模板文件/SHA256，必要时重新导入模板。";

        /// <summary>把任意底层异常转成带阶段与处理建议的用户异常；COM 故障单独识别。</summary>
        public static T Boundary<T>(string stage, Func<T> body, string remedy)
        {
            try
            {
                return body();
            }
            catch (TplUserException)
            {
                throw;
            }
            catch (Exception exc)
            {
                string advice = IsComServerFault(exc) ? SwRestartRemedy : remedy;
                if (string.IsNullOrEmpty(advice))
                    advice = RemedyFor(exc);
                throw new TplUserException(exc.Message, stage, advice, exc);
            }
        }

        public static bool IsComServerFault(Exception exc)
        {
            for (Exception cur = exc; cur != null; cur = cur.InnerException)
            {
                var com = cur as COMException;
                if (com == null)
                    continue;
                int code = com.ErrorCode;
                if (code == unchecked((int)0x80010105) || // RPC_E_SERVERFAULT
                    code == unchecked((int)0x80010108) || // RPC_E_DISCONNECTED
                    code == unchecked((int)0x800706BE) || // RPC_S_CALL_FAILED
                    code == unchecked((int)0x80004003))   // E_POINTER
                    return true;
            }
            string text = exc == null ? "" : exc.ToString();
            return text.IndexOf("RPC_E_SERVERFAULT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("0x80010105", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("RPC_E_DISCONNECTED", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("0x80010108", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>按异常类型推断处理建议，供没有显式指定 remedy 的调用点使用。</summary>
        public static string RemedyFor(Exception exc)
        {
            if (exc == null)
                return DefaultRemedy;
            if (IsComServerFault(exc))
                return SwRestartRemedy;
            if (exc is FileNotFoundException || exc is DirectoryNotFoundException)
                return "确认文件仍在原路径、未被其它程序占用；如文件被移动，请在模板管理中更新路径。";
            if (exc is UnauthorizedAccessException)
                return "关闭占用该文件的程序，或以具有写入权限的账户重试。";
            if (exc is ArgumentException || exc is FormatException || exc is OverflowException)
                return "检查输入值格式与范围后重试。";
            var user = exc as TplUserException;
            if (user != null)
                return user.Remedy;
            string text = exc.Message ?? "";
            if (text.IndexOf("会话", StringComparison.Ordinal) >= 0 ||
                text.IndexOf("session", StringComparison.OrdinalIgnoreCase) >= 0)
                return SessionRemedy;
            if (text.IndexOf("模板", StringComparison.Ordinal) >= 0 ||
                text.IndexOf("SHA256", StringComparison.OrdinalIgnoreCase) >= 0)
                return LibraryRemedy;
            if (text.IndexOf("图纸", StringComparison.Ordinal) >= 0)
                return "先执行“打开图纸”和“差异检查”，确认图纸副本存在且未被其它程序锁定后重试。";
            return DefaultRemedy;
        }

        /// <summary>统一的多行提示文本，UI 弹窗与 MCP 错误响应共用。</summary>
        public static string Describe(Exception exc)
        {
            if (exc == null)
                return "未知错误。" + Environment.NewLine + "处理建议：" + DefaultRemedy;
            var user = exc as TplUserException;
            var lines = new List<string>();
            lines.Add("问题原因：" + exc.Message);
            if (user != null && !string.IsNullOrEmpty(user.Stage))
                lines.Add("操作阶段：" + user.Stage);
            lines.Add("处理建议：" + RemedyFor(exc));
            string detail = user != null ? user.Detail : "";
            if (!string.IsNullOrEmpty(detail))
                lines.Add("技术细节：" + detail);
            return string.Join(Environment.NewLine, lines.ToArray());
        }

        public static void SessionId(long sessionId)
        {
            if (sessionId <= 0)
                throw new TplUserException("会话编号无效：" + sessionId, "入参校验",
                    SessionRemedy);
        }

        public static string Code(string code, string what)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new TplUserException(what + "不能为空", "入参校验",
                    "请先在列表中选中一个模板后重试。");
            return code.Trim();
        }

        public static string Name(string name, string what)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new TplUserException(what + "不能为空", "入参校验",
                    "请从尺寸列表中选择一个有效尺寸，不要手工输入空名称。");
            return name.Trim();
        }

        public static double Finite(double value, string what)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new TplUserException(what + "必须是有限数值", "入参校验",
                    "请输入普通数字（不要输入 NaN、无穷大或空值）。");
            return value;
        }

        public static string FileExists(string path, string remedy)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new TplUserException("文件不存在或路径为空：" + path, "入参校验",
                    remedy ?? "确认文件仍在原路径且未被移动/删除后重试。");
            return path;
        }

        public static Dictionary<string, object> Output(object payload, string operation,
                                                        params string[] requiredKeys)
        {
            var dict = payload as Dictionary<string, object>;
            if (dict == null)
                throw new TplUserException(operation + "未返回有效结果（出参校验失败）", "出参校验",
                    "请重试该操作；若重复出现，请重启 SolidWorks 后重试并查看日志。");
            if (requiredKeys != null)
            {
                foreach (string key in requiredKeys)
                {
                    if (!dict.ContainsKey(key))
                        throw new TplUserException(operation + "返回结果缺少字段 " + key +
                            "（出参校验失败）", "出参校验",
                            "请重试该操作；若重复出现，请重启 SolidWorks 后重试并查看日志。");
                }
            }
            return dict;
        }
    }
}
