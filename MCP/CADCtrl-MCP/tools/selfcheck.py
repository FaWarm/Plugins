"""离线自检：不启动 AutoCAD，验证工具注册与 MCP 协议链路。

用法：python tools/selfcheck.py
"""

import json
import os
import sys

PROJECT_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
if PROJECT_DIR not in sys.path:
    sys.path.insert(0, PROJECT_DIR)

import anyio
from mcp import ClientSession
from mcp.shared.memory import create_client_server_memory_streams

from cadctrl import server as srv

EXPECTED_CORE = {
    "cad_draw_line", "cad_draw_polyline", "cad_draw_circle", "cad_add_dimension",
    "cad_move_entity", "cad_erase_entity", "cad_list_entities", "cad_get_entity_properties",
    "cad_create_layer", "cad_save_drawing", "cad_plot_png", "cad_screenshot",
    "cad_server_info",
}


async def check_registry() -> int:
    tools = await srv.mcp.list_tools()
    names = {t.name for t in tools}
    missing = EXPECTED_CORE - names
    assert not missing, f"缺少工具: {sorted(missing)}"
    dup = len(tools) != len(names)
    assert not dup, "工具名重复"
    for tool in tools:
        assert tool.input_schema.get("type") == "object", f"{tool.name} 输入 schema 异常"
    prompts = await srv.mcp.list_prompts()
    assert any(p.name == "cad-assistant" for p in prompts), "缺少提示词 cad-assistant"
    resources = await srv.mcp.list_resources()
    assert any(str(r.uri) == "drawing://current" for r in resources), "缺少资源 drawing://current"
    print(f"[ok] 工具 {len(tools)} 个，提示词 {len(prompts)} 个，资源 {len(resources)} 个")
    return len(tools)


async def check_protocol() -> None:
    low = srv.mcp._lowlevel_server
    async with create_client_server_memory_streams() as (client_streams, server_streams):
        client_read, client_write = client_streams
        server_read, server_write = server_streams

        async with anyio.create_task_group() as tg:

            async def serve() -> None:
                await low.run(server_read, server_write, low.create_initialization_options())

            tg.start_soon(serve)
            async with ClientSession(client_read, client_write) as session:
                await session.initialize()
                listed = await session.list_tools()
                assert any(t.name == "cad_server_info" for t in listed.tools)
                result = await session.call_tool("cad_server_info", {})
                assert not result.is_error, f"cad_server_info 失败: {result.content}"
                text = next(
                    (c.text for c in result.content if getattr(c, "type", "") == "text"), None
                )
                assert text, "cad_server_info 无文本输出"
                payload = json.loads(text)
                assert payload.get("success") is True, payload
                assert payload.get("pywin32_ok") is True, "pywin32 不可用"
                assert payload.get("log_files", {}).get("main"), "缺少日志路径"
                print(f"[ok] 协议链路正常，cad_server_info: version={payload.get('version')} "
                      f"cad_running={payload.get('cad_running')}")
            tg.cancel_scope.cancel()


def check_logs() -> None:
    log_dir = srv.CONFIG.get("logging", {}).get("directory", "logs")
    from cadctrl.config import resolve_path

    jsonl = os.path.join(resolve_path(log_dir), "tool_calls.jsonl")
    assert os.path.isfile(jsonl), f"未找到工具审计日志: {jsonl}"
    with open(jsonl, "r", encoding="utf-8") as f:
        lines = [json.loads(line) for line in f if line.strip()]
    assert any(rec.get("tool") == "cad_server_info" for rec in lines), "审计日志中缺少 cad_server_info 记录"
    last = lines[-1]
    print(f"[ok] 审计日志 {jsonl} 共 {len(lines)} 条，最后一条: {last.get('tool')} "
          f"ok={last.get('ok')} {last.get('duration_ms')}ms")


async def main() -> None:
    count = await check_registry()
    await check_protocol()
    check_logs()
    print(f"自检通过：{count} 个工具，无 AutoCAD 依赖。")


if __name__ == "__main__":
    anyio.run(main)
