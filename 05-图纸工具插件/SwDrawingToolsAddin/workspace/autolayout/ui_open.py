import os, sys, time, shutil, subprocess, datetime
import win32com.client
from PIL import ImageGrab
src = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag\orig.slddrw'
dst = r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\autolayout\ui_auto_test.slddrw'
sw = win32com.client.GetActiveObject('SldWorks.Application')
try:
    ad = sw.ActiveDoc
    if ad is not None:
        sw.CloseDoc(ad.GetPathName())
except Exception as e:
    print('close active', e)
if os.path.exists(dst):
    os.remove(dst)
shutil.copyfile(src, dst)
r = sw.OpenDoc6(dst, 3, 1, '', 0, 0)
time.sleep(1.5)
raw = sw.ActiveDoc
print('doc', raw.GetPathName() if raw else None)
raw.ClearSelection2(True)
ok = raw.Extension.SelectByID2('工程图视图11', 'DRAWINGVIEW', 0, 0, 0, False, 0, None, 0)
print('selected view11', ok)
time.sleep(0.5)
img = ImageGrab.grab()
print('screen', img.size)
img.save(r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\autolayout\ui_initial.png')
