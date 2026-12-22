"""回归：独立标注图纸改 D1 后同步，不得补插尺寸、标注数保持不变。"""
import json, subprocess

EXE = r"D:\AI\MCP\SwDotNetCtrl-Mcp\bin\SwDotNetCtrl-Mcp.exe"
CODE = "CJ01006327防撞块2"
VALUE = 60


def call(name, args=None):
    req = {"jsonrpc": "2.0", "id": 1, "method": "tools/call",
           "params": {"name": name, "arguments": args or {}}}
    proc = subprocess.run([EXE], input=json.dumps(req) + "\n", capture_output=True,
                          text=True, encoding="utf-8", timeout=150)
    for line in proc.stdout.splitlines():
        try:
            r = json.loads(line)
        except Exception:
            continue
        if r.get("id") == 1:
            result = r.get("result", {})
            content = result.get("content", [{}])
            text = content[0].get("text", "") if content else str(r)
            return result.get("isError", False), text
    return True, "RAW:" + proc.stderr[:300]


def as_json(text):
    try:
        return json.loads(text)
    except Exception:
        return {}


err, text = call("swdotnet_tpl_open", {"code": CODE})
sid = as_json(text).get("session_id")
print("OPEN sid=", sid, "err=", err)
if not sid:
    print(text[:300]); raise SystemExit(1)
call("swdotnet_tpl_drawing_open", {"session_id": sid})

err, text = call("swdotnet_tpl_set_param", {"session_id": sid, "name": "D1@草图1", "value": VALUE})
print("SET_PARAM err=", err, text[:160].replace("\n", " "))

err, text = call("swdotnet_tpl_drawing_status", {"session_id": sid})
before = len(as_json(text).get("drawing", {}).get("dimensions", []))
print("DIM_BEFORE=", before)

err, text = call("swdotnet_tpl_drawing_diff", {"session_id": sid})
diff = as_json(text).get("diff", {})
print("DIFF standalone=", diff.get("drawing", {}).get("standalone"),
      "changed=", diff.get("part_changes", {}).get("changed"))

err, text = call("swdotnet_tpl_drawing_apply", {"session_id": sid})
print("APPLY err=", err)
result = as_json(text)
actions = result.get("actions", {})
print("inserted=", len(actions.get("inserted", [])),
      "deleted=", len(actions.get("deleted", [])),
      "fields=", actions.get("fields"))

err, text = call("swdotnet_tpl_drawing_status", {"session_id": sid})
after = len(as_json(text).get("drawing", {}).get("dimensions", []))
print("DIM_AFTER=", after)

call("swdotnet_tpl_close", {"session_id": sid})
ok = (before == after and len(actions.get("inserted", [])) == 0
      and len(actions.get("deleted", [])) == 0 and not err)
print("=== RESULT:", "PASS" if ok else "FAIL")
