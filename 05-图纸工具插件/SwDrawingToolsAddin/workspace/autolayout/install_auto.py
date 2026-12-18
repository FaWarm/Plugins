import os, sys, time, shutil, subprocess, datetime, hashlib
import win32com.client

ADDIN_DIR = os.path.join(os.environ['LOCALAPPDATA'], 'SwDrawingToolsAddin')
SRC = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin'

try:
    sw = win32com.client.GetActiveObject('SldWorks.Application')
    try:
        ad = sw.ActiveDoc
        if ad is not None:
            print('closing active doc', ad.GetPathName())
            sw.CloseDoc(ad.GetPathName())
    except Exception as e:
        print('active doc check', e)
    try: sw.ExitApp()
    except Exception as e: print('ExitApp err', e)
    print('ExitApp sent')
except Exception as e:
    print('no running SW?', e)

for i in range(60):
    time.sleep(1)
    r = subprocess.run(['tasklist', '/FI', 'IMAGENAME eq SLDWORKS.exe', '/NH'], capture_output=True, text=True, encoding='mbcs', errors='replace')
    if 'SLDWORKS.exe' not in r.stdout:
        print('SW exited after', i + 1, 's')
        break
else:
    print('SW still running')

stamp = datetime.datetime.now().strftime('%Y%m%d-%H%M%S')
dll = os.path.join(ADDIN_DIR, 'SwDrawingToolsAddin.dll')
bak = os.path.join(ADDIN_DIR, 'backup-%s.dll' % stamp)
if os.path.exists(dll):
    shutil.copy2(dll, bak)
    print('backup', bak, os.path.getsize(bak), hashlib.sha256(open(bak, 'rb').read()).hexdigest()[:12])

ps = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                     os.path.join(SRC, 'install.ps1')], capture_output=True, text=True, encoding='mbcs', errors='replace')
print('install rc', ps.returncode)
print(ps.stdout[-1500:])
print(ps.stderr[-1500:])
print('stamp', stamp)
if os.path.exists(dll):
    print('installed size', os.path.getsize(dll), 'sha256', hashlib.sha256(open(dll, 'rb').read()).hexdigest())
print('src sha256', hashlib.sha256(open(os.path.join(SRC, 'bin', 'SwDrawingToolsAddin.dll'), 'rb').read()).hexdigest())
