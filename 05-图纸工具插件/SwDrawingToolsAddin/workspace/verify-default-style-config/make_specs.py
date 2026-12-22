# -*- coding: utf-8 -*-
import json, io, copy, os

root = os.path.dirname(os.path.abspath(__file__))
src = os.path.join(root, '..', 'verify-layer-textstyle', 'spec-default.json')
d = json.load(io.open(src, encoding='utf-8-sig'))
print('base dim:', d.get('dim'))

a = copy.deepcopy(d)
a['dim']['default_dim_style'] = 'SLDDIMSTYLE21'
a['dim']['default_text_style'] = 'Standard'
a['dim']['text_style'] = 'SLDTEXTSTYLE4'
io.open(os.path.join(root, 'spec-a.json'), 'w', encoding='utf-8').write(json.dumps(a, ensure_ascii=False, indent=2))

b = copy.deepcopy(d)
b['dim']['normalize_defaults'] = False
io.open(os.path.join(root, 'spec-b.json'), 'w', encoding='utf-8').write(json.dumps(b, ensure_ascii=False, indent=2))

c = copy.deepcopy(d)
c['dim']['sync_standard_text_style'] = False
c['dim']['normalize_dim_styles'] = 'SLDDIMSTYLE3'
io.open(os.path.join(root, 'spec-c.json'), 'w', encoding='utf-8').write(json.dumps(c, ensure_ascii=False, indent=2))
print('specs written')
