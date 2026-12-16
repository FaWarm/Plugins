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
    }
}
