using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace SwDrawingToolsAddin
{
    /// <summary>插件配置位置。安装目录使用 ASCII 路径，避免 mscoree CodeBase 中文路径问题。</summary>
    public static class ToolConfig
    {
        private static string _installDir;
        // 后台导出/批量线程与 UI 线程可能并发写日志；锁保护轮转与追加，避免丢日志/文件占用。
        private static readonly object LogSync = new object();

        /// <summary>实时日志订阅：UI 面板把每条日志追加到底部状态栏，订阅方自行切换线程。</summary>
        public static event Action<string> LogPosted;

        public static string InstallDir
        {
            get
            {
                if (!string.IsNullOrEmpty(_installDir))
                    return _installDir;
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _installDir = Path.Combine(local, "SwDrawingToolsAddin");
                return _installDir;
            }
        }

        public static string AssemblyDir
        {
            get
            {
                try
                {
                    string loc = typeof(ToolConfig).Assembly.Location;
                    if (!string.IsNullOrEmpty(loc))
                        return Path.GetDirectoryName(loc);
                }
                catch (Exception) { }
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        public static string ConfigDir
        {
            get { return Path.Combine(InstallDir, "config"); }
        }

        public static string WorkspaceDir
        {
            get { return Path.Combine(InstallDir, "workspace"); }
        }

        public static string ProfilePath
        {
            get { return Path.Combine(ConfigDir, "dwg-style-profile.json"); }
        }

        public static void EnsureDirectories()
        {
            Directory.CreateDirectory(ConfigDir);
            Directory.CreateDirectory(WorkspaceDir);
            Directory.CreateDirectory(Path.Combine(WorkspaceDir, "maps"));
            Directory.CreateDirectory(Path.Combine(WorkspaceDir, "fonts"));
            Directory.CreateDirectory(Path.Combine(WorkspaceDir, "backup"));
        }

        public static string ReadText(string path)
        {
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
        }

        public static void WriteTextUtf8(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        public static string Timestamp()
        {
            return DateTime.Now.ToString("yyyyMMdd-HHmmss");
        }

        /// <summary>
        /// 统一日志入口：线程安全（锁内完成轮转+追加）、带级别、异常记录完整 ToString() 堆栈。
        /// 任何写失败都不抛出，避免影响导出主流程；轮转失败时降级为覆盖写，不静默丢日志。
        /// </summary>
        public static void Log(string level, string message)
        {
            try
            {
                EnsureDirectories();
                string path = Path.Combine(WorkspaceDir, "addin.log");
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" +
                    (string.IsNullOrEmpty(level) ? "INFO" : level) + "] " + (message ?? "") +
                    System.Environment.NewLine;
                lock (LogSync)
                {
                    try
                    {
                        var info = new FileInfo(path);
                        if (info.Exists && info.Length > 512L * 1024L)
                        {
                            string archive = Path.Combine(WorkspaceDir,
                                "addin-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                            File.Move(path, archive);
                        }
                        File.AppendAllText(path, line);
                    }
                    catch (Exception)
                    {
                        // 轮转/追加失败（如文件被占用）：降级为覆盖写，至少本次日志不丢。
                        try { File.WriteAllText(path, line); }
                        catch (Exception) { }
                    }
                }
                // 实时日志广播：订阅异常绝不影响日志落盘或导出主流程。
                try
                {
                    var handler = LogPosted;
                    if (handler != null) handler(line.Trim());
                }
                catch (Exception) { }
            }
            catch (Exception) { }
        }

        public static void LogError(string context, Exception ex)
        {
            Log("ERROR", context + (ex == null ? "" : " :: " + ex.ToString()));
        }
    }
}
