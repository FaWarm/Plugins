import os, json, shutil, hashlib, zipfile, datetime, sys

ROOT = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin'
PKG = os.path.join(ROOT, 'workspace', 'package')
SETUP = os.path.join(PKG, 'SwDrawingToolsAddin-Setup')
SRC_DLL = os.path.join(ROOT, 'bin', 'SwDrawingToolsAddin.dll')
DST_DLL = os.path.join(SETUP, 'payload', 'SwDrawingToolsAddin.dll')
MAN = os.path.join(SETUP, 'manifest.json')
ZIP = os.path.join(PKG, 'SwDrawingToolsAddin-Setup-20261217.zip')

def sha(p):
    h = hashlib.sha256()
    with open(p, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()

shutil.copy2(SRC_DLL, DST_DLL)
dll_sha = sha(DST_DLL)
dll_bytes = os.path.getsize(DST_DLL)

m = json.load(open(MAN, encoding='utf-8'))
now = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=8)))
m['built_at'] = now.isoformat(timespec='seconds')
m['version'] = '2026-12-18'
m['dll_version_stamp'] = '20261218-0808'
m['dll_sha256'] = dll_sha
m['files']['payload/SwDrawingToolsAddin.dll'] = {'sha256': dll_sha, 'bytes': dll_bytes}
with open(MAN, 'w', encoding='utf-8') as f:
    json.dump(m, f, ensure_ascii=False, indent=2)
print('DLL', dll_sha, dll_bytes)

tmp = ZIP + '.new'
old = zipfile.ZipFile(ZIP)
new = zipfile.ZipFile(tmp, 'w', zipfile.ZIP_DEFLATED, allowZip64=True)
replace = {'SwDrawingToolsAddin-Setup/payload/SwDrawingToolsAddin.dll': DST_DLL,
           'SwDrawingToolsAddin-Setup/manifest.json': MAN}
cnt = 0
for info in old.infolist():
    if info.is_dir():
        continue
    if info.filename in replace:
        with open(replace[info.filename], 'rb') as f:
            data = f.read()
        new.writestr(info.filename, data)
    else:
        new.writestr(info, old.read(info.filename))
    cnt += 1
new.close(); old.close()
os.replace(tmp, ZIP)
z = zipfile.ZipFile(ZIP)
bad = z.testzip()
print('zip entries', len(z.namelist()), 'moved', cnt, 'testzip', bad)
print('zip dll sha', hashlib.sha256(z.read('SwDrawingToolsAddin-Setup/payload/SwDrawingToolsAddin.dll')).hexdigest())
print('zip size', os.path.getsize(ZIP))
