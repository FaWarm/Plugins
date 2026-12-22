"""MCP 工具的结构化输出模型（FastMCP 会据此生成 outputSchema）。"""

from __future__ import annotations

from typing import Any, Dict, List, Optional

from pydantic import BaseModel, Field


class ToolResult(BaseModel):
    """通用执行结果"""

    success: bool = Field(description="执行是否成功")
    message: str = Field(description="人类可读的结果说明")
    entity_handles: List[str] = Field(
        default_factory=list, description="本次操作涉及/产生的实体句柄，可用于后续编辑或查询"
    )
    error: Optional[str] = Field(default=None, description="失败时的错误信息")


class FileResult(BaseModel):
    """保存/导出类结果"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    path: Optional[str] = Field(default=None, description="输出文件绝对路径")
    size_bytes: int = Field(default=0, description="输出文件大小（字节）")
    error: Optional[str] = Field(default=None, description="失败原因")


class EntityInfo(BaseModel):
    """实体概要信息"""

    handle: str = Field(description="实体句柄（图纸内唯一）")
    entity_type: str = Field(description="友好类型名（line/circle/arc/text/dimension/block_reference等）")
    layer: Optional[str] = Field(default=None, description="所在图层")
    color: Optional[int] = Field(default=None, description="颜色索引 ACI")
    bbox: Optional[List[float]] = Field(
        default=None, description="包围盒 [minX, minY, maxX, maxY]（可选，按需计算）"
    )


class ListEntitiesResult(BaseModel):
    """实体列表查询结果"""

    success: bool = Field(description="查询是否成功")
    message: str = Field(description="结果说明")
    total: int = Field(default=0, description="模型空间实体总数")
    returned: int = Field(default=0, description="本次实际返回数量")
    entities: List[EntityInfo] = Field(default_factory=list, description="实体列表")


class EntityPropertiesResult(BaseModel):
    """实体详细属性"""

    success: bool = Field(description="查询是否成功")
    message: str = Field(description="结果说明")
    handle: str = Field(default="", description="实体句柄")
    entity_type: str = Field(default="", description="友好类型名")
    layer: Optional[str] = Field(default=None, description="所在图层")
    color: Optional[int] = Field(default=None, description="颜色索引")
    linetype: Optional[str] = Field(default=None, description="线型")
    lineweight: Optional[int] = Field(default=None, description="线宽")
    bbox: Optional[List[float]] = Field(
        default=None, description="包围盒 [minX, minY, maxX, maxY]（GetBoundingBox 真值）"
    )
    properties: Dict[str, Any] = Field(default_factory=dict, description="按实体类型而异的几何属性")
    error: Optional[str] = Field(default=None, description="失败原因")


class BBoxResult(BaseModel):
    """实体包围盒结果"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    handle: str = Field(default="", description="实体句柄")
    entity_type: str = Field(default="", description="实体类型")
    bbox: Optional[List[float]] = Field(default=None, description="[minX, minY, maxX, maxY]")
    width: Optional[float] = Field(default=None, description="宽度")
    height: Optional[float] = Field(default=None, description="高度")
    error: Optional[str] = Field(default=None, description="失败原因")


class LayerInfo(BaseModel):
    """图层信息"""

    name: str = Field(description="图层名称")
    color: Optional[int] = Field(default=None, description="图层颜色索引")
    linetype: Optional[str] = Field(default=None, description="图层线型名")
    lineweight_mm: Optional[Any] = Field(
        default=None, description="图层线宽（mm）；Default/缺省等非数值线宽保留 AutoCAD 枚举值"
    )
    is_current: bool = Field(default=False, description="是否当前图层")
    is_frozen: bool = Field(default=False, description="是否冻结")
    is_locked: bool = Field(default=False, description="是否锁定")
    is_on: bool = Field(default=True, description="是否打开（可见）")


class ListLayersResult(BaseModel):
    """图层列表"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    layers: List[LayerInfo] = Field(default_factory=list, description="图层列表")


class BlockInfo(BaseModel):
    """图块定义信息"""

    name: str = Field(description="图块名称")
    entity_count: int = Field(default=0, description="图块内实体数量")


class ListBlocksResult(BaseModel):
    """图块列表"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    blocks: List[BlockInfo] = Field(default_factory=list, description="图块列表")


class DrawingInfoResult(BaseModel):
    """当前图纸概况"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    document_name: Optional[str] = Field(default=None, description="文档名")
    full_name: Optional[str] = Field(default=None, description="文档完整路径（未保存时为空）")
    saved: bool = Field(default=True, description="是否已保存到磁盘")
    entity_count: int = Field(default=0, description="模型空间实体数")
    layer_count: int = Field(default=0, description="图层数")
    active_layer: Optional[str] = Field(default=None, description="当前图层")
    extents: Optional[List[float]] = Field(
        default=None, description="全图包围盒 [minX, minY, maxX, maxY]"
    )
    type_counts: Dict[str, int] = Field(default_factory=dict, description="按类型统计的实体数量")
    open_documents: int = Field(default=0, description="当前 CAD 会话打开的文档数")
    error: Optional[str] = Field(default=None, description="失败原因")


class OpenDocumentInfo(BaseModel):
    """已打开文档"""

    name: str = Field(description="文档名")
    full_name: Optional[str] = Field(default=None, description="完整路径")
    active: bool = Field(default=False, description="是否活动文档")


class ListOpenDocumentsResult(BaseModel):
    """已打开文档列表"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    documents: List[OpenDocumentInfo] = Field(default_factory=list, description="文档列表")


class ValueResult(BaseModel):
    """返回单个值的查询结果（系统变量/AutoLISP 表达式）"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    value: Any = Field(default=None, description="返回值")
    error: Optional[str] = Field(default=None, description="失败原因")


class ExportEntitiesResult(FileResult):
    """导出实体 JSON 的结果"""

    count: int = Field(default=0, description="导出的实体数量")


class ServerInfoResult(BaseModel):
    """服务器自检信息（排查问题时先调用它）"""

    success: bool = Field(description="是否成功")
    message: str = Field(description="结果说明")
    version: str = Field(default="", description="服务器版本")
    python: str = Field(default="", description="Python 版本与解释器路径")
    platform: str = Field(default="", description="操作系统")
    pywin32_ok: bool = Field(default=False, description="pywin32 是否可用")
    mcp_version: str = Field(default="", description="mcp SDK 版本")
    config_path: str = Field(default="", description="实际配置文件")
    log_files: Dict[str, str] = Field(default_factory=dict, description="日志文件路径")
    acad_exe: Optional[str] = Field(default=None, description="将用于冷启动的 acad.exe")
    progids: List[str] = Field(default_factory=list, description="候选 COM ProgID")
    cad_running: bool = Field(default=False, description="当前是否已连接 CAD")
    last_connect_error: Optional[str] = Field(default=None, description="最近一次连接失败原因")
