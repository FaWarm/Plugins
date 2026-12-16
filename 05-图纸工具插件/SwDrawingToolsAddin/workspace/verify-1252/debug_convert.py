import os, sys, tempfile, shutil, subprocess
root = r'D:/09-功能测试（临时文件）/SW插件研究/05-图纸工具插件/SwDrawingToolsAddin'
sys.path.insert(0, os.path.join(root, 'tools'))
import ezdxf
from polish_dwg import read_spec, polish
from postprocess_geometry_layers import find_tool

src = r'C:/Users/yujia/Desktop/SW-Tpl-Test/CJ03000218滑座_20261216-125231.dwg'
spec = os.path.join(os.environ['LOCALAPPDATA'], 'SwDrawingToolsAddin', 'config', 'active-polish.json')
w = tempfile.mkdtemp(prefix='dbg-')
mid = os.path.join(w, 'mid.dxf'); out = os.path.join(w, 'out.dxf'); dst = os.path.join(w, 'dst.dwg')
t1 = find_tool('dwg2dxf'); t2 = find_tool('dxf2dwg')
print('dwg2dxf', t1)
print('dxf2dwg', t2)
r = subprocess.run([t1, '-o', mid, src], capture_output=True)
print('dwg2dxf rc', r.returncode, 'mid exists', os.path.exists(mid),
      os.path.getsize(mid) if os.path.exists(mid) else 0)
d = ezdxf.readfile(mid)
st = polish(d, read_spec(spec))
print('polish stats', st)
d.saveas(out)
print('out dxf', os.path.getsize(out))
r = subprocess.run([t2, '-o', dst, out], capture_output=True)
print('dxf2dwg rc', r.returncode, 'dst exists', os.path.exists(dst),
      os.path.getsize(dst) if os.path.exists(dst) else 0)
print('STDERR', r.stderr.decode('utf-8', 'replace')[:2000])
print('STDOUT', r.stdout.decode('utf-8', 'replace')[:1000])
shutil.rmtree(w, ignore_errors=True)
