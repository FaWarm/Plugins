import os, sys, time, shutil, subprocess, datetime
import win32com.client

ADDIN_DIR = os.path.join(os.environ['LOCALAPPDATA'], 'SwDrawingToolsAddin')
EXE = r'C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\SLDWORKS.exe'
SRC = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin'

# 1. exit SolidWorks
try:
    sw = win32com.client.GetActiveObject('SldWorks.Application')
    try:
        ad = sw.ActiveDoc
        if ad is not None:
            print('closing active doc', ad.GetPathName())
            sw.CloseDoc(ad.GetPathName())
    except Exception as e:
        print('active doc check', e)
    sw.ExitApp()
    print('ExitApp sent')
except Exception as e:
    print('no running SW?', e)
for _ in range(60):
    time.sleep(1)
    try:
        win32com.client.GetActiveObject('SldWorks.Application')
    except Exception:
        break
print('SW exited')

# 2. backup installed dll
stamp = datetime.datetime.now().strftime('%Y%m%d-%H%M%S')
dll = os.path.join(ADDIN_DIR, 'SwDrawingToolsAddin.dll')
bak = os.path.join(ADDIN_DIR, 'backup-%s.dll' % stamp)
if os.path.exists(dll):
    shutil.copy2(dll, bak)
    print('backup', bak, os.path.getsize(bak))

# 3. install
ps = subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
                     os.path.join(SRC, 'install.ps1')], capture_output=True, text=True, encoding='mbcs', errors='replace')
print('install rc', ps.returncode)
print(ps.stdout[-1200:])
print(ps.stderr[-800:])
print('installed stamp', stamp)
