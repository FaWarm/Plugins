# -*- coding: utf-8 -*-
import json, io, os

root = os.path.dirname(os.path.abspath(__file__))
src = os.path.join(root, '..', 'verify-layer-textstyle', 'spec-default.json')
d = json.load(io.open(src, encoding='utf-8-sig'))
d['dim']['default_dim_style'] = '线性标注'
d['dim']['default_text_style'] = 'Standard'
d['dim']['normalize_dim_styles'] = 'Standard,ISO-25'
d['dim']['normalize_defaults'] = True
d['dim']['sync_standard_text_style'] = True
io.open(os.path.join(root, 'spec-pyparity.json'), 'w', encoding='utf-8').write(
    json.dumps(d, ensure_ascii=False, indent=2))
print('written spec-pyparity.json')
