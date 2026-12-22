import asyncio, json
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

SERVER = r"D:/AI/MCP/SwDotNetCtrl-Mcp/bin/SwDotNetCtrl-Mcp.exe"
SRC_A = r"D:\09-功能测试（临时文件）\09-Solidwoks接入测试\3D模型与自动出图纸\除尘设备"
SRC_B = r"D:\09-功能测试（临时文件）\SW插件研究\02-模板库服务\template_lib\parts"
CODE_A = "RP-11-18C(把手)"
CODE_B = "RP-11-18D(脚杯板)"

async def main():
    async with stdio_client(StdioServerParameters(command=SERVER, args=[])) as (read, write):
        async with ClientSession(read, write) as s:
            await s.initialize()
            async def call(n, a):
                r = await s.call_tool(n, a)
                t = r.content[0].text if r.content else ''
                try:
                    d = json.loads(t)
                except Exception:
                    d = {}
                print("CALL", n, "isError=", r.isError, t[:260].replace("\n", " | "), flush=True)
                return d, r.isError

            ids = []
            a, _ = await call("swdotnet_tpl_source_add", {"label": "除尘设备源", "root_path": SRC_A, "note": "RP-11 系列原始模型"})
            ids.append(a.get("id"))
            b, _ = await call("swdotnet_tpl_source_add", {"label": "库内副本源", "root_path": SRC_B})
            ids.append(b.get("id"))
            await call("swdotnet_tpl_source_list", {})
            await call("swdotnet_tpl_source_set", {"code": CODE_A, "source_id": ids[0]})
            await call("swdotnet_tpl_source_set", {"code": CODE_B, "source_id": ids[1]})
            d, _ = await call("swdotnet_tpl_detail", {"code": CODE_A})
            print("DETAIL source=", json.dumps(d.get("source"), ensure_ascii=False), flush=True)
            # 有归属时删除应被拒绝
            await call("swdotnet_tpl_source_delete", {"source_id": ids[0]})
            # 取消归属后删除应成功
            await call("swdotnet_tpl_source_set", {"code": CODE_A, "source_id": 0})
            await call("swdotnet_tpl_source_set", {"code": CODE_B, "source_id": 0})
            await call("swdotnet_tpl_source_delete", {"source_id": ids[0]})
            await call("swdotnet_tpl_source_delete", {"source_id": ids[1]})
            await call("swdotnet_tpl_source_list", {})

asyncio.run(main())
