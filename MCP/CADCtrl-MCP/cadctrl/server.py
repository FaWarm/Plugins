"""CADCtrl MCP 服务器：注册全部工具、协议日志中间件、资源与提示词。"""

from __future__ import annotations

import argparse
import asyncio
import base64
import json
import logging
import os
import platform
import sys
import time
from typing import Annotated, Any, Dict, List, Optional, Union

from pydantic import Field

# Windows 控制台/嵌入式解释器的 UTF-8 兜底：部分流没有 reconfigure()，必须能力检测
if sys.platform == "win32" and os.environ.get("PYTHONIOENCODING") is None:
    for _stream in (sys.stdin, sys.stdout, sys.stderr):
        _reconfigure = getattr(_stream, "reconfigure", None)
        if _reconfigure is not None:
            try:
                _reconfigure(encoding="utf-8")
            except Exception:
                pass

from . import __version__
from .config import config_path, get_config
from .controller import CADController
from .logging_setup import log_files, sanitize, setup_logging, timed_tool
from .colors import color_to_index
from .models import (
    BBoxResult,
    BlockInfo,
    DrawingInfoResult,
    EntityInfo,
    EntityPropertiesResult,
    ExportEntitiesResult,
    FileResult,
    LayerInfo,
    ListBlocksResult,
    ListEntitiesResult,
    ListLayersResult,
    ListOpenDocumentsResult,
    OpenDocumentInfo,
    ServerInfoResult,
    ToolResult,
    ValueResult,
)

from mcp.server.mcpserver import MCPServer
from mcp.server.mcpserver.server import ServerMiddleware
from mcp.types import ImageContent, TextContent, ToolAnnotations

setup_logging()

logger = logging.getLogger("cadctrl.server")

CONFIG = get_config()
SERVER_NAME = str(CONFIG.get("server", {}).get("name", "CADCtrl MCP"))
SERVER_VERSION = str(CONFIG.get("server", {}).get("version", __version__))
controller = CADController()

INSTRUCTIONS = """CADCtrl MCP：在 Windows 上通过 COM 控制 AutoCAD（也兼容浩辰/中望）。

使用要点：
- 首次调用工具会自动连接/启动 CAD（冷启动约 20~40 秒），失败原因见返回值与 logs/cadctrl.log
- 绘图/编辑工具返回 entity_handles，可用于后续编辑与查询
- 颜色参数支持 ACI 索引(1-256)或中英文颜色名；不指定则随层(ByLayer)
- 画完建议用 cad_plot_png 导出 PNG 或 cad_screenshot 截图确认
- 出 PDF 用 cad_plot_pdf：默认按范围居中缩放适配；传 paper（如 "A0"）、scale（如 "1:5"）、window=[x1,y1,x2,y2] 可按标准图幅固定比例居中出图
- cad_get_entity_properties / cad_get_entity_bbox 提供 GetBoundingBox 真值框（训练数据/校验）
- cad_list_entities 是实时查询，与 CAD 文档同步，不依赖会话记录
- 需要执行未封装命令时用 cad_send_command（建议 _ 前缀英文命令）；LISP 用 cad_evaluate_lisp
- 排查问题先调用 cad_server_info，日志位置：logs/cadctrl.log、logs/tool_calls.jsonl、logs/fatal.log
"""


class RequestLogMiddleware(ServerMiddleware):
    """协议层日志：记录 initialize/tools/list/tools/call 的耗时与失败。

    只做观察，不改写请求。initialize 阶段绝不能发起 server→client 请求
    （会死锁），这里只写本地日志。
    """

    async def __call__(self, ctx, call_next):
        method = getattr(ctx, "method", "")
        request_id = getattr(ctx, "request_id", None)
        params = getattr(ctx, "params", None) or {}
        started = time.perf_counter()
        try:
            result = await call_next(ctx)
        except Exception as exc:
            logger.error(
                "请求失败 method=%s request_id=%s params=%s: %s",
                method, request_id, sanitize(params), exc,
            )
            raise
        duration_ms = (time.perf_counter() - started) * 1000
        if method == "tools/call":
            name = params.get("name") if isinstance(params, dict) else None
            logger.info("协议 tools/call name=%s request_id=%s 耗时=%.1fms", name, request_id, duration_ms)
        elif method in ("initialize", "tools/list", "resources/list", "prompts/list", "ping"):
            logger.info("协议 %s request_id=%s 耗时=%.1fms", method, request_id, duration_ms)
        elif request_id is not None:
            logger.debug("协议 %s request_id=%s 耗时=%.1fms", method, request_id, duration_ms)
        return result


mcp = MCPServer(
    name=SERVER_NAME,
    version=SERVER_VERSION,
    instructions=INSTRUCTIONS,
    debug=False,
    log_level=str(CONFIG.get("logging", {}).get("level", "INFO")).upper(),
    middleware=[RequestLogMiddleware()],
)

# ==================== 参数类型 ====================

Point = Annotated[List[float], Field(min_length=2, max_length=3, description="坐标 [x, y] 或 [x, y, z]")]
Points = Annotated[List[Point], Field(min_length=2, description="点集 [[x1,y1], [x2,y2], ...]")]
HatchPoints = Annotated[List[Point], Field(min_length=3, description="填充边界点集（至少 3 个点）")]
PosFloat = Annotated[float, Field(gt=0, description="正数")]
ArrayCount = Annotated[int, Field(ge=2, le=10000, description="阵列总数（含原实体，2~10000）")]
ColorArg = Union[int, str, None]


def tool(name: str, annotations: Optional[ToolAnnotations] = None):
    """注册工具并统一记录调用日志"""

    def decorator(fn):
        return mcp.tool(name=name, annotations=annotations)(timed_tool(name)(fn))

    return decorator


async def com(fn, *args, **kwargs):
    """在专用 COM 线程上执行（线程安全且不阻塞事件循环）"""
    return await controller.executor.run(fn, *args, **kwargs)


def _error(model, message: str, error: Optional[str] = None):
    kwargs: Dict[str, Any] = {"success": False, "message": message}
    if "error" in getattr(model, "model_fields", {}):
        kwargs["error"] = error or controller.last_connect_error or controller.last_error or None
    return model(**kwargs)


async def ensure_cad(model=ToolResult):
    """CAD 未运行则自动启动；失败返回对应模型的错误结果"""
    if controller.is_running():
        return None
    logger.info("CAD 未连接，自动启动...")
    await com(controller.start_cad)
    if controller.is_running():
        return None
    return _error(model, "CAD 未运行且自动启动失败，详见 logs/cadctrl.log")


def _handles_sync(entities) -> List[str]:
    return [str(h) for h in (CADController._safe_attr(e, "Handle") for e in entities) if h]


async def entity_result(entity, ok_message: str, fail_message: str) -> ToolResult:
    if entity is None:
        return _error(ToolResult, fail_message)
    handle = await com(CADController._safe_attr, entity, "Handle")
    return ToolResult(success=True, message=ok_message, entity_handles=[str(handle)] if handle else [])


async def entities_result(entities, ok_message: str, fail_message: str) -> ToolResult:
    if not entities:
        return _error(ToolResult, fail_message)
    handles = await com(_handles_sync, entities)
    return ToolResult(success=True, message=ok_message, entity_handles=handles)


# ==================== 绘图工具 ====================


@tool("cad_draw_line")
async def cad_draw_line(
    start: Point, end: Point, layer: Optional[str] = None, color: ColorArg = None,
    lineweight: Optional[float] = None,
) -> ToolResult:
    """在模型空间绘制直线（start/end 为端点坐标）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(controller.draw_line, start, end, layer, color_to_index(color), lineweight)
    return await entity_result(entity, "直线已绘制", "绘制直线失败")


@tool("cad_draw_polyline")
async def cad_draw_polyline(
    points: Points, closed: bool = False, layer: Optional[str] = None, color: ColorArg = None,
    lineweight: Optional[float] = None,
) -> ToolResult:
    """绘制多段线（closed=True 时闭合）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(controller.draw_polyline, points, closed, layer, color_to_index(color), lineweight)
    return await entity_result(entity, "多段线已绘制", "绘制多段线失败")


@tool("cad_draw_circle")
async def cad_draw_circle(
    center: Point, radius: PosFloat, layer: Optional[str] = None, color: ColorArg = None,
    lineweight: Optional[float] = None,
) -> ToolResult:
    """绘制圆"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(controller.draw_circle, center, radius, layer, color_to_index(color), lineweight)
    return await entity_result(entity, "圆已绘制", "绘制圆失败")


@tool("cad_draw_arc")
async def cad_draw_arc(
    center: Point, radius: PosFloat, start_angle: float, end_angle: float,
    layer: Optional[str] = None, color: ColorArg = None, lineweight: Optional[float] = None,
) -> ToolResult:
    """绘制圆弧（角度单位：度，逆时针为正）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(
        controller.draw_arc, center, radius, start_angle, end_angle, layer,
        color_to_index(color), lineweight,
    )
    return await entity_result(entity, "圆弧已绘制", "绘制圆弧失败")


@tool("cad_draw_ellipse")
async def cad_draw_ellipse(
    center: Point, major_axis: PosFloat, minor_axis: PosFloat, rotation: float = 0,
    layer: Optional[str] = None, color: ColorArg = None, lineweight: Optional[float] = None,
) -> ToolResult:
    """绘制椭圆（rotation 单位：度，长轴必须不小于短轴）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(
        controller.draw_ellipse, center, major_axis, minor_axis, rotation, layer,
        color_to_index(color), lineweight,
    )
    return await entity_result(entity, "椭圆已绘制", "绘制椭圆失败")


@tool("cad_draw_rectangle")
async def cad_draw_rectangle(
    corner1: Point, corner2: Point, layer: Optional[str] = None, color: ColorArg = None,
    lineweight: Optional[float] = None,
) -> ToolResult:
    """绘制矩形（两个对角点确定）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(controller.draw_rectangle, corner1, corner2, layer, color_to_index(color), lineweight)
    return await entity_result(entity, "矩形已绘制", "绘制矩形失败")


@tool("cad_draw_point")
async def cad_draw_point(
    position: Point, layer: Optional[str] = None, color: ColorArg = None,
) -> ToolResult:
    """绘制点实体"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(controller.draw_point, position, layer, color_to_index(color))
    return await entity_result(entity, "点已绘制", "绘制点失败")


@tool("cad_draw_text")
async def cad_draw_text(
    position: Point, text: str, height: PosFloat = 2.5, rotation: float = 0,
    layer: Optional[str] = None, color: ColorArg = None, style: Optional[str] = None,
) -> ToolResult:
    """添加单行文字（style 需先用 cad_create_text_style 创建）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(
        controller.draw_text, position, text, height, rotation, layer,
        color_to_index(color), style,
    )
    return await entity_result(entity, "文字已添加", "添加文字失败")


@tool("cad_draw_mtext")
async def cad_draw_mtext(
    position: Point, text: str, width: float = 0, height: Optional[PosFloat] = None,
    rotation: float = 0, layer: Optional[str] = None, color: ColorArg = None,
) -> ToolResult:
    """添加多行文字（width=0 表示不限制宽度）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(
        controller.draw_mtext, position, text, width, height, rotation, layer,
        color_to_index(color),
    )
    return await entity_result(entity, "多行文字已添加", "添加多行文字失败")


@tool("cad_draw_hatch")
async def cad_draw_hatch(
    points: HatchPoints, pattern_name: str = "SOLID", scale: PosFloat = 1.0,
    layer: Optional[str] = None, color: ColorArg = None,
) -> ToolResult:
    """绘制填充（边界点集至少 3 个；pattern_name 如 ANSI31/SOLID）"""
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(
        controller.draw_hatch, points, pattern_name, scale, layer, color_to_index(color)
    )
    return await entity_result(entity, "填充已绘制", "绘制填充失败")


@tool("cad_add_dimension")
async def cad_add_dimension(
    point1: Point, point2: Point, dim_type: str = "aligned",
    text_position: Optional[Point] = None, second_point: Optional[Point] = None,
    angle_degrees: float = 0, leader_length: Optional[float] = None, textheight: PosFloat = 5,
    layer: Optional[str] = None, color: ColorArg = None,
) -> ToolResult:
    """添加标注。

    dim_type: aligned（对齐）/linear（旋转线性，angle_degrees 控制方向）/
    diametric（直径）/radial（半径）/angular（角度，需要 second_point）。
    text_position 不指定时自动放在尺寸界线中点上方。
    """
    if (err := await ensure_cad()) is not None:
        return err
    entity = await com(
        controller.add_dimension, dim_type, point1, point2, text_position, second_point,
        angle_degrees, leader_length, textheight, layer, color_to_index(color),
    )
    return await entity_result(entity, f"{dim_type} 标注已添加", "添加标注失败")


# ==================== 编辑工具 ====================


@tool("cad_move_entity")
async def cad_move_entity(handle: str, displacement: Point) -> ToolResult:
    """按位移向量移动实体"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.move_entity, handle, displacement)
    return ToolResult(success=ok, message="实体已移动" if ok else f"移动句柄 {handle} 失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_copy_entity")
async def cad_copy_entity(handle: str, displacement: Point) -> ToolResult:
    """复制实体并平移（返回新实体句柄）"""
    if (err := await ensure_cad()) is not None:
        return err
    copy = await com(controller.copy_entity, handle, displacement)
    return await entity_result(copy, "实体已复制", f"复制句柄 {handle} 失败")


@tool("cad_rotate_entity")
async def cad_rotate_entity(handle: str, base_point: Point, angle_degrees: float) -> ToolResult:
    """绕基点旋转实体（度，逆时针为正）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.rotate_entity, handle, base_point, angle_degrees)
    return ToolResult(success=ok, message="实体已旋转" if ok else f"旋转句柄 {handle} 失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_scale_entity")
async def cad_scale_entity(handle: str, base_point: Point, scale_factor: PosFloat) -> ToolResult:
    """绕基点缩放实体（>1 放大，<1 缩小）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.scale_entity, handle, base_point, scale_factor)
    return ToolResult(success=ok, message="实体已缩放" if ok else f"缩放句柄 {handle} 失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_mirror_entity")
async def cad_mirror_entity(handle: str, point1: Point, point2: Point) -> ToolResult:
    """沿两点确定的镜像轴镜像（保留原实体，返回新实体句柄）"""
    if (err := await ensure_cad()) is not None:
        return err
    mirrored = await com(controller.mirror_entity, handle, point1, point2)
    return await entity_result(mirrored, "实体已镜像", f"镜像句柄 {handle} 失败")


@tool("cad_offset_entity")
async def cad_offset_entity(handle: str, distance: float) -> ToolResult:
    """偏移实体（正负值决定方向，返回新实体句柄列表）"""
    if (err := await ensure_cad()) is not None:
        return err
    entities = await com(controller.offset_entity, handle, distance)
    return await entities_result(entities, "实体已偏移", f"偏移句柄 {handle} 失败")


@tool("cad_array_linear_entity")
async def cad_array_linear_entity(handle: str, count: ArrayCount, displacement: Point) -> ToolResult:
    """线性阵列：沿位移向量方向复制 count-1 份（含原实体共 count 个）"""
    if (err := await ensure_cad()) is not None:
        return err
    entities = await com(controller.array_linear_entity, handle, count, displacement)
    return await entities_result(entities, f"已完成 {count} 个的线性阵列", f"阵列句柄 {handle} 失败")


@tool("cad_array_polar_entity")
async def cad_array_polar_entity(
    handle: str, count: ArrayCount, center: Point, total_angle_degrees: float = 360.0,
) -> ToolResult:
    """环形阵列：绕中心点复制 count-1 份"""
    if (err := await ensure_cad()) is not None:
        return err
    entities = await com(controller.array_polar_entity, handle, count, center, total_angle_degrees)
    return await entities_result(entities, f"已完成 {count} 个的环形阵列", f"阵列句柄 {handle} 失败")


@tool("cad_erase_entity", ToolAnnotations(destructiveHint=True))
async def cad_erase_entity(handle: str) -> ToolResult:
    """删除指定句柄的实体"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.erase_entity, handle)
    return ToolResult(success=ok, message="实体已删除" if ok else f"删除句柄 {handle} 失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_explode_entity")
async def cad_explode_entity(handle: str) -> ToolResult:
    """分解实体（块参照/多段线等），返回分解出的实体句柄"""
    if (err := await ensure_cad()) is not None:
        return err
    entities = await com(controller.explode_entity, handle)
    return await entities_result(entities, "实体已分解", f"分解句柄 {handle} 失败（该类型可能不可分解）")


@tool("cad_undo")
async def cad_undo() -> ToolResult:
    """撤销上一步操作（每次工具调用是一个独立撤销组）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.undo)
    return ToolResult(success=ok, message="已撤销" if ok else "撤销失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_redo")
async def cad_redo() -> ToolResult:
    """重做被撤销的操作"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.redo)
    return ToolResult(success=ok, message="已重做" if ok else "重做失败",
                       error=None if ok else (controller.last_error or None))


# ==================== 查询工具 ====================


@tool("cad_list_entities", ToolAnnotations(readOnlyHint=True))
async def cad_list_entities(
    entity_type: Optional[str] = None, limit: int = 50, include_bbox: bool = False,
) -> ListEntitiesResult:
    """列出模型空间实体（实时查询）。

    entity_type 精确过滤类型：line/circle/arc/polyline/text/mtext/hatch/dimension/block_reference；
    include_bbox=True 会为每个实体计算 GetBoundingBox（大图纸较慢）。
    """
    if (err := await ensure_cad(ListEntitiesResult)) is not None:
        return err
    result = await com(controller.list_entities, entity_type, limit, include_bbox)
    return ListEntitiesResult(
        success=True,
        message=f"模型空间共 {result['total']} 个实体，返回 {len(result['entities'])} 个",
        total=result["total"],
        returned=len(result["entities"]),
        entities=result["entities"],
    )


@tool("cad_get_entity_properties", ToolAnnotations(readOnlyHint=True))
async def cad_get_entity_properties(handle: str) -> EntityPropertiesResult:
    """按句柄查询实体详细属性（含 bbox 真值框与按类型几何信息）"""
    if (err := await ensure_cad(EntityPropertiesResult)) is not None:
        return err
    try:
        props = await com(controller.get_entity_properties, handle)
        return EntityPropertiesResult(success=True, message="查询成功", **props)
    except Exception as exc:
        logger.warning("查询句柄 %s 失败: %s", handle, exc)
        return _error(EntityPropertiesResult, f"查询句柄 {handle} 失败", str(exc))


@tool("cad_get_entity_bbox", ToolAnnotations(readOnlyHint=True))
async def cad_get_entity_bbox(handle: str) -> BBoxResult:
    """按句柄获取 GetBoundingBox 真值框 [minX, minY, maxX, maxY]"""
    if (err := await ensure_cad(BBoxResult)) is not None:
        return err
    try:
        info = await com(controller.get_entity_bbox, handle)
        return BBoxResult(success=True, message="查询成功", **info)
    except Exception as exc:
        return _error(BBoxResult, f"获取句柄 {handle} 包围盒失败", str(exc))


@tool("cad_list_layers", ToolAnnotations(readOnlyHint=True))
async def cad_list_layers() -> ListLayersResult:
    """列出所有图层（颜色、冻结/锁定/开关、是否当前层）"""
    if (err := await ensure_cad(ListLayersResult)) is not None:
        return err
    layers = await com(controller.list_layers)
    return ListLayersResult(success=True, message=f"共 {len(layers)} 个图层", layers=layers)


@tool("cad_list_blocks", ToolAnnotations(readOnlyHint=True))
async def cad_list_blocks() -> ListBlocksResult:
    """列出用户图块定义"""
    if (err := await ensure_cad(ListBlocksResult)) is not None:
        return err
    blocks = await com(controller.list_blocks)
    return ListBlocksResult(success=True, message=f"共 {len(blocks)} 个图块", blocks=blocks)


@tool("cad_get_drawing_info", ToolAnnotations(readOnlyHint=True))
async def cad_get_drawing_info() -> DrawingInfoResult:
    """当前图纸概况：文档名、实体/图层数、全图范围、按类型统计、已打开文档数"""
    if (err := await ensure_cad(DrawingInfoResult)) is not None:
        return err
    try:
        info = await com(controller.get_drawing_info)
        return DrawingInfoResult(success=True, message="查询成功", **info)
    except Exception as exc:
        return _error(DrawingInfoResult, "获取图纸概况失败", str(exc))


@tool("cad_get_system_variable", ToolAnnotations(readOnlyHint=True))
async def cad_get_system_variable(name: str) -> ValueResult:
    """读取系统变量（如 OSMODE/DIMSCALE/FILEDIA）"""
    if (err := await ensure_cad(ValueResult)) is not None:
        return err
    try:
        value = await com(controller.get_system_variable, name)
        return ValueResult(success=True, message=f"{name.upper()} = {value}", value=value)
    except Exception as exc:
        return _error(ValueResult, f"读取系统变量 {name} 失败", str(exc))


# ==================== 图层工具 ====================


@tool("cad_create_layer")
async def cad_create_layer(
    layer_name: str, color: Optional[int] = None, linetype: Optional[str] = None,
) -> ToolResult:
    """创建图层并设为当前层（已存在则直接激活；color 为 ACI 索引，linetype 如 CONTINUOUS）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.create_layer, layer_name, color, linetype)
    return ToolResult(success=ok, message=f"图层 {layer_name} 已就绪并设为当前层" if ok else f"创建图层 {layer_name} 失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_set_current_layer")
async def cad_set_current_layer(layer_name: str) -> ToolResult:
    """切换当前图层（必须已存在）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.set_current_layer, layer_name)
    return ToolResult(success=ok, message=f"当前图层已切换为 {layer_name}" if ok else f"图层 {layer_name} 不存在或切换失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_set_layer_properties")
async def cad_set_layer_properties(
    layer_name: str, color: Optional[int] = None, frozen: Optional[bool] = None,
    locked: Optional[bool] = None, on: Optional[bool] = None,
) -> ToolResult:
    """修改图层属性：颜色、冻结、锁定、可见性（只修改显式给出的字段）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.set_layer_properties, layer_name, color, frozen, locked, on)
    return ToolResult(success=ok, message=f"图层 {layer_name} 属性已更新" if ok else f"更新图层 {layer_name} 失败",
                       error=None if ok else (controller.last_error or None))


# ==================== 文字样式 ====================


@tool("cad_create_text_style")
async def cad_create_text_style(
    name: str, font_file: str, big_font_file: Optional[str] = None, height: float = 0,
) -> ToolResult:
    """创建/更新文字样式。

    SHX 中文必须同时给 big_font_file（如 gbcbig.shx），否则显示问号；
    font_file 如 simplex.shx / gbenor.shx / gdt.shx，height=0 表示可变字高。
    """
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.create_text_style, name, font_file, big_font_file, height)
    return ToolResult(success=ok, message=f"文字样式 {name} 已就绪" if ok else f"创建文字样式 {name} 失败",
                       error=None if ok else (controller.last_error or None))


# ==================== 图块工具 ====================


@tool("cad_create_block")
async def cad_create_block(block_name: str, base_point: Optional[Point] = None) -> ToolResult:
    """创建空图块定义（同名已存在则直接返回；图块内实体可用 cad_send_command 执行 BEDIT 编辑）"""
    if (err := await ensure_cad()) is not None:
        return err
    block = await com(controller.create_block, block_name, base_point)
    return await entity_result(block, f"图块 {block_name} 已就绪", f"创建图块 {block_name} 失败")


@tool("cad_insert_block")
async def cad_insert_block(
    block_name: str, position: Point, x_scale: float = 1.0, y_scale: float = 1.0,
    z_scale: float = 1.0, rotation_degrees: float = 0.0,
) -> ToolResult:
    """插入图块引用（返回图块引用实体句柄）"""
    if (err := await ensure_cad()) is not None:
        return err
    block_ref = await com(
        controller.insert_block, block_name, position, x_scale, y_scale, z_scale, rotation_degrees
    )
    return await entity_result(
        block_ref, f"图块 {block_name} 已插入", f"插入图块 {block_name} 失败（请确认图块已定义）"
    )


# ==================== 文档工具 ====================


@tool("cad_new_drawing", ToolAnnotations(destructiveHint=True))
async def cad_new_drawing() -> ToolResult:
    """新建空白图纸文档"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.new_drawing)
    return ToolResult(success=ok, message="新文档已创建" if ok else "新建文档失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_open_drawing", ToolAnnotations(destructiveHint=True))
async def cad_open_drawing(file_path: str, read_only: bool = False) -> ToolResult:
    """打开 DWG/DXF 图纸（自动关闭缺失字体等阻塞弹窗）"""
    if not controller.is_running():
        await com(controller.start_cad)
    if controller.app is None:
        return _error(ToolResult, "CAD 未运行且启动失败")
    try:
        ok = await com(controller.open_drawing, file_path, read_only)
    except FileNotFoundError as exc:
        return _error(ToolResult, str(exc))
    return ToolResult(success=ok, message=f"文档已打开: {file_path}" if ok else f"打开文档失败: {file_path}",
                       error=None if ok else (controller.last_error or None))


@tool("cad_activate_drawing")
async def cad_activate_drawing(target: str) -> ToolResult:
    """激活已打开的文档（target 为完整路径或文档名）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.activate_drawing, target)
    return ToolResult(success=ok, message=f"已激活: {target}" if ok else f"激活失败: {target}",
                       error=None if ok else (controller.last_error or None))


@tool("cad_list_open_drawings", ToolAnnotations(readOnlyHint=True))
async def cad_list_open_drawings() -> ListOpenDocumentsResult:
    """列出当前 CAD 会话中已打开的文档"""
    if (err := await ensure_cad(ListOpenDocumentsResult)) is not None:
        return err
    docs = await com(controller.list_open_drawings)
    return ListOpenDocumentsResult(success=True, message=f"共 {len(docs)} 个打开的文档",
                                   documents=docs)


@tool("cad_save_drawing", ToolAnnotations(destructiveHint=True))
async def cad_save_drawing(file_path: str, format: Optional[str] = None) -> FileResult:
    """保存当前图纸（覆盖同名文件；保存后校验文件真实落盘）。

    format 可选：dwg2018/dwg2013/dwg2010/dwg2007/dwg2000、dxf2018/dxf2013/dxf2010/dxf2007/dxf2000；
    不指定时按扩展名自动选择（DXF 会用格式码避免静默失败）。
    """
    if not controller.is_running():
        return _error(FileResult, "CAD 未运行，请先调用 cad_open_drawing 或 cad_new_drawing")
    try:
        info = await com(controller.save_drawing, file_path, format)
        return FileResult(success=True, message=f"图纸已保存: {info['path']}",
                          path=info["path"], size_bytes=info["size"])
    except Exception as exc:
        logger.error("保存图纸失败: %s", exc)
        return _error(FileResult, f"保存图纸失败: {exc}", str(exc))


@tool("cad_close_drawing", ToolAnnotations(destructiveHint=True))
async def cad_close_drawing(save: bool = False) -> ToolResult:
    """关闭当前文档（默认不保存；save=True 在未保存文档上可能弹保存对话框）"""
    if not controller.is_running():
        return _error(ToolResult, "CAD 未运行")
    ok = await com(controller.close_drawing, save)
    return ToolResult(success=ok, message="文档已关闭" if ok else "关闭文档失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_zoom_extents")
async def cad_zoom_extents() -> ToolResult:
    """缩放到全图范围（应用级 COM ZoomExtents，不经命令行，不会卡住）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.zoom_extents)
    return ToolResult(success=ok, message="已缩放到全图" if ok else "缩放全图失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_zoom_window")
async def cad_zoom_window(x1: float, y1: float, x2: float, y2: float) -> ToolResult:
    """缩放到模型坐标窗口 [x1,y1]-[x2,y2]（配合 cad_screenshot 查看图框/标题栏/标注等局部细节）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.zoom_window, x1, y1, x2, y2)
    return ToolResult(success=ok, message="已缩放到指定窗口" if ok else "缩放窗口失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_plot_png")
async def cad_plot_png(output_path: str) -> FileResult:
    """将模型空间渲染为 PNG（-ZOOM E + _PNGOUT，适合训练数据/效果确认）"""
    if (err := await ensure_cad(FileResult)) is not None:
        return err
    try:
        info = await com(controller.plot_png, output_path)
        return FileResult(success=True, message=f"PNG 已导出: {info['path']}",
                          path=info["path"], size_bytes=info["size"])
    except Exception as exc:
        logger.error("PNG 导出失败: %s", exc)
        return _error(FileResult, f"PNG 导出失败: {exc}", str(exc))


@tool("cad_plot_pdf")
async def cad_plot_pdf(
    output_path: str,
    paper: Optional[str] = None,
    scale: Optional[str] = None,
    window: Optional[List[float]] = None,
    landscape: bool = True,
) -> FileResult:
    """将模型空间输出为 PDF（Plot.PlotToFile + DWG To PDF.pc3）。

    默认按范围居中、缩放适配；传入 paper（如 "A0"/"A1"/"A2"）时按标准图幅输出，
    可选 scale（如 "1:5"）与 window=[x1,y1,x2,y2]（模型坐标窗口）按固定比例居中打印。
    """
    if (err := await ensure_cad(FileResult)) is not None:
        return err
    try:
        info = await com(
            controller.plot_pdf, output_path,
            paper=paper, scale=scale,
            window=tuple(window) if window else None,
            landscape=landscape,
        )
        extra = ""
        if info.get("media"):
            extra = f"（{info['media']} rot={info.get('rotation')}, scale={info.get('scale')}）"
        return FileResult(success=True, message=f"PDF 已导出: {info['path']}{extra}",
                          path=info["path"], size_bytes=info["size"])
    except Exception as exc:
        logger.error("PDF 导出失败: %s", exc)
        return _error(FileResult, f"PDF 导出失败: {exc}", str(exc))


@tool("cad_screenshot")
async def cad_screenshot():
    """截取 CAD 主窗口并返回 PNG 预览（先 PrintWindow，失败则屏幕截取）"""
    if not controller.is_running():
        await com(controller.start_cad)
    if not controller.is_running():
        return [TextContent(type="text", text="CAD 未运行且启动失败，无法截图")]
    png_bytes = await com(controller.screenshot)
    b64 = base64.b64encode(png_bytes).decode("utf-8")
    return [
        ImageContent(type="image", data=b64, mimeType="image/png"),
        TextContent(type="text", text="CAD 窗口截图（PNG）"),
    ]


@tool("cad_export_entities_json")
async def cad_export_entities_json(
    output_path: str, include_bbox: bool = True, limit: int = 0,
) -> ExportEntitiesResult:
    """导出模型空间实体为 JSON（含 GetBoundingBox 真值，limit=0 表示全部）"""
    if (err := await ensure_cad(ExportEntitiesResult)) is not None:
        return err
    try:
        info = await com(controller.export_entities_json, output_path, include_bbox, limit)
        return ExportEntitiesResult(
            success=True,
            message=f"已导出 {info['count']}/{info['total']} 个实体: {info['path']}",
            path=info["path"], size_bytes=info["size"], count=info["count"],
        )
    except Exception as exc:
        logger.error("导出实体 JSON 失败: %s", exc)
        return _error(ExportEntitiesResult, f"导出实体 JSON 失败: {exc}", str(exc))


# ==================== 命令直通 / 系统变量写入 ====================


@tool("cad_send_command", ToolAnnotations(destructiveHint=True))
async def cad_send_command(command: str) -> ToolResult:
    """直通 CAD 命令行（功能逃生舱）。

    示例："_.ZOOM E"、"EXPORTPDF"、"-PLOT"。建议用 "_" 前缀英文命令名兼容中文版。
    """
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.send_command, command)
    return ToolResult(success=ok, message=f"命令已提交: {command}" if ok else "命令执行失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_evaluate_lisp")
async def cad_evaluate_lisp(code: str) -> ValueResult:
    """执行 AutoLISP 表达式并返回结果（如 (getvar "DIMSCALE")）"""
    if (err := await ensure_cad(ValueResult)) is not None:
        return err
    try:
        raw = await com(controller.evaluate_lisp, code)
        value = raw
        if isinstance(raw, (tuple, list)):
            value = [str(item) for item in raw]
        elif raw is not None and not isinstance(raw, (int, float, str, bool)):
            value = str(raw)
        return ValueResult(success=True, message="LISP 执行成功", value=value)
    except Exception as exc:
        return _error(ValueResult, f"LISP 执行失败: {exc}", str(exc))


@tool("cad_run_script", ToolAnnotations(destructiveHint=True))
async def cad_run_script(script_path: str, wait_seconds: float = 2.0) -> ToolResult:
    """执行 .scr 脚本文件（SendScriptFile）"""
    if (err := await ensure_cad()) is not None:
        return err
    try:
        ok = await com(controller.run_script_file, script_path, wait_seconds)
    except FileNotFoundError as exc:
        return _error(ToolResult, str(exc))
    return ToolResult(success=ok, message=f"脚本已执行: {script_path}" if ok else "脚本执行失败",
                       error=None if ok else (controller.last_error or None))


@tool("cad_set_system_variable")
async def cad_set_system_variable(name: str, value: Union[int, float, str]) -> ToolResult:
    """设置系统变量（如 DIMSCALE=2、OSMODE=0、FILEDIA=0）"""
    if (err := await ensure_cad()) is not None:
        return err
    ok = await com(controller.set_system_variable, name, value)
    return ToolResult(success=ok, message=f"{name.upper()} 已设置为 {value}" if ok else f"设置 {name} 失败",
                       error=None if ok else (controller.last_error or None))


# ==================== 自检 ====================


@tool("cad_server_info", ToolAnnotations(readOnlyHint=True))
async def cad_server_info() -> ServerInfoResult:
    """服务器自检：版本、依赖、配置文件、日志路径、acad.exe、候选 ProgID、连接状态。

    排查任何问题前先调用本工具。
    """
    pywin32_ok = False
    try:
        import win32api  # noqa: F401

        pywin32_ok = True
    except Exception:
        pass
    try:
        from importlib.metadata import version as pkg_version

        mcp_version = pkg_version("mcp")
    except Exception:
        mcp_version = "unknown"
    try:
        progids, _ = controller.progid_candidates()
    except Exception:
        progids = []
    try:
        exe = controller.acad_exe_path()
    except Exception:
        exe = None
    files = log_files()
    return ServerInfoResult(
        success=True,
        message="服务器运行正常" if pywin32_ok else "pywin32 不可用，CAM 功能无法工作",
        version=SERVER_VERSION,
        python=f"{platform.python_version()} ({sys.executable})",
        platform=platform.platform(),
        pywin32_ok=pywin32_ok,
        mcp_version=mcp_version,
        config_path=config_path(),
        log_files=files,
        acad_exe=exe,
        progids=progids,
        cad_running=controller.is_running(),
        last_connect_error=controller.last_connect_error or None,
    )


# ==================== 资源与提示词 ====================


@mcp.resource(
    "drawing://current",
    name="当前 CAD 图纸",
    description="当前 CAD 文档的实时统计（实体数/图层数/文档名/连接状态）",
    mime_type="application/json",
)
async def current_drawing() -> str:
    try:
        stats = await com(controller.get_drawing_stats)
    except Exception as exc:
        stats = {"running": controller.is_running(), "error": str(exc)}
    return json.dumps(stats, ensure_ascii=False, default=str)


PROMPT_TEMPLATE = """你是 CADCtrl MCP 的 AutoCAD 助手。通过 cad_* 工具直接操作 CAD：

绘图：cad_draw_line/polyline/circle/arc/ellipse/rectangle/point/text/mtext/hatch、cad_add_dimension
编辑：cad_move/copy/rotate/scale/mirror/offset/array/erase/explode、cad_undo/redo
查询：cad_list_entities、cad_get_entity_properties、cad_get_entity_bbox、cad_get_drawing_info
图层：cad_create_layer、cad_set_current_layer、cad_set_layer_properties
文档：cad_new/open/activate/save/close_drawing、cad_zoom_extents/cad_zoom_window、cad_plot_png、cad_plot_pdf(paper/scale/window/landscape)、cad_screenshot、cad_export_entities_json
其他：cad_create_text_style、cad_send_command、cad_evaluate_lisp、cad_set_system_variable

约定：
- 每次修改后可用 cad_list_entities 或 cad_get_entity_properties 验证结果
- 训练/校验数据优先用 cad_get_entity_bbox 的 GetBoundingBox 真值
- 需要未封装功能时用 cad_send_command（英文命令加 _ 前缀）
- 出问题先调用 cad_server_info，并检查 logs/cadctrl.log 与 logs/tool_calls.jsonl
"""


@mcp.prompt(name="cad-assistant", description="AutoCAD 操作助手提示词")
def cad_assistant() -> str:
    return PROMPT_TEMPLATE.strip()


# ==================== 主入口 ====================


def _stdio_channel_problem() -> Optional[str]:
    """stdio 传输要求 stdin/stdout 是客户端拉起的真实管道"""
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.fileno()
        except Exception:
            return "当前 stdout/stderr 不是真实管道（可能是在 IDLE 等嵌入式解释器里运行）"
    try:
        if sys.stdout.isatty():
            return "当前 stdout 是终端窗口，MCP 客户端需要用管道与本进程通信"
    except Exception:
        pass
    return None


def main() -> None:
    parser = argparse.ArgumentParser(description="CADCtrl MCP 服务器")
    parser.add_argument("--transport", choices=["stdio", "streamable-http"], default=None)
    parser.add_argument("--host", default=None)
    parser.add_argument("--port", type=int, default=None)
    args = parser.parse_args()

    server_cfg = CONFIG.get("server", {})
    transport = args.transport or server_cfg.get("transport", "stdio")
    host = args.host or server_cfg.get("host", "127.0.0.1")
    port = args.port or int(server_cfg.get("port", 8730))

    logger.info("%s v%s 启动，transport=%s", SERVER_NAME, SERVER_VERSION, transport)
    if transport == "streamable-http":
        logger.info("Streamable HTTP 监听: http://%s:%s/mcp", host, port)
        mcp.run(transport="streamable-http", host=host, port=port)
    else:
        problem = _stdio_channel_problem()
        if problem:
            logger.warning(
                "提示：%s；MCP 客户端无法连上本进程。请让客户端按配置拉起本进程，"
                "或改用 --transport streamable-http", problem
            )
        mcp.run(transport="stdio")


if __name__ == "__main__":
    main()
