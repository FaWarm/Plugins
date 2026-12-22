"""COM 调用的瞬态错误识别与调用级重试。

CAD 忙碌（执行命令/弹窗/重生成）时会短暂拒绝 COM 调用；对单次调用重试是
安全的，对整个业务方法重试则可能重复绘图（前半段已成功、后半段被拒），
因此重试粒度必须保持在"一次 COM 调用"。
"""

from __future__ import annotations

import logging
import time
from typing import Any, Callable

logger = logging.getLogger("cadctrl.com")

# RPC_E_CALL_REJECTED：CAD 忙碌拒绝调用
_RPC_E_CALL_REJECTED = -2147418111
# AutoCAD 瞬态保存错误（"保存文档时出错"）
_ACAD_SAVE_TRANSIENT = -2145320861
# 死引用：CAD 进程已退出/断开，重试无意义
DEAD_COM_HRESULTS = (-2147417848, -2147023174)


def is_retryable_com_error(exc: BaseException) -> bool:
    if getattr(exc, "hresult", None) == _RPC_E_CALL_REJECTED:
        return True
    info = tuple(getattr(exc, "excepinfo", None) or ())
    return _ACAD_SAVE_TRANSIENT in info


def is_retryable_attr_error(exc: BaseException, retry_attr: str | None) -> bool:
    """pywin32 动态派发会把"成员查找被拒"转换成 AttributeError（hresult 丢失）

    已知消息格式：
      - "Open.Close"（dynamic.py）
      - "'<COMObject Open>' object has no attribute 'Close'"（client/__init__.py）
    未指定成员名时一律不重试。
    """
    if not retry_attr or not isinstance(exc, AttributeError):
        return False
    msg = str(exc)
    return msg.endswith("." + retry_attr) or msg.endswith(f"attribute '{retry_attr}'")


def call_with_retry(
    fn: Callable[..., Any],
    args: tuple = (),
    kwargs: dict | None = None,
    retries: int = 20,
    delay: float = 0.5,
    retry_attr: str | None = None,
):
    """执行 COM 调用；忙碌或瞬态保存冲突时自动重试，其余异常原样抛出"""
    kwargs = kwargs or {}
    last_exc: BaseException | None = None
    for attempt in range(retries):
        try:
            return fn(*args, **kwargs)
        except Exception as exc:  # noqa: PERF203 - 需要逐次判断可重试性
            last_exc = exc
            retryable = is_retryable_com_error(exc) or is_retryable_attr_error(exc, retry_attr)
            if not retryable or attempt >= retries - 1:
                raise
            if attempt == 0:
                logger.debug("CAD 忙碌或保存冲突，COM 调用被拒，开始重试: %s", exc)
            time.sleep(delay)
    if last_exc is not None:  # pragma: no cover - 逻辑不可达
        raise last_exc
