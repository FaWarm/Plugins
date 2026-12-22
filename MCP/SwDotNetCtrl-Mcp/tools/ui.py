"""Small Win32 UI helper: screenshot, click, type, key, window listing.
Usage via python.exe ui.py <command> [args...]
"""
import sys, time, ctypes
from PIL import ImageGrab
import win32gui, win32api, win32con, win32process

SHOT_DIR = r"D:\AI\MCP\SwDotNetCtrl-Mcp\shots"


def shot(name=None):
    if not name:
        name = "shot_%d.png" % int(time.time())
    if not name.endswith(".png"):
        name += ".png"
    import os
    path = os.path.join(SHOT_DIR, name)
    img = ImageGrab.grab(all_screens=False)
    img.save(path)
    print(path)
    return path


def windows():
    result = []

    def cb(hwnd, _):
        if win32gui.IsWindowVisible(hwnd):
            title = win32gui.GetWindowText(hwnd)
            if title:
                cls = win32gui.GetClassName(hwnd)
                rect = win32gui.GetWindowRect(hwnd)
                result.append((hwnd, cls, title, rect))

    win32gui.EnumWindows(cb, None)
    for hwnd, cls, title, rect in result:
        print("%s|%s|%s|%s" % (hwnd, cls, title, rect))


def find(needle):
    needle = needle.lower()
    found = []

    def cb(hwnd, _):
        if win32gui.IsWindowVisible(hwnd):
            title = win32gui.GetWindowText(hwnd)
            if needle in title.lower():
                found.append((hwnd, title, win32gui.GetWindowRect(hwnd)))

    win32gui.EnumWindows(cb, None)
    for hwnd, title, rect in found:
        print("%s|%s|%s" % (hwnd, title, rect))
    return found


def activate(needle):
    found = find(needle)
    if not found:
        print("NOT_FOUND")
        return False
    hwnd = found[0][0]
    try:
        win32gui.ShowWindow(hwnd, win32con.SW_RESTORE)
    except Exception:
        pass
    try:
        win32gui.SetForegroundWindow(hwnd)
    except Exception:
        # Attach thread input fallback
        fg = win32gui.GetForegroundWindow()
        t1 = win32process.GetWindowThreadProcessId(fg)[0]
        t2 = win32process.GetWindowThreadProcessId(hwnd)[0]
        if t1 != t2:
            ctypes.windll.user32.AttachThreadInput(t1, t2, True)
            win32gui.SetForegroundWindow(hwnd)
            ctypes.windll.user32.AttachThreadInput(t1, t2, False)
    time.sleep(0.4)
    print("ACTIVATED %s" % hwnd)
    return True


def click(x, y, double=False):
    x, y = int(x), int(y)
    win32api.SetCursorPos((x, y))
    time.sleep(0.15)
    win32api.mouse_event(win32con.MOUSEEVENTF_LEFTDOWN, 0, 0)
    time.sleep(0.05)
    win32api.mouse_event(win32con.MOUSEEVENTF_LEFTUP, 0, 0)
    if double:
        time.sleep(0.08)
        win32api.mouse_event(win32con.MOUSEEVENTF_LEFTDOWN, 0, 0)
        time.sleep(0.05)
        win32api.mouse_event(win32con.MOUSEEVENTF_LEFTUP, 0, 0)
    time.sleep(0.2)
    print("CLICK %s,%s double=%s" % (x, y, double))


def drag(x1, y1, x2, y2):
    win32api.SetCursorPos((int(x1), int(y1)))
    time.sleep(0.2)
    win32api.mouse_event(win32con.MOUSEEVENTF_LEFTDOWN, 0, 0)
    time.sleep(0.2)
    steps = 20
    for i in range(1, steps + 1):
        x = int(x1 + (x2 - x1) * i / steps)
        y = int(y1 + (y2 - y1) * i / steps)
        win32api.SetCursorPos((x, y))
        time.sleep(0.02)
    time.sleep(0.2)
    win32api.mouse_event(win32con.MOUSEEVENTF_LEFTUP, 0, 0)
    time.sleep(0.3)
    print("DRAG %s,%s -> %s,%s" % (x1, y1, x2, y2))


def rclick(x, y):
    x, y = int(x), int(y)
    win32api.SetCursorPos((x, y))
    time.sleep(0.1)
    win32api.mouse_event(win32con.MOUSEEVENTF_RIGHTDOWN, 0, 0)
    time.sleep(0.05)
    win32api.mouse_event(win32con.MOUSEEVENTF_RIGHTUP, 0, 0)
    time.sleep(0.2)
    print("RCLICK %s,%s" % (x, y))


VK = {
    "enter": win32con.VK_RETURN, "tab": win32con.VK_TAB, "esc": win32con.VK_ESCAPE,
    "back": win32con.VK_BACK, "delete": win32con.VK_DELETE, "space": win32con.VK_SPACE,
    "up": win32con.VK_UP, "down": win32con.VK_DOWN, "left": win32con.VK_LEFT,
    "right": win32con.VK_RIGHT, "home": win32con.VK_HOME, "end": win32con.VK_END,
    "f1": win32con.VK_F1, "f2": win32con.VK_F2, "f5": win32con.VK_F5,
}


def key(combo):
    parts = combo.lower().split("+")
    mods, main = [], parts[-1]
    for p in parts[:-1]:
        if p == "ctrl": mods.append(win32con.VK_CONTROL)
        elif p == "shift": mods.append(win32con.VK_SHIFT)
        elif p == "alt": mods.append(win32con.VK_MENU)
    vk = VK.get(main, ord(main.upper()) if len(main) == 1 else None)
    if vk is None:
        print("UNKNOWN_KEY " + main)
        return
    for m in mods:
        win32api.keybd_event(m, 0, 0, 0)
    win32api.keybd_event(vk, 0, 0, 0)
    time.sleep(0.05)
    win32api.keybd_event(vk, 0, win32con.KEYEVENTF_KEYUP, 0)
    for m in reversed(mods):
        win32api.keybd_event(m, 0, win32con.KEYEVENTF_KEYUP, 0)
    time.sleep(0.2)
    print("KEY " + combo)


def typetext(text):
    # Prefer clipboard paste; fall back to per-key typing if clipboard is locked.
    try:
        import win32clipboard
        for attempt in range(3):
            try:
                win32clipboard.OpenClipboard()
                break
            except Exception:
                time.sleep(0.2)
        else:
            raise RuntimeError("clipboard busy")
        win32clipboard.EmptyClipboard()
        win32clipboard.SetClipboardData(win32con.CF_UNICODETEXT, text)
        win32clipboard.CloseClipboard()
        key("ctrl+v")
        return
    except Exception:
        for ch in text:
            if ch.isdigit() or ch == ".":
                vk = ord(ch)
                win32api.keybd_event(vk, 0, 0, 0)
                win32api.keybd_event(vk, 0, win32con.KEYEVENTF_KEYUP, 0)
                time.sleep(0.05)
        print("TYPED_KEYS " + text)


def run(cmd, args):
    if cmd == "shot":
        shot(args[0] if args else None)
    elif cmd == "windows":
        windows()
    elif cmd == "find":
        find(args[0])
    elif cmd == "activate":
        activate(args[0])
    elif cmd == "click":
        click(args[0], args[1], len(args) > 2 and args[2] == "double")
    elif cmd == "rclick":
        rclick(args[0], args[1])
    elif cmd == "drag":
        drag(int(args[0]), int(args[1]), int(args[2]), int(args[3]))
    elif cmd == "key":
        key(args[0])
    elif cmd == "type":
        typetext(args[0])
    elif cmd == "sleep":
        time.sleep(float(args[0]))
        print("slept " + args[0])
    else:
        print("UNKNOWN_CMD " + cmd)


if __name__ == "__main__":
    run(sys.argv[1], sys.argv[2:])
