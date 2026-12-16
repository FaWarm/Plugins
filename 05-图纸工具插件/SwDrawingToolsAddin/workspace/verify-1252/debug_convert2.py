import os, sys, tempfile, shutil, subprocess
root = r'D:/09-功能测试（临时文件）/SW插件研究/05-图纸工具插件/SwDrawingToolsAddin'
sys.path.insert(0, os.path.join(root, 'tools'))
import ezdxf
from postprocess_geometry_layers import find_tool

src = r'C:/Users/yujia/Desktop/SW-Tpl-Test/CJ03000218滑座_20261216-125231.dwg'
w = tempfile.mkdtemp(prefix='dbg2-')
mid = os.path.join(w, 'mid.dxf')
t1 = find_tool('dwg2dxf'); t2 = find_tool('dxf2dwg')

def test(label, dxf):
    dst = os.path.join(w, label + '.dwg')
    r = subprocess.run([t2, '-o', dst, dxf], capture_output=True, timeout=120)
    print(label, 'rc', r.returncode, 'dst', os.path.exists(dst),
          os.path.getsize(dst) if os.path.exists(dst) else 0,
          'err', r.stderr.decode('utf-8', 'replace')[:200])

# 1) 原始 dwg2dxf 输出，不经过 ezdxf
subprocess.run([t1, '-o', mid, src], capture_output=True)
test('raw', mid)

# 2) ezdxf 读后原样 saveas（不改）
d = ezdxf.readfile(mid)
samed = os.path.join(w, 'samed.dxf')
d.saveas(samed)
test('ezdxf_resave', samed)

# 3) 逐项修改测试
from polish_dwg import read_spec, polish
spec_path = os.path.join(os.environ['LOCALAPPDATA'], 'SwDrawingToolsAddin', 'config', 'active-polish.json')
spec = read_spec(spec_path)
# 只改字体
d2 = ezdxf.readfile(mid)
pfx = spec['text'].get('style_prefix', 'SLDTEXTSTYLE')
for s in d2.styles:
    if s.dxf.name.startswith(pfx) or s.dxf.name == 'Standard':
        s.dxf.font = spec['text']['font_file']
f3 = os.path.join(w, 'fontonly.dxf'); d2.saveas(f3); test('fontonly', f3)

shutil.rmtree(w, ignore_errors=True)
