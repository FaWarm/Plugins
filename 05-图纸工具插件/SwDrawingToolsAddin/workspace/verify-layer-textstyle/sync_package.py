# -*- coding: utf-8 -*-
"""Sync rebuilt plugin DLL + updated default configs into offline installer payload & manifest."""
import hashlib, io, json, os, shutil, datetime

ADDIN = os.getcwd()  # run from plugin root
PKG = os.path.join(ADDIN, 'workspace', 'package')
BASE = os.path.join(PKG, 'SwDrawingToolsAddin-Setup')
PAYLOAD = os.path.join(BASE, 'files', 'payload')
MANIFEST = os.path.join(BASE, 'files', 'manifest.json')


def sha(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()


copies = [
    (os.path.join(ADDIN, 'bin', 'SwDrawingToolsAddin.dll'), os.path.join(PAYLOAD, 'SwDrawingToolsAddin.dll')),
    (os.path.join(ADDIN, 'config', 'dwg-style-profile.json'), os.path.join(PAYLOAD, 'config', 'dwg-style-profile.json')),
    (os.path.join(ADDIN, 'config', 'dwg-style-profile-gb14665-2012.json'), os.path.join(PAYLOAD, 'config', 'dwg-style-profile-gb14665-2012.json')),
]

m = json.load(io.open(MANIFEST, encoding='utf-8'))
now = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=8))).replace(microsecond=0)
for src, dst in copies:
    if not os.path.isfile(src):
        raise SystemExit('MISSING SRC ' + src)
    shutil.copy2(src, dst)
    rel = os.path.relpath(dst, BASE).replace('\\', '/')
    digest = sha(dst)
    size = os.path.getsize(dst)
    assert rel in m['files'], 'manifest missing ' + rel
    m['files'][rel] = {'sha256': digest, 'bytes': size}
    print('SYNC', rel, size, digest)

dll_rel = 'files/payload/SwDrawingToolsAddin.dll'
m['dll_sha256'] = m['files'][dll_rel]['sha256']
m['built_at'] = now.isoformat()
m['dll_version_stamp'] = now.strftime('%Y%m%d-%H%M')
with io.open(MANIFEST, 'w', encoding='utf-8', newline='\n') as f:
    json.dump(m, f, ensure_ascii=False, indent=2)
    f.write('\n')
print('MANIFEST', m['built_at'], m['dll_version_stamp'], m['dll_sha256'], 'entries', len(m['files']))
