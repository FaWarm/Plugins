import io
p = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\Tests\PageProbe.cs'
s = io.open(p, encoding='utf-8').read()
repl = [
    ('SldWorks.ISldWorks sw = null;', 'SolidWorks.Interop.sldworks.ISldWorks sw = null;'),
    ('                object sheetsObj = dd.GetViews();\n', ''),
    ('ISheet sh = dd.GetSheetByName(name) as ISheet;', 'ISheet sh = Invoke(dd, "GetSheetByName", name) as ISheet;'),
    ('try { scale = v.Scale; } catch { }', 'try { scale = Convert.ToDouble(Invoke(v, "GetScale")); } catch { }\n                                    if (scale < 0) try { scale = Convert.ToDouble(v.GetType().GetProperty("Scale").GetValue(v, null)); } catch { }'),
    ('try { annCount = v.GetAnnotationCount(); } catch { }', 'try { annCount = Convert.ToInt32(Invoke(v, "GetAnnotationCount")); } catch { }'),
    ('object annsObj = dd.GetAnnotations();', 'object annsObj = SafeInvoke(dd, "GetAnnotations");'),
    ('try { txt = a.GetText(); } catch { }', 'try { txt = Convert.ToString(SafeInvoke(a, "GetText")); } catch { }'),
    ('                if (sw != null) try { sw.ExitProcess(); } catch { }\n', ''),
    ('        private static string Str(object v)', '''        private static object SafeInvoke(object obj, string name, params object[] args)
        {
            if (obj == null) return null;
            try { return Invoke(obj, name, args); } catch (Exception) { return null; }
        }

        private static object Invoke(object obj, string name, params object[] args)
        {
            MethodInfo mi = null;
            foreach (MethodInfo m in obj.GetType().GetMethods())
                if (m.Name == name && m.GetParameters().Length == args.Length) { mi = m; break; }
            if (mi == null) throw new MissingMethodException(obj.GetType().FullName, name);
            return mi.Invoke(obj, args);
        }

        private static string Str(object v)'''),
]
for old, new in repl:
    if old not in s:
        print('MISS', old[:60])
    s = s.replace(old, new)
io.open(p, 'w', encoding='utf-8').write(s)
print('OK')
