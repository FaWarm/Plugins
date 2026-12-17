using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 把 GB/T 14665-2012 的字体映射合并进 SolidWorks 的 drawfontmap.txt；保留原文件备份，且幂等。
    /// Program Files 下的写入可能失败，失败时返回可读原因，不阻断 DWG 导出。
    /// </summary>
    public static class FontMapInstaller
    {
        public static string DefaultFontMapPath
        {
            get
            {
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                return Path.Combine(programFiles, "SOLIDWORKS Corp", "SOLIDWORKS", "data", "drawfontmap.txt");
            }
        }

        private static string BackupPath
        {
            get { return Path.Combine(ToolConfig.WorkspaceDir, "backup", "drawfontmap.original.txt"); }
        }

        /// <summary>
        /// P0-A：在改动任何全局偏好之前检查字体映射写入条件。返回 null 表示可写，否则为原因。
        /// </summary>
        public static string CheckWriteCondition(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath))
                targetPath = DefaultFontMapPath;
            if (!File.Exists(targetPath))
                return "未找到 SolidWorks drawfontmap.txt（" + targetPath + "）";
            try
            {
                using (FileStream probe = new FileStream(targetPath, FileMode.Open,
                    FileAccess.ReadWrite, FileShare.ReadWrite)) { }
            }
            catch (Exception exc)
            {
                return "drawfontmap.txt 不可写（" + exc.Message + "）";
            }
            string backupDir = Path.GetDirectoryName(BackupPath);
            if (!string.IsNullOrEmpty(backupDir) && !Directory.Exists(backupDir))
            {
                try { Directory.CreateDirectory(backupDir); }
                catch (Exception exc) { return "备份目录不可创建（" + exc.Message + "）"; }
            }
            return null;
        }

        public static string Apply(string fragmentPath, string targetPath)
        {
            return Apply(fragmentPath, targetPath, BackupPath);
        }

        public static string Apply(string fragmentPath, string targetPath, string backupPath)
        {
            ToolConfig.EnsureDirectories();
            if (string.IsNullOrEmpty(targetPath))
                targetPath = DefaultFontMapPath;
            if (string.IsNullOrEmpty(backupPath))
                backupPath = BackupPath;
            if (!File.Exists(targetPath))
                return "未找到 SolidWorks drawfontmap.txt（" + targetPath + "）；字体映射片段已生成，可手动合并。";
            if (!File.Exists(fragmentPath))
                return "字体映射片段不存在：" + fragmentPath;

            string backup = backupPath;
            string backupDir = Path.GetDirectoryName(backup);
            if (!string.IsNullOrEmpty(backupDir))
                Directory.CreateDirectory(backupDir);
            if (!File.Exists(backup))
                File.Copy(targetPath, backup, true);

            string current = File.ReadAllText(targetPath, Encoding.Default);
            string fragment = File.ReadAllText(fragmentPath, Encoding.Default);
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in current.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("*"))
                    continue;
                string[] parts = trimmed.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                    existing.Add(parts[0] + "|" + parts[1]);
            }

            var additions = new List<string>();
            foreach (string line in fragment.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("*"))
                    continue;
                string[] parts = trimmed.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                    continue;
                string key = parts[0] + "|" + parts[1];
                if (existing.Add(key))
                    additions.Add(trimmed);
            }

            if (additions.Count == 0)
                return "字体映射已是最新，无需修改 drawfontmap.txt。";

            try
            {
                using (var writer = new StreamWriter(targetPath, true, Encoding.Default))
                {
                    writer.WriteLine();
                    writer.WriteLine("* Added by SwDrawingToolsAddin " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    foreach (string line in additions)
                        writer.WriteLine(line);
                }
                return "已合并 " + additions.Count + " 条字体映射到 drawfontmap.txt；原文件备份：" + backup;
            }
            catch (Exception exc)
            {
                return "字体映射自动合并失败（" + exc.Message + "）。请以管理员身份合并片段：" + fragmentPath;
            }
        }
    }
}
