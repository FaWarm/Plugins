"""专用 COM 线程执行器。

Windows COM 的套间(Apartment)模型要求同一接口指针在创建它的线程上使用；
跨线程直接访问会调用失败甚至使进程崩溃。本执行器把所有 COM 调用串行化到
单一 STA 线程，既保证线程安全，也避免阻塞 asyncio 事件循环。
"""

from __future__ import annotations

import concurrent.futures
import logging
import queue
import threading

import pythoncom

from .com_utils import call_with_retry

logger = logging.getLogger("cadctrl.com")


class COMExecutor:
    def __init__(self) -> None:
        self._queue: "queue.Queue" = queue.Queue()
        self._thread = threading.Thread(target=self._worker, name="cad-com", daemon=True)
        self._thread.start()

    def _worker(self) -> None:
        # 整个进程生命周期只初始化一次 COM，不 CoUninitialize（保持套间存活）
        pythoncom.CoInitialize()
        logger.info("COM 线程已启动 (thread=%s)", threading.current_thread().name)
        while True:
            fn, args, kwargs, future = self._queue.get()
            if fn is None:
                future.set_result(True)
                break
            try:
                future.set_result(call_with_retry(fn, args, kwargs))
            except BaseException as exc:  # noqa: BLE001 - 异常原样传回调用线程
                future.set_exception(exc)
            finally:
                self._queue.task_done()

    def submit(self, fn, *args, **kwargs):
        """在 COM 线程上同步执行并返回结果（阻塞调用线程）"""
        if threading.current_thread() is self._thread:
            return fn(*args, **kwargs)
        future: concurrent.futures.Future = concurrent.futures.Future()
        self._queue.put((fn, args, kwargs, future))
        return future.result()

    async def run(self, fn, *args, **kwargs):
        """异步执行：把阻塞的 submit 放到线程池，避免阻塞事件循环"""
        try:
            import anyio
        except ImportError:  # pragma: no cover - mcp 依赖 anyio，正常必装
            return self.submit(fn, *args, **kwargs)
        return await anyio.to_thread.run_sync(lambda: self.submit(fn, *args, **kwargs))
