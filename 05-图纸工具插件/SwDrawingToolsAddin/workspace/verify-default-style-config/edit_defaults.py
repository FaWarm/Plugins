# -*- coding: utf-8 -*-
import io, json

def rw(p, fn):
    raw = open(p, 'rb').read()
    bom = raw.startswith(b'\xef\xbb\xbf')
    s = io.open(p, encoding='utf-8-sig').read()
    s2 = fn(s)
    io.open(p, 'w', encoding='utf-8-sig' if bom else 'utf-8', newline='\n').write(s2)
    print('updated', p)

rw('Services/DwgProfileService.cs', lambda s: s
   .replace('{ "default_dim_style", "auto" },', '{ "default_dim_style", "线性标注" },')
   .replace('{ "default_text_style", "auto" },', '{ "default_text_style", "Standard" },'))

rw('Views/DwgMappingWindow.xaml.cs', lambda s: s
   .replace('GetPostValue(_profile, "dim", "default_dim_style", "auto")', 'GetPostValue(_profile, "dim", "default_dim_style", "线性标注")')
   .replace('GetPostValue(_profile, "dim", "default_text_style", "auto")', 'GetPostValue(_profile, "dim", "default_text_style", "Standard")')
   .replace('if (defaultDimStyle.Length == 0) defaultDimStyle = "auto";', 'if (defaultDimStyle.Length == 0) defaultDimStyle = "线性标注";')
   .replace('if (defaultTextStyle.Length == 0) defaultTextStyle = "auto";', 'if (defaultTextStyle.Length == 0) defaultTextStyle = "Standard";'))

for p in ['config/dwg-style-profile-gb14665-2012.json', 'config/dwg-style-profile.json']:
    def fix(s):
        assert '"default_dim_style": "auto"' in s, p
        s = s.replace('"default_dim_style": "auto"', '"default_dim_style": "线性标注"')
        s = s.replace('"default_text_style": "auto"', '"default_text_style": "Standard"')
        json.loads(s)
        return s
    rw(p, fix)

rw('Tests/CoreSmoke.cs', lambda s: s
   .replace('specText.Contains("\\"default_dim_style\\": \\"auto\\"") &&', 'specText.Contains("\\"default_dim_style\\": \\"线性标注\\"") &&')
   .replace('specText.Contains("\\"default_text_style\\": \\"auto\\"") &&', 'specText.Contains("\\"default_text_style\\": \\"Standard\\"") &&'))

rw('Tests/PaneSmoke.cs', lambda s: s
   .replace('FindWindow<TextBox>(mapping, "DefaultDimStyleBox").Text == "auto" &&', 'FindWindow<TextBox>(mapping, "DefaultDimStyleBox").Text == "线性标注" &&')
   .replace('FindWindow<TextBox>(mapping, "DefaultTextStyleBox").Text == "auto" &&', 'FindWindow<TextBox>(mapping, "DefaultTextStyleBox").Text == "Standard" &&'))

rw('Views/DwgMappingWindow.xaml', lambda s: s
   .replace('ToolTip="人工新建标注继承的当前标注样式名（default_dim_style）；auto=自动取导出实体使用最多的 SLDDIMSTYLE*，也可填具体样式名如 SLDDIMSTYLE3、Standard。"',
            'ToolTip="人工新建标注继承的当前标注样式名（default_dim_style）；默认 线性标注（模板默认样式，与之前 Python 版一致）；auto=自动取导出实体使用最多的 SLDDIMSTYLE*，也可填具体样式名如 SLDDIMSTYLE3、Standard。"')
   .replace('ToolTip="人工新建文字/标注继承的当前文字样式名（default_text_style）；auto=STANDARD（已同步字体）。"',
            'ToolTip="人工新建文字/标注继承的当前文字样式名（default_text_style）；默认 Standard（已同步字体，与之前 Python 版一致）；auto=STANDARD。"')
   .replace('默认标注样式 default_dim_style（auto=主导 SLDDIMSTYLE* 或指定样式名）、默认文字样式 default_text_style',
            '默认标注样式 default_dim_style（默认线性标注，auto=主导 SLDDIMSTYLE* 或指定样式名）、默认文字样式 default_text_style（默认 Standard）'))
