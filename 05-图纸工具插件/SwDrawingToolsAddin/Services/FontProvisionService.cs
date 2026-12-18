using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SwDrawingToolsAddin
{
    /// <summary>
    /// 用户级字体补齐：从安装目录 fonts/ 读取 font-manifest.json，检测目标机是否已安装
    /// （注册表 HKCU/HKLM Fonts + 字体目录文件），缺失才复制并注册 HKCU，无需管理员权限。
    /// 幂等；返回可读结果，任何失败都不阻断调用方（安装/导出）。
    /// </summary>
    public static class FontProvisionService
    {
        private const string HKFonts = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";

        public sealed class FontItem
        {
            public string File;
            public string RegName;
            public string Display;
            public string Sha256;
            public bool Required;
        }

        public sealed class ProvisionResult
        {
            public int Checked;
            public int Installed;
            public int AlreadyPresent;
            public int Failed;
            public readonly List<string> Messages = new List<string>();
            public string Summary
            {
                get
                {
                    return string.Format("字体补齐：检测 {0}，已装 {1}，新装 {2}，失败 {3}",
                        Checked, AlreadyPresent, Installed, Failed);
                }
            }
        }

        public static string ManifestPath
        {
            get { return Path.Combine(ToolConfig.InstallDir, "fonts", "font-manifest.json"); }
        }

        public static string SourceFontDir
        {
            get { return Path.Combine(ToolConfig.InstallDir, "fonts"); }
        }

        /// <summary>用户字体目录：%LOCALAPPDATA%\Microsoft\Windows\Fonts</summary>
        public static string UserFontDir
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(local, "Microsoft", "Windows", "Fonts");
            }
        }

        /// <summary>运行时兜底入口：默认补齐全部字体，失败不抛异常。</summary>
        public static ProvisionResult EnsureAll(bool verbose = false)
        {
            var result = new ProvisionResult();
            try
            {
                string manifest = ManifestPath;
                if (!File.Exists(manifest))
                {
                    result.Messages.Add("字体清单不存在：" + manifest + "（跳过）");
                    return result;
                }
                var items = ParseManifest(manifest);
                if (items.Count == 0)
                {
                    result.Messages.Add("字体清单为空，跳过。");
                    return result;
                }
                foreach (FontItem item in items)
                {
                    result.Checked++;
                    string reason;
                    if (IsFontAvailable(item, out reason))
                    {
                        result.AlreadyPresent++;
                        if (verbose) result.Messages.Add("已装：" + item.Display + "（" + reason + "）");
                        continue;
                    }
                    bool ok = InstallUserFont(item, out reason);
                    if (ok)
                    {
                        result.Installed++;
                        result.Messages.Add("已补装：" + item.Display + " → " + reason);
                    }
                    else
                    {
                        result.Failed++;
                        result.Messages.Add("补装失败：" + item.Display + "（" + reason + "）");
                    }
                }
            }
            catch (Exception exc)
            {
                result.Failed++;
                result.Messages.Add("字体补齐异常（不影响主流程）：" + exc.Message);
            }
            return result;
        }

        private static List<FontItem> ParseManifest(string path)
        {
            var list = new List<FontItem>();
            string text = File.ReadAllText(path, Encoding.UTF8);
            object root = ToolsJson.Parse(text);
            foreach (object raw in ToolsJson.Array(root, "fonts"))
            {
                var item = new FontItem
                {
                    File = ToolsJson.Str(raw, "file"),
                    RegName = ToolsJson.Str(raw, "reg_name"),
                    Display = ToolsJson.Str(raw, "display"),
                    Sha256 = ToolsJson.Str(raw, "sha256"),
                    Required = !string.Equals(ToolsJson.Str(raw, "required", "true"), "false", StringComparison.OrdinalIgnoreCase)
                };
                if (!string.IsNullOrEmpty(item.File) && !string.IsNullOrEmpty(item.RegName))
                    list.Add(item);
            }
            return list;
        }

        /// <summary>判断字体是否已可用：注册表有注册且对应文件存在（系统目录或用户目录）。</summary>
        private static bool IsFontAvailable(FontItem item, out string reason)
        {
            reason = "";
            string regValue = ReadFontRegValue(item.RegName);
            if (!string.IsNullOrEmpty(regValue))
            {
                // 注册表值通常是文件名；也可能是完整路径。
                string systemFontDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                string candidate = Path.IsPathRooted(regValue)
                    ? regValue
                    : Path.Combine(systemFontDir, regValue);
                if (File.Exists(candidate))
                {
                    reason = "注册表+系统字体文件";
                    return true;
                }
                string userCandidate = Path.Combine(UserFontDir, Path.GetFileName(regValue));
                if (File.Exists(userCandidate))
                {
                    reason = "注册表+用户字体文件";
                    return true;
                }
            }
            // 注册表缺失但字体文件已在用户目录：视为已装但补注册。
            if (File.Exists(Path.Combine(UserFontDir, item.File)))
            {
                reason = "用户字体目录已有文件";
                return true;
            }
            // 系统字体目录按文件名探测（部分字体注册名与文件名不同）。
            string sysFont = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), item.File);
            if (File.Exists(sysFont))
            {
                reason = "系统字体目录已有文件";
                return true;
            }
            return false;
        }

        private static string ReadFontRegValue(string regName)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(HKFonts, false))
                {
                    object v = key == null ? null : key.GetValue(regName);
                    if (v != null) return v.ToString();
                }
                using (var key = Registry.LocalMachine.OpenSubKey(HKFonts, false))
                {
                    object v = key == null ? null : key.GetValue(regName);
                    if (v != null) return v.ToString();
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>复制字体到用户字体目录并写 HKCU 注册，返回是否成功。</summary>
        private static bool InstallUserFont(FontItem item, out string reason)
        {
            reason = "";
            try
            {
                string src = Path.Combine(SourceFontDir, item.File);
                if (!File.Exists(src))
                {
                    reason = "包内字体文件缺失：" + src;
                    return false;
                }
                Directory.CreateDirectory(UserFontDir);
                string dst = Path.Combine(UserFontDir, item.File);
                File.Copy(src, dst, true);

                using (var key = Registry.CurrentUser.CreateSubKey(HKFonts))
                {
                    if (key == null)
                    {
                        reason = "无法打开 HKCU 字体注册表项";
                        return false;
                    }
                    key.SetValue(item.RegName, dst, RegistryValueKind.String);
                }
                reason = dst;
                return true;
            }
            catch (Exception exc)
            {
                reason = exc.Message;
                return false;
            }
        }

        /// <summary>供安装脚本/诊断调用：列出清单项及可用状态。</summary>
        public static string Describe()
        {
            var sb = new StringBuilder();
            ProvisionResult r = EnsureAll(true);
            sb.AppendLine(r.Summary);
            foreach (string m in r.Messages) sb.AppendLine("  " + m);
            return sb.ToString();
        }
    }
}
