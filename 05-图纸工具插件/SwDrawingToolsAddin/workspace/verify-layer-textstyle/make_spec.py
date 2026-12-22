# -*- coding: utf-8 -*-
import json, io, shutil, os

os.chdir(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
out_dir = 'workspace/verify-layer-textstyle'
os.makedirs(out_dir, exist_ok=True)

d = json.load(io.open('workspace/p0-check/bin/config/active-polish.json', encoding='utf-8'))
d['drawing_scale'] = {'numerator': 1, 'denominator': 5, 'factor': 5}
d['text'] = {
    'font_kind': 'ttf', 'prefer_source_font': True, 'compensate_text_height': True,
    'fallback_fonts': ['hyswlongfangsong.ttf', 'simfang.ttf'],
    'font_file': 'hyswlongfangsong.ttf', 'font_display': '汉仪长仿宋体',
    'shx_font': 'gbenor.shx', 'shx_bigfont': 'gbcbig.shx', 'style_prefix': 'SLDTEXTSTYLE'
}
d['dim'] = {
    'decimals': 2, 'zero_suppress': 10, 'color_mode': 'fixed', 'text_color': 2,
    'text_height': 3.5, 'fit_text_height': False, 'decimal_separator': 46,
    'linear_unit': 2, 'style_prefix': 'SLDDIMSTYLE', 'text_style': 'SLDTEXTSTYLE0'
}
prof = json.load(io.open('config/dwg-style-profile.json', encoding='utf-8'))
layers = {}
for r in prof['layers']:
    n = r['name']
    layers[n] = {
        'color': r['color'], 'text_color': r.get('text_color', 256),
        'linetype': r['linetype'], 'lineweight': r['lineweight'],
        'text_font': '', 'text_bigfont': '', 'text_height': 0, 'text_width': 0, 'text_oblique': -999
    }
# 默认配置（各层文本样式全部继承，不覆盖）
default_layers = {}
for r in prof['layers']:
    n = r['name']
    default_layers[n] = {
        'color': r['color'], 'text_color': r.get('text_color', 256),
        'linetype': r['linetype'], 'lineweight': r['lineweight'],
        'text_font': '', 'text_bigfont': '', 'text_height': 0, 'text_width': 0, 'text_oblique': -999
    }
d_default = dict(d)
d_default['layers'] = default_layers
with io.open(os.path.join(out_dir, 'spec-default.json'), 'w', encoding='utf-8') as f:
    f.write(json.dumps(d_default, ensure_ascii=False, indent=2))

layers['11文本层'].update({'text_font': 'simfang.ttf', 'text_height': 4.0, 'text_width': 0.9, 'text_oblique': 0})
layers['08标注层'].update({'text_font': 'simhei.ttf', 'text_height': 2.5})
d['layers'] = layers
with io.open(os.path.join(out_dir, 'spec-test.json'), 'w', encoding='utf-8') as f:
    f.write(json.dumps(d, ensure_ascii=False, indent=2))

src = r'C:\Users\yujia\Desktop\SW-Tpl-Test\CJ03000218滑座-UI测试-1215.dwg'
shutil.copyfile(src, os.path.join(out_dir, 'smoke.dwg'))
print('spec written', len(layers), os.path.getsize(os.path.join(out_dir, 'spec-test.json')))
