import io

p = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\Services\DwgExportService.cs'
s = io.open(p, encoding='utf-8').read()
old = '''                if (p.Changed.Contains("MapFiles") && p.MapFiles != null)
                    _sw.SetUserPreferenceStringListValue((int)swUserPreferenceStringListValue_e.swDxfMappingFiles, p.MapFiles);
'''
new = '''                if (p.Changed.Contains("MapFiles") && p.MapFiles != null)
                    _sw.SetUserPreferenceStringListValue((int)swUserPreferenceStringListValue_e.swDxfMappingFiles,
                        SafeMapFilesPreference(p.MapFiles));
'''
assert old in s, "old restore block not found"
s = s.replace(old, new, 1)

anchor = '''        /// <summary>
        /// Build the mapping text handed to SolidWorks.'''
helper = '''        /// <summary>
        /// SolidWorks 在导出 DWG 时会回写它使用的映射文件；若偏好里残留的是 JSON 样式配置路径，
        /// 会把 dwg-style-profile.json 覆盖成 SW990001 文本，导致下次导出解析 JSON 失败。
        /// 恢复偏好时把任何 .json 映射路径改指向工作区生成的安全映射文件。
        /// </summary>
        private static string SafeMapFilesPreference(string mapFiles)
        {
            if (!string.IsNullOrEmpty(mapFiles) &&
                mapFiles.IndexOf(".json", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return Path.Combine(ToolConfig.WorkspaceDir, "maps", "active-map.txt");
            }
            return mapFiles;
        }

        /// <summary>
        /// Build the mapping text handed to SolidWorks.'''
assert anchor in s, "anchor not found"
s = s.replace(anchor, helper, 1)
io.open(p, 'w', encoding='utf-8').write(s)
print('DwgExportService patched')

p2 = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\Services\DwgMappingBuilder.cs'
s2 = io.open(p2, encoding='utf-8').read()
old2 = '''            object profile = ToolsJson.ParseAny(ToolConfig.ReadText(path));
            if (profile == null)
                throw new InvalidDataException("样式配置文件不是有效 JSON：" + path);
            return profile;
'''
new2 = '''            string text = ToolConfig.ReadText(path);
            object profile;
            try
            {
                profile = ToolsJson.ParseAny(text);
            }
            catch (Exception exc)
            {
                string hint = text != null && text.TrimStart().StartsWith("[Version]", StringComparison.OrdinalIgnoreCase)
                    ? "（文件内容像 SOLIDWORKS 映射文件，可能被 SW 导出映射回写覆盖）"
                    : "";
                throw new InvalidDataException("样式配置文件不是有效 JSON：" + path + hint + "；" + exc.Message);
            }
            if (profile == null)
                throw new InvalidDataException("样式配置文件不是有效 JSON：" + path);
            return profile;
'''
assert old2 in s2, "old load block not found"
s2 = s2.replace(old2, new2, 1)
io.open(p2, 'w', encoding='utf-8').write(s2)
print('DwgMappingBuilder patched')
