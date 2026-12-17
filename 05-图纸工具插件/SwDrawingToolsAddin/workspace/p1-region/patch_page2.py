import io
p = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\Tests\PageProbe.cs'
s = io.open(p, encoding='utf-8').read()
s = s.replace('''                            ISheet sh = Invoke(dd, "GetSheetByName", name) as ISheet;
                            if (sh == null) { lines.Add("  SHEET_NULL"); continue; }''',
'''                            try { dd.ActivateSheet(name); } catch (Exception ex) { lines.Add("  ACTIVATE_ERR " + ex.Message); }
                            ISheet sh = dd.GetCurrentSheet() as ISheet;
                            if (sh == null) { lines.Add("  SHEET_NULL"); continue; }''')
s = s.replace('''                                    double scale = -1;
                                    try { scale = Convert.ToDouble(Invoke(v, "GetScale")); } catch { }
                                    if (scale < 0) try { scale = Convert.ToDouble(v.GetType().GetProperty("Scale").GetValue(v, null)); } catch { }''',
'''                                    double scale = -1;
                                    try { scale = Convert.ToDouble(v.ScaleDecimal); } catch { }
                                    object ratio = SafeInvoke(v, "get_ScaleRatio");
                                    int useSheet = -1;
                                    try { useSheet = Convert.ToInt32(v.UseSheetScale); } catch { }''')
s = s.replace('''                                    lines.Add("  VIEW " + txt + " type=" + type + " scale=" + scale +
                                              " ann=" + annCount + " tables=" + tableCount +
                                              " outline=" + Str(outline));''',
'''                                    lines.Add("  VIEW " + txt + " type=" + type + " scale=" + scale +
                                              " ratio=" + Str(ratio) + " useSheet=" + useSheet +
                                              " ann=" + annCount + " tables=" + tableCount +
                                              " outline=" + Str(outline));
                                    object[] viewAnns = SafeInvoke(v, "GetAnnotations") as object[];
                                    if (viewAnns != null)
                                    {
                                        int shown = 0;
                                        foreach (object ao in viewAnns)
                                        {
                                            var a = ao as IAnnotation;
                                            if (a == null || shown++ >= 3) continue;
                                            string at = "";
                                            try { at = Convert.ToString(SafeInvoke(a, "GetText")); } catch { }
                                            double ah = -1;
                                            try
                                            {
                                                object fmt = a.GetTextFormat(0);
                                                ah = Convert.ToDouble(fmt.GetType().GetProperty("Height").GetValue(fmt, null));
                                            }
                                            catch { }
                                            lines.Add("    VANN " + SafeInvoke(a, "GetName") + " type=" + SafeInvoke(a, "GetType") +
                                                      " pos=" + Str(a.GetPosition()) + " h=" + ah + " text=" + (at ?? "").Replace("\\n", " "));
                                        }
                                    }''')
s = s.replace('''                        }
                        catch (Exception ex) { lines.Add("  ERR " + ex.Message); }''',
'''                        object tb = SafeInvoke(sh, "get_TitleBlock");
                        if (tb != null)
                        {
                            lines.Add("  TITLEBLOCK " + tb.GetType().FullName);
                            foreach (MethodInfo m in tb.GetType().GetMethods())
                                if (m.Name.StartsWith("Get") || m.Name.StartsWith("get_"))
                                    lines.Add("    TBAPI " + m.Name);
                        }
                        }
                        catch (Exception ex) { lines.Add("  ERR " + ex.Message); }''')
io.open(p, 'w', encoding='utf-8').write(s)
print('OK')
