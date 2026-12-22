"""配置加载：进程内单例。

查找顺序：
1. 环境变量 CADCTRL_CONFIG 指定的文件
2. 项目根目录（cadctrl 包的上一级）的 config.json
3. 包目录内的 config.json
4. 内置默认值

配置支持深合并：文件里只写需要覆盖的字段即可。
"""

from __future__ import annotations

import copy
import json
import logging
import os
from functools import lru_cache
from typing import Any, Dict

logger = logging.getLogger("cadctrl.config")

PACKAGE_DIR = os.path.dirname(os.path.abspath(__file__))
PROJECT_DIR = os.path.dirname(PACKAGE_DIR)

DEFAULT_CONFIG: Dict[str, Any] = {
    "server": {
        "name": "CADCtrl MCP",
        "version": "1.0.0",
        "transport": "stdio",
        "host": "127.0.0.1",
        "port": 8730,
    },
    "cad": {
        "type": "AUTOCAD",
        "progid": "",
        "visible": True,
        "startup_wait_time": 20,
        "command_delay": 0.5,
        "connect_retry": 20,
        "connect_retry_delay": 0.5,
        # 默认不杀用户已打开的 CAD 进程；仅在明确配置为 true 时执行 taskkill
        "kill_existing_on_start": False,
        # COM 连接失败时，是否用 acad.exe 冷启动（并自动关闭启动弹窗）
        "cold_start": True,
        "dismiss_popups": True,
        "dismiss_timeout": 60,
        "acad_exe": [],
    },
    "logging": {
        "level": "INFO",
        "directory": "logs",
        "max_bytes": 10 * 1024 * 1024,
        "backup_count": 5,
        "tool_jsonl": True,
    },
    "output": {
        "directory": "./output",
        "default_filename": "cad_drawing.dwg",
    },
}


def _deep_merge(base: Dict[str, Any], override: Dict[str, Any]) -> Dict[str, Any]:
    """递归合并配置（override 优先，列表整体替换）"""
    merged = copy.deepcopy(base)
    for key, value in (override or {}).items():
        if isinstance(value, dict) and isinstance(merged.get(key), dict):
            merged[key] = _deep_merge(merged[key], value)
        else:
            merged[key] = value
    return merged


def _candidate_config_paths() -> list[str]:
    paths = []
    env_path = os.environ.get("CADCTRL_CONFIG")
    if env_path:
        paths.append(os.path.abspath(env_path))
    paths.append(os.path.join(PROJECT_DIR, "config.json"))
    paths.append(os.path.join(PACKAGE_DIR, "config.json"))
    return paths


def config_path() -> str:
    """返回实际使用的配置文件路径（不存在时返回预期的项目配置路径）"""
    for path in _candidate_config_paths():
        if os.path.isfile(path):
            return path
    return _candidate_config_paths()[-1]


@lru_cache(maxsize=1)
def get_config() -> Dict[str, Any]:
    """加载并缓存配置（进程内单例）"""
    for path in _candidate_config_paths():
        if not os.path.isfile(path):
            continue
        try:
            with open(path, "r", encoding="utf-8") as f:
                data = json.load(f)
            logger.info("配置加载成功: %s", path)
            return _deep_merge(DEFAULT_CONFIG, data)
        except Exception as exc:  # 配置损坏时退回默认值，不能因此起不来
            logger.error("配置加载失败(%s): %s，使用默认配置", path, exc)
            break
    logger.info("未找到配置文件，使用默认配置")
    return copy.deepcopy(DEFAULT_CONFIG)


def resolve_path(path: str) -> str:
    """相对路径以项目根目录为基准，避免随 MCP 客户端工作目录漂移"""
    if os.path.isabs(path):
        return path
    return os.path.abspath(os.path.join(PROJECT_DIR, path))
