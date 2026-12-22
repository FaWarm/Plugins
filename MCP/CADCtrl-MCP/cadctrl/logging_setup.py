"""日志体系：文本滚动日志 + 工具调用 JSONL 审计日志 + 崩溃日志。

设计目标（方便问题排查）：
- logs/cadctrl.log        主日志：启动、COM 操作、重连、错误堆栈（滚动 10MB x5）
- logs/tool_calls.jsonl   每个 MCP 工具调用一行 JSON：参数/耗时/结果/错误
- logs/fatal.log          faulthandler 捕获的 C 级崩溃（CAD COM 崩溃会导致进程直接退出）

注意：stdio 传输下 stdout 只能承载协议数据，所有日志只写 stderr 与文件。
"""

from __future__ import annotations

import datetime
import json
import logging
import logging.handlers
import os
import platform
import sys
import threading
import time
from dataclasses import dataclass
from typing import Any, Dict, Optional

from .config import get_config, resolve_path

_LOG_FILES: Optional["LogFiles"] = None
_FATAL_HANDLE = None
_HOOKS_INSTALLED = False


@dataclass
class LogFiles:
    directory: str
    main: str
    tool_jsonl: str
    fatal: str


class _RawMessageFormatter(logging.Formatter):
    """JSONL 日志：message 本身就是一行 JSON，原样输出"""

    def format(self, record: logging.LogRecord) -> str:
        return record.getMessage()


def _ensure_dir(path: str) -> bool:
    try:
        os.makedirs(path, exist_ok=True)
        probe = os.path.join(path, ".write_test")
        with open(probe, "w", encoding="utf-8") as f:
            f.write("ok")
        os.remove(probe)
        return True
    except OSError:
        return False


def resolve_log_dir() -> str:
    cfg = get_config().get("logging", {})
    env_dir = os.environ.get("CADCTRL_LOG_DIR")
    candidates = []
    if env_dir:
        candidates.append(os.path.abspath(env_dir))
    configured = cfg.get("directory") or "logs"
    candidates.append(resolve_path(configured))
    local_appdata = os.environ.get("LOCALAPPDATA") or os.path.expanduser("~")
    candidates.append(os.path.join(local_appdata, "CADCtrl-MCP", "logs"))
    for path in candidates:
        if _ensure_dir(path):
            return path
    return candidates[-1]


def setup_logging() -> LogFiles:
    """初始化日志（幂等：重复调用返回同一组文件路径）"""
    global _LOG_FILES
    if _LOG_FILES is not None:
        return _LOG_FILES

    cfg = get_config()
    log_cfg = cfg.get("logging", {})
    level_name = str(log_cfg.get("level", "INFO")).upper()
    level = getattr(logging, level_name, logging.INFO)
    max_bytes = int(log_cfg.get("max_bytes", 10 * 1024 * 1024))
    backup_count = int(log_cfg.get("backup_count", 5))

    log_dir = resolve_log_dir()
    main_path = os.path.join(log_dir, "cadctrl.log")
    jsonl_path = os.path.join(log_dir, "tool_calls.jsonl")
    fatal_path = os.path.join(log_dir, "fatal.log")

    root = logging.getLogger()
    root.setLevel(level)
    # 清掉可能存在的旧 handler（多次导入/测试进程场景）
    for handler in list(root.handlers):
        root.removeHandler(handler)

    fmt = logging.Formatter(
        "%(asctime)s %(levelname)-7s [%(name)s] %(message)s",
        datefmt="%Y-%m-%d %H:%M:%S",
    )
    file_handler = logging.handlers.RotatingFileHandler(
        main_path, maxBytes=max_bytes, backupCount=backup_count, encoding="utf-8"
    )
    file_handler.setFormatter(fmt)
    root.addHandler(file_handler)

    if sys.stderr is not None:
        stream_handler = logging.StreamHandler(stream=sys.stderr)
        stream_handler.setFormatter(fmt)
        root.addHandler(stream_handler)

    # 工具调用 JSONL 审计日志（独立文件，便于 grep/jq）
    tool_logger = logging.getLogger("cadctrl.tool")
    for handler in list(tool_logger.handlers):
        tool_logger.removeHandler(handler)
    tool_logger.setLevel(level)
    tool_logger.propagate = True
    if log_cfg.get("tool_jsonl", True):
        jsonl_handler = logging.handlers.RotatingFileHandler(
            jsonl_path, maxBytes=max_bytes, backupCount=backup_count, encoding="utf-8"
        )
        jsonl_handler.setFormatter(_RawMessageFormatter())
        tool_logger.addHandler(jsonl_handler)

    _install_faulthandler(fatal_path)
    _install_exception_hooks()

    _log_environment(log_dir, main_path, jsonl_path, fatal_path)
    _LOG_FILES = LogFiles(log_dir, main_path, jsonl_path, fatal_path)
    return _LOG_FILES


def log_files() -> Dict[str, str]:
    files = setup_logging()
    return {
        "directory": files.directory,
        "main": files.main,
        "tool_calls": files.tool_jsonl,
        "fatal": files.fatal,
    }


def _install_faulthandler(path: str) -> None:
    """把段错误/C 级崩溃栈写到 fatal.log（CAD COM 崩溃时进程可能来不及写 Python 日志）"""
    global _FATAL_HANDLE
    try:
        import faulthandler

        _FATAL_HANDLE = open(path, "a", encoding="utf-8")
        faulthandler.enable(file=_FATAL_HANDLE, all_threads=True)
    except Exception as exc:  # 日志能力缺失不应阻止服务启动
        logging.getLogger("cadctrl.logging").warning("faulthandler 启用失败: %s", exc)


def _install_exception_hooks() -> None:
    """兜底记录主线程/子线程/未捕获异常"""
    global _HOOKS_INSTALLED
    if _HOOKS_INSTALLED:
        return
    _HOOKS_INSTALLED = True
    log = logging.getLogger("cadctrl.crash")

    def _sys_hook(exc_type, exc_value, exc_tb):
        log.error("未捕获异常", exc_info=(exc_type, exc_value, exc_tb))

    def _thread_hook(args):
        if args.exc_type is SystemExit:
            return
        log.error(
            "线程未捕获异常 thread=%s",
            getattr(args.thread, "name", "?"),
            exc_info=(args.exc_type, args.exc_value, args.exc_traceback),
        )

    sys.excepthook = _sys_hook
    threading.excepthook = _thread_hook
    logging.captureWarnings(True)


def _log_environment(log_dir: str, main_path: str, jsonl_path: str, fatal_path: str) -> None:
    log = logging.getLogger("cadctrl")
    log.info("=" * 72)
    log.info("CADCtrl MCP 启动")
    log.info("时间: %s", datetime.datetime.now().isoformat(timespec="seconds"))
    log.info(
        "环境: python=%s (%s) platform=%s",
        platform.python_version(),
        sys.executable,
        platform.platform(),
    )
    try:
        import win32api  # noqa: F401
        import win32com

        log.info("pywin32: %s", getattr(win32api, "__file__", "?"))
        log.info("win32com: %s", getattr(win32com, "__file__", "?"))
    except Exception as exc:
        log.warning("pywin32 不可用: %s", exc)
    try:
        from importlib.metadata import version as pkg_version

        log.info("mcp SDK: %s", pkg_version("mcp"))
    except Exception:
        pass
    log.info("日志: main=%s", main_path)
    log.info("日志: tool_calls=%s", jsonl_path)
    log.info("日志: fatal=%s", fatal_path)


def sanitize(value: Any, _depth: int = 0) -> Any:
    """把工具参数转成可 JSON 序列化的安全结构（防止超大/循环引用刷爆日志）"""
    if _depth > 4:
        return "<max-depth>"
    if value is None or isinstance(value, (bool, int)):
        return value
    if isinstance(value, float):
        return value
    if isinstance(value, str):
        return value if len(value) <= 1000 else value[:1000] + f"...<{len(value)} chars>"
    if isinstance(value, (bytes, bytearray)):
        return f"<{len(value)} bytes>"
    if isinstance(value, dict):
        return {
            str(k): sanitize(v, _depth + 1)
            for k, v in list(value.items())[:50]
            if str(k).lower() not in ("ctx", "context")
        }
    if isinstance(value, (list, tuple)):
        items = [sanitize(v, _depth + 1) for v in list(value)[:50]]
        if len(value) > 50:
            items.append(f"...<+{len(value) - 50} items>")
        return items
    return f"<{type(value).__name__}>"


def summarize_result(result: Any) -> Dict[str, Any]:
    """提取工具返回值的关键字段，避免把完整结果写进审计日志"""
    summary: Dict[str, Any] = {}
    if result is None:
        return summary
    for attr in ("success", "message", "path", "count", "total", "returned"):
        value = getattr(result, attr, None)
        if value is not None:
            summary[attr] = sanitize(value)
    handles = getattr(result, "entity_handles", None)
    if handles is not None:
        summary["entity_handles"] = len(handles)
    if isinstance(result, (list, tuple)):
        summary["blocks"] = len(result)
        summary["content_types"] = [getattr(item, "type", type(item).__name__) for item in result]
    return summary


def log_tool_call(
    tool: str,
    args: Dict[str, Any],
    duration_ms: float,
    result: Any = None,
    error: Optional[BaseException] = None,
) -> None:
    """写一条工具调用审计日志（JSONL + 主日志）"""
    log = logging.getLogger("cadctrl.tool")
    payload: Dict[str, Any] = {
        "ts": datetime.datetime.now().isoformat(timespec="milliseconds"),
        "tool": tool,
        "duration_ms": round(duration_ms, 1),
        "ok": error is None and not (getattr(result, "success", True) is False),
        "args": sanitize(args or {}),
        "result": summarize_result(result),
    }
    if error is not None:
        payload["error"] = f"{type(error).__name__}: {error}"
    line = json.dumps(payload, ensure_ascii=False)
    if error is not None:
        log.error(line)
        log.exception("工具 %s 异常", tool)
    else:
        log.info(line)


def timed_tool(name: str):
    """工具注册装饰器：记录每次调用的参数、耗时、结果与异常堆栈"""

    def decorator(fn):
        import functools

        @functools.wraps(fn)
        async def wrapper(*args, **kwargs):
            started = time.perf_counter()
            try:
                result = await fn(*args, **kwargs)
            except BaseException as exc:
                log_tool_call(name, kwargs, (time.perf_counter() - started) * 1000, None, exc)
                raise
            log_tool_call(name, kwargs, (time.perf_counter() - started) * 1000, result)
            return result

        return wrapper

    return decorator
