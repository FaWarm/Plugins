import zipfile, os, json, io

base = 'SwDrawingToolsAddin-Setup'
old_zip = 'SwDrawingToolsAddin-Setup-20261221.zip'
tmp_zip = old_zip + '.tmp'
prefix = base + '/'

m = json.load(io.open(os.path.join(base, 'files', 'manifest.json'), encoding='utf-8'))
keys = list(m['files'].keys())

# Root: only install.bat / uninstall.bat. Everything else under files/.
# Keep manifest.json immediately after files/install.ps1 (legacy order).
order = []
for k in keys:
    order.append(k)
    if k == 'files/install.ps1':
        order.append('files/manifest.json')
assert 'install.bat' in order and 'uninstall.bat' in order
assert 'files/manifest.json' in order

n = 0
with zipfile.ZipFile(tmp_zip, 'w', compression=zipfile.ZIP_DEFLATED) as zout:
    for rel in order:
        src = os.path.join(base, rel)
        if not os.path.isfile(src):
            raise SystemExit('MISSING ' + src)
        zout.write(src, prefix + rel)
        n += 1

assert n == len(keys) + 1, (n, len(keys))
os.replace(tmp_zip, old_zip)
print('REPACKED', old_zip, 'entries', n, 'bytes', os.path.getsize(old_zip))
