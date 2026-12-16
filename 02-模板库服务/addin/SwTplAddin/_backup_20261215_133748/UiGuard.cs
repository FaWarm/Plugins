using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SwTplAddin
{
    /// <summary>
    /// UI 统一错误呈现：弹窗告知“原因 + 处理建议”，同时落盘便于事后追溯。
    /// 任何 UI 操作异常都应经过这里，而不是只写一行日志后静默返回。
    /// </summary>
    public static class TplDialog
    {
        private static string LogDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SwTplAddin", "logs");
            }
        }

        public static void Show(IWin32Window owner, string operation, Exception exc)
        {
            string text = TplGuard.Describe(exc);
            WriteLog(operation, text, exc);
            try
            {
                MessageBox.Show(owner, text, "操作失败：" + operation,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
                // 弹窗本身失败不影响主流程，错误信息已落盘。
            }
        }

        /// <summary>操作成功但存在降级/中止项时也明确告知用户，不伪造“全部成功”。</summary>
        public static void Warn(IWin32Window owner, string title, string message, string remedy)
        {
            string text = message + Environment.NewLine +
                          "处理建议：" + (string.IsNullOrEmpty(remedy) ? TplGuard.DefaultRemedy : remedy);
            WriteLog(title, text, null);
            try
            {
                MessageBox.Show(owner, text, title,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception)
            {
            }
        }

        private static void WriteLog(string operation, string text, Exception exc)
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                var sb = new StringBuilder();
                sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.Append("  [").Append(operation).Append("] ");
                sb.Append(text.Replace(Environment.NewLine, " | "));
                if (exc != null && exc.StackTrace != null)
                    sb.Append(" | stack=").Append(exc.StackTrace.Replace(Environment.NewLine, " "));
                sb.AppendLine();
                File.AppendAllText(Path.Combine(LogDir, "ui_errors.log"), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception)
            {
            }
        }
    }
}
