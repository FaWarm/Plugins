import io
p = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\Services\AvoidanceService.cs'
s = io.open(p, encoding='utf-8').read()
s = s.replace('            object[] views = null;', '            bool symbolNoteAdded = false;\n            object[] views = null;')
s = s.replace('''                            report.Notes.Add("符号说明 " + SafeName(ann, "注释") + " 的宽度按文字长度估算，边界待复核。");''',
'''                            if (!symbolNoteAdded)
                            {
                                report.Notes.Add("符号说明的文字宽度按文本长度估算，边界待复核。");
                                symbolNoteAdded = true;
                            }''')
io.open(p, 'w', encoding='utf-8').write(s)

p = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\Tests\PageScopeProbe.cs'
s = io.open(p, encoding='utf-8').read()
s = s.replace('''                var options = new LayoutOptions {
                    AvoidTables = true, AvoidSymbols = true, AvoidNeighborText = true,
                    FixLineConflicts = false, MaxMoveMm = 15, GapMm = 4, MarginMm = 5, TextHeightMm = 3.5
                };''',
'''                var options = new LayoutOptions(); // 与 UI 默认一致：表区/符号关，邻视图标注开''')
s = s.replace('                lines.Add("DONE");', '''                // 单视图分析：验证邻视图标注避让区确实被生成。
                if (reports.Count > 0)
                {
                    ISheet sheet0 = ((DrawingDoc)doc).GetCurrentSheet() as ISheet;
                    var one = PageScopeService.SheetViews(sheet0);
                    if (one.Count > 0)
                    {
                        LayoutReport single = layout.Analyze(options, new[] { one[0] });
                        int act = 0, est = 0;
                        foreach (AvoidZone z in single.AvoidZones)
                        {
                            if (string.Equals(z.Confidence, "实际", StringComparison.Ordinal)) act++;
                            else est++;
                        }
                        lines.Add("SINGLE_VIEW zones=" + single.AvoidZones.Count +
                                  "(actual=" + act + ",est=" + est + ") dims=" + single.DimensionCount);
                    }
                }
                lines.Add("DONE");''')
io.open(p, 'w', encoding='utf-8').write(s)
print('OK')
