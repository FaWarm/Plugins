import io
p = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\Tests\PageScopeProbe.cs'
s = io.open(p, encoding='utf-8').read()
old = '''                        lines.Add("SINGLE_VIEW zones=" + single.AvoidZones.Count +
                                  "(actual=" + act + ",est=" + est + ") dims=" + single.DimensionCount);'''
new = '''                        lines.Add("SINGLE_VIEW zones=" + single.AvoidZones.Count +
                                  "(actual=" + act + ",est=" + est + ") dims=" + single.DimensionCount);
                        LayoutReport sym = layout.Analyze(new LayoutOptions { AvoidSymbols = true },
                            new[] { one[0] });
                        lines.Add("SYMBOL_ON zones=" + sym.AvoidZones.Count +
                                  " notes=" + sym.AvoidanceNotes.Count);'''
assert old in s
s = s.replace(old, new)
io.open(p, 'w', encoding='utf-8').write(s)
print('OK')
