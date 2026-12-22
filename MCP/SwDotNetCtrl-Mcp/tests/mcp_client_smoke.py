"""用 MCP Python 客户端验证 SwDotNetCtrl-Mcp 的 stdio 通道。"""

import asyncio
import json
import sys

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

SERVER = r"D:/AI/MCP/SwDotNetCtrl-Mcp/bin/SwDotNetCtrl-Mcp.exe"


async def main() -> int:
    params = StdioServerParameters(command=SERVER, args=[])
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            init = await session.initialize()
            tools = await session.list_tools()
            info = await session.call_tool("swdotnet_server_info", {})
            health = await session.call_tool("swdotnet_tpl_health", {})
            health_data = json.loads(health.content[0].text)
            print("protocol:", init.protocolVersion)
            print("tools:", len(tools.tools))
            print("server_info_error:", info.isError)
            print("tpl_health_error:", health.isError)
            print("tpl_health_mode:", health_data.get("mode"))
            print("tpl_health_templates:", health_data.get("templates"))
            return 0 if len(tools.tools) >= 40 and not info.isError and not health.isError else 1


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
