import os, sys, time, subprocess
import win32com.client
EXE = r'C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS\SLDWORKS.exe'
p = subprocess.Popen([EXE], cwd=os.path.dirname(EXE))
print('started pid', p.pid)
sw = None
for i in range(150):
    time.sleep(1)
    try:
        sw = win32com.client.GetActiveObject('SldWorks.Application')
        if sw is not None:
            break
    except Exception:
        pass
print('attached after', i + 1, 's', sw is not None)
if sw is not None:
    try:
        print('revision', sw.RevisionNumber())
        print('visible', sw.Visible)
        obj = sw.GetAddInObject('SwDrawingToolsAddin.Connect')
        print('addin', obj)
    except Exception as e:
        print('probe err', e)
