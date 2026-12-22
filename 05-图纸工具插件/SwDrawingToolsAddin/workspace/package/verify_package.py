import zipfile, hashlib, json, io, os

ZIP = 'SwDrawingToolsAddin-Setup-20261221.zip'
PREFIX = 'SwDrawingToolsAddin-Setup/'
MANIFEST = PREFIX + 'files/manifest.json'

with zipfile.ZipFile(ZIP, 'r') as z:
    names = z.namelist()
    print('ENTRIES', len(names))
    print('TESTZIP', z.testzip())

    # Outer layer: smart entries + Win10/Win11 variants.
    root_files = sorted(n[len(PREFIX):] for n in names if n.startswith(PREFIX) and '/' not in n[len(PREFIX):])
    print('ROOT FILES', root_files)
    expected_root = ['install-win10.bat', 'install-win11.bat', 'install.bat',
                     'uninstall-win10.bat', 'uninstall-win11.bat', 'uninstall.bat']
    assert root_files == expected_root, 'root must contain the six bat files'

    manifest = json.load(io.TextIOWrapper(z.open(MANIFEST), encoding='utf-8'))
    print('MANIFEST version', manifest['version'])
    print('MANIFEST dll_version_stamp', manifest['dll_version_stamp'])
    print('MANIFEST built_at', manifest['built_at'])
    print('MANIFEST dll_sha256', manifest['dll_sha256'])

    def sha(data):
        return hashlib.sha256(data).hexdigest()

    dll_name = PREFIX + 'files/payload/SwDrawingToolsAddin.dll'
    dll = z.read(dll_name)
    dll_hash = sha(dll)
    print('INZIP DLL bytes', len(dll), 'sha256', dll_hash)
    assert dll_hash == manifest['dll_sha256'], 'DLL hash != manifest top-level'
    entry = manifest['files']['files/payload/SwDrawingToolsAddin.dll']
    assert dll_hash == entry['sha256'] and len(dll) == entry['bytes'], 'DLL hash/bytes != manifest files entry'

    bad = []
    for rel, meta in manifest['files'].items():
        data = z.read(PREFIX + rel)
        if sha(data) != meta['sha256'] or len(data) != meta['bytes']:
            bad.append(rel)
    print('MANIFEST files checked', len(manifest['files']), 'mismatches', len(bad))
    for b in bad[:20]:
        print('  MISMATCH', b)
    assert not bad, 'manifest file mismatches'
    print('VERIFY_OK')
