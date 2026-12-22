import asyncio, json
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

SERVER = r"D:/AI/MCP/SwDotNetCtrl-Mcp/bin/SwDotNetCtrl-Mcp.exe"
CODE = "RP-11-6(15导轨)"

async def main():
    async with stdio_client(StdioServerParameters(command=SERVER, args=[])) as (read, write):
        async with ClientSession(read, write) as s:
            await s.initialize()

            async def call(name, args):
                r = await s.call_tool(name, args)
                text = r.content[0].text if r.content else ""
                try:
                    data = json.loads(text)
                except Exception:
                    data = {}
                print("CALL", name, "isError=", r.isError, text[:180].replace("\n", " | "), flush=True)
                return data

            for _ in range(20):
                health = await call("swdotnet_tpl_health", {})
                if health.get("sw_connected"):
                    break
                await asyncio.sleep(3)

            await call("swdotnet_tpl_close", {"session_id": 50})
            opened = await call("swdotnet_tpl_open", {"code": CODE})
            sid = opened.get("session_id")
            print("SESSION=", sid, flush=True)
            if not sid:
                return

            await call("swdotnet_tpl_set_param", {"session_id": sid, "name": "D1@草图1", "value": 35})
            result = await call("swdotnet_tpl_drawing_apply", {"session_id": sid})
            actions = result.get("actions") or {}
            diff = result.get("diff") or {}
            changes = diff.get("part_changes") or {}
            print("RESULT deleted=", len(actions.get("deleted") or []),
                  "changed=", changes.get("changed"),
                  "added=", changes.get("added"),
                  "removed=", changes.get("removed"),
                  "auto_opened=", result.get("drawing_auto_opened"), flush=True)
            await call("swdotnet_tpl_close", {"session_id": sid})

asyncio.run(main())
