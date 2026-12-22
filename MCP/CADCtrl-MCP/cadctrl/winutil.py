"""Windows 窗口/进程工具：关闭 CAD 启动弹窗、PrintWindow 截图、进程清理。

对应踩坑清单：
- 1.1 启动后模态弹窗阻塞 COM：必须在连 COM 之前/过程中把弹窗点掉
- 3.3 截图：优先 PrintWindow（不依赖前台、不受遮挡）
"""

from __future__ import annotations

import glob
import logging
import os
import subprocess
import threading
import time

logger = logging.getLogger("cadctrl.win")

# 只自动关闭"明确会引起阻塞或已无意义"的弹窗类别。
# 刻意排除"保存/是否保存"类弹窗——自动点掉可能导致用户数据丢失。
_POPUP_KEYWORDS = (
    "图形修复", "修复", "Recovery",
    "许可证", "License", "授权",
    "警告", "Warning",
    "错误", "Error",
    "缺少", "Missing", "未找到", "Cannot find", "无法找到",
    "字体文件", "SHX", "指定字体", "替换字体",
    "代理信息", "Proxy",
    "教育版", "Educational", "试用", "Trial",
    "新建图形", "New Drawing",
    "版本不兼容", "不兼容版本",
)

_OK_BUTTON_TEXTS = ("确定", "是", "关闭", "继续", "重试", "OK", "Yes", "Close", "Continue", "Retry")


def kill_acad_processes(acad_names=("acad.exe",)) -> int:
    """强制结束全部 CAD 进程（仅在配置显式开启或用户要求时调用）"""
    killed = 0
    for name in acad_names:
        try:
            result = subprocess.run(
                ["taskkill", "/F", "/IM", name], capture_output=True, text=True, timeout=20
            )
            if result.returncode == 0:
                killed += 1
                logger.info("已结束进程 %s", name)
            else:
                logger.debug("taskkill %s 返回 %s: %s", name, result.returncode, (result.stderr or "").strip())
        except Exception as exc:
            logger.warning("结束进程 %s 失败: %s", name, exc)
    if killed:
        time.sleep(2)
    return killed


def _process_image(pid: int) -> str:
    """读取进程可执行文件路径（用于判断弹窗是否属于 acad.exe）"""
    try:
        import ctypes
        from ctypes import wintypes

        kernel32 = ctypes.windll.kernel32
        handle = kernel32.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
        if not handle:
            return ""
        try:
            buf = ctypes.create_unicode_buffer(1024)
            size = wintypes.DWORD(1024)
            if kernel32.QueryFullProcessImageNameW(handle, 0, buf, ctypes.byref(size)):
                return buf.value
            return ""
        finally:
            kernel32.CloseHandle(handle)
    except Exception:
        return ""


def _pid_of_window(hwnd: int) -> int:
    try:
        import win32process

        _, pid = win32process.GetWindowThreadProcessId(hwnd)
        return int(pid)
    except Exception:
        return 0


def _belongs_to_acad(hwnd: int) -> bool:
    pid = _pid_of_window(hwnd)
    if pid:
        image = _process_image(pid).lower()
        if os.path.basename(image) in ("acad.exe", "acadlt.exe", "gcad.exe", "zwcad.exe"):
            return True
        if image:
            return False
    # 进程查询被拒绝/失败时，按窗口标题兜底（避免漏关弹窗）
    try:
        import win32gui

        title = win32gui.GetWindowText(hwnd).lower()
    except Exception:
        return False
    markers = ("autocad", "autodesk", "浩辰", "中望", "gstarcad", "zwcad")
    return any(marker in title for marker in markers)


def _is_popup_title(title: str) -> bool:
    if not title:
        return False
    lowered = title.lower()
    return any(keyword in title or keyword.lower() in lowered for keyword in _POPUP_KEYWORDS)


def _click_ok_button(hwnd: int) -> bool:
    """在对话框内找 确定/OK/是 之类按钮并点击"""
    import win32con
    import win32gui

    clicked = False

    def enum_child(child, _):
        nonlocal clicked
        if clicked:
            return True
        try:
            cls = win32gui.GetClassName(child)
            text = (win32gui.GetWindowText(child) or "").strip()
            if cls == "Button" and text in _OK_BUTTON_TEXTS:
                win32gui.SendMessage(child, win32con.BM_CLICK, 0, 0)
                clicked = True
        except Exception:
            pass
        return True

    try:
        win32gui.EnumChildWindows(hwnd, enum_child, None)
    except Exception:
        pass
    return clicked


def _press_key(hwnd: int, vk: int) -> None:
    import win32con
    import win32gui

    try:
        win32gui.PostMessage(hwnd, win32con.WM_KEYDOWN, vk, 0)
        win32gui.PostMessage(hwnd, win32con.WM_KEYUP, vk, 0)
    except Exception:
        pass


def dismiss_popups_once(main_hwnds: set[int] | None = None) -> int:
    """扫一遍顶层窗口，关闭匹配的 CAD 弹窗；返回关闭数量"""
    try:
        import win32gui
    except ImportError:
        return 0

    main_hwnds = main_hwnds or set()
    targets: list[tuple[int, str]] = []

    def enum_top(hwnd, _):
        try:
            if hwnd in main_hwnds or not win32gui.IsWindowVisible(hwnd):
                return True
            title = win32gui.GetWindowText(hwnd) or ""
            if not _is_popup_title(title):
                return True
            if not _belongs_to_acad(hwnd):
                return True
            targets.append((hwnd, title))
        except Exception:
            pass
        return True

    try:
        win32gui.EnumWindows(enum_top, None)
    except Exception as exc:
        logger.debug("枚举窗口失败: %s", exc)
        return 0

    closed = 0
    for hwnd, title in targets:
        logger.info("检测到 CAD 弹窗，尝试关闭: %s", title[:80])
        _click_ok_button(hwnd)
        time.sleep(0.2)
        if win32gui.IsWindow(hwnd):
            _press_key(hwnd, 0x0D)  # Enter
            time.sleep(0.2)
        if win32gui.IsWindow(hwnd):
            _press_key(hwnd, 0x1B)  # Esc
            time.sleep(0.2)
        if not win32gui.IsWindow(hwnd):
            closed += 1
            logger.info("弹窗已关闭: %s", title[:80])
        else:
            logger.warning("弹窗未能关闭（可能仍需人工处理）: %s", title[:80])
    return closed


class PopupDismisser:
    """后台线程持续关闭 CAD 弹窗（启动、打开图纸期间使用）"""

    def __init__(self, duration: float = 60.0, interval: float = 1.0):
        self.duration = duration
        self.interval = interval
        self._stop = threading.Event()
        self._thread: threading.Thread | None = None
        self._main_hwnds: set[int] = set()

    def set_main_hwnd(self, hwnd: int | None) -> None:
        if hwnd:
            self._main_hwnds.add(int(hwnd))

    def _loop(self) -> None:
        deadline = time.time() + self.duration
        logger.info("弹窗清理线程启动（最长 %.0f 秒）", self.duration)
        while not self._stop.is_set() and time.time() < deadline:
            try:
                dismiss_popups_once(self._main_hwnds)
            except Exception as exc:
                logger.debug("弹窗清理异常: %s", exc)
            self._stop.wait(self.interval)
        logger.info("弹窗清理线程结束")

    def start(self) -> "PopupDismisser":
        self._thread = threading.Thread(target=self._loop, name="cad-popup-dismisser", daemon=True)
        self._thread.start()
        return self

    def stop(self) -> None:
        self._stop.set()
        if self._thread is not None:
            self._thread.join(timeout=2)

    def __enter__(self) -> "PopupDismisser":
        return self.start()

    def __exit__(self, exc_type, exc, tb) -> None:
        self.stop()


def find_acad_exe(configured: list[str] | None = None) -> str | None:
    """定位 acad.exe：配置 → 注册表 App Paths → 常见安装目录"""
    candidates: list[str] = []
    for path in configured or []:
        if path:
            candidates.append(os.path.expandvars(path))
    try:
        import winreg

        for hive in (winreg.HKEY_LOCAL_MACHINE, winreg.HKEY_CURRENT_USER):
            try:
                with winreg.OpenKey(
                    hive, r"SOFTWARE\Autodesk\AutoCAD", 0, winreg.KEY_READ
                ) as key:
                    pass
            except OSError:
                continue
        # App Paths 最直接
        for hive in (winreg.HKEY_LOCAL_MACHINE, winreg.HKEY_CURRENT_USER):
            try:
                with winreg.OpenKey(
                    hive,
                    r"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\acad.exe",
                ) as key:
                    candidates.append(winreg.QueryValue(key, None))
            except OSError:
                continue
    except Exception:
        pass

    patterns = [
        r"C:\Program Files\Autodesk\AutoCAD *\acad.exe",
        r"C:\Program Files (x86)\Autodesk\AutoCAD *\acad.exe",
        r"C:\SoftwareInstall\AutoCAD*\AutoCAD *\acad.exe",
    ]
    for pattern in patterns:
        matches = sorted(glob.glob(pattern), reverse=True)
        candidates.extend(matches)

    seen = set()
    for path in candidates:
        path = os.path.normpath(path) if path else ""
        if not path or path in seen:
            continue
        seen.add(path)
        if os.path.isfile(path):
            return path
    return None


def capture_window(hwnd: int):
    """用 PrintWindow 截取窗口（无需前台、不受遮挡），失败或全黑返回 None"""
    import ctypes
    import win32gui
    import win32ui
    from PIL import Image

    user32 = ctypes.windll.user32
    # 显式声明参数类型：句柄超过 2^31-1 时，ctypes 默认按 32 位 int 传参会溢出
    try:
        from ctypes import wintypes

        user32.PrintWindow.argtypes = [wintypes.HWND, wintypes.HDC, wintypes.UINT]
        user32.PrintWindow.restype = wintypes.BOOL
    except Exception:
        pass

    old_ctx = None
    try:
        user32.SetThreadDpiAwarenessContext.restype = ctypes.c_void_p
        old_ctx = user32.SetThreadDpiAwarenessContext(ctypes.c_void_p(-4))  # PER_MONITOR_AWARE_V2
    except Exception:
        pass

    hwnd_dc = mfc_dc = save_dc = bmp = None
    try:
        left, top, right, bottom = win32gui.GetWindowRect(hwnd)
        width, height = right - left, bottom - top
        if width <= 0 or height <= 0:
            return None
        hwnd_dc = win32gui.GetWindowDC(hwnd)
        mfc_dc = win32ui.CreateDCFromHandle(hwnd_dc)
        save_dc = mfc_dc.CreateCompatibleDC()
        bmp = win32ui.CreateBitmap()
        bmp.CreateCompatibleBitmap(mfc_dc, width, height)
        save_dc.SelectObject(bmp)
        if not user32.PrintWindow(hwnd, save_dc.GetSafeHdc(), 2):  # PW_RENDERFULLCONTENT
            return None
        info = bmp.GetInfo()
        img = Image.frombuffer(
            "RGB", (info["bmWidth"], info["bmHeight"]), bmp.GetBitmapBits(True), "raw", "BGRX", 0, 1
        )
        if img.convert("L").getextrema()[1] == 0:  # 全黑说明窗口没有真正绘制
            return None
        return img
    finally:
        import win32gui

        if bmp is not None:
            win32gui.DeleteObject(bmp.GetHandle())
        if save_dc is not None:
            save_dc.DeleteDC()
        if mfc_dc is not None:
            mfc_dc.DeleteDC()
        if hwnd_dc is not None:
            win32gui.ReleaseDC(hwnd, hwnd_dc)
        if old_ctx:
            try:
                user32.SetThreadDpiAwarenessContext(ctypes.c_void_p(old_ctx))
            except Exception:
                pass
