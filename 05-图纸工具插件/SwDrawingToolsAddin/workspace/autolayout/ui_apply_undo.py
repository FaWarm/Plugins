import sys, time, os
sys.path.insert(0, r'D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\stroke-diag')
import diag, win32com.client, win32api, win32con
from PIL import ImageGrab

def click(x, y):
    win32api.SetCursorPos((x, y))
    win32api.mouse_event(win32con.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0)
    win32api.mouse_event(win32con.MOUSEEVENTF_LEFTUP, 0, 0, 0, 0)

def view_dims():
    sw = win32com.client.GetActiveObject('SldWorks.Application')
    raw = sw.ActiveDoc
    d = diag.mod.IDrawingDoc(raw._oleobj_)
    vps = d.GetViews()
    if len(vps) == 1 and isinstance(vps[0], tuple):
        vps = vps[0]
    for vp in vps:
        v = diag.mod.IView(vp._oleobj_)
        try:
            nm = v.Name
        except Exception:
            continue
        if nm != '工程图视图11':
            continue
        out = {}
        for dp in v.GetDisplayDimensions():
            dd = diag.mod.IDisplayDimension(dp._oleobj_)
            ann = diag.mod.IAnnotation(dd.GetAnnotation()._oleobj_)
            pos = ann.GetPosition()
            out[diag.dd_name(dd).split('@')[0]] = (round(pos[0]*1000, 2), round(pos[1]*1000, 2))
        return out
    return {}

before = view_dims()
print('BEFORE', {k: before[k] for k in ('RD3','RD5','RD32','RD34','RD58') if k in before})
click(1821, 287)  # 应用勾选
time.sleep(4)
after = view_dims()
print('AFTER ', {k: after[k] for k in ('RD3','RD5','RD32','RD34','RD58') if k in after})
ImageGrab.grab().save(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ui_applied.png'))
click(1557, 318)  # 撤销
time.sleep(4)
undone = view_dims()
print('UNDONE', {k: undone[k] for k in ('RD3','RD5','RD32','RD34','RD58') if k in undone})
ImageGrab.grab().save(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ui_undone.png'))
print('APPLY_CHANGED', sum(1 for k in before if k in after and abs(before[k][0]-after[k][0]) + abs(before[k][1]-after[k][1]) > 0.01))
print('UNDO_RESTORED', all(k in undone and abs(before[k][0]-undone[k][0]) + abs(before[k][1]-undone[k][1]) < 0.01 for k in before))
