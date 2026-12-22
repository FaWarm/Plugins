"""颜色工具：中英文颜色名/ACI 索引 → AutoCAD 颜色索引(ACI)。"""

from __future__ import annotations

from typing import Optional

_COLOR_MAP = {
    # 基本颜色
    "红色": 1, "yellow": 2, "黄色": 2, "green": 3, "绿色": 3,
    "cyan": 4, "青色": 4, "blue": 5, "蓝色": 5, "magenta": 6, "洋红色": 6,
    "white": 7, "白色": 7, "灰色": 8, "gray": 8, "grey": 8, "浅灰色": 9,
    "black": 250, "黑色": 250, "brown": 251, "棕色": 251,
    "orange": 30, "橙色": 30, "purple": 200, "紫色": 200,
    "pink": 221, "粉色": 221,
    # 常见英文别名
    "red": 1, "light gray": 9, "light grey": 9, "light gray ": 9,
}


def color_to_index(color) -> Optional[int]:
    """将颜色参数（名称或 1-256 索引）转换为 ACI；无法识别时返回 None（随层）"""
    if color is None:
        return None
    if isinstance(color, bool):  # bool 是 int 的子类，避免 True 被当作 1
        return None
    if isinstance(color, int):
        return color if 1 <= color <= 256 else None
    if isinstance(color, str):
        text = color.strip()
        if text.isdigit():
            num = int(text)
            return num if 1 <= num <= 256 else None
        mapped = _COLOR_MAP.get(text) or _COLOR_MAP.get(text.lower())
        return mapped
    return None
