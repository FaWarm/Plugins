"""对照回归：有基线的正常图纸（RP-11-6）应能识别映射标注、正常计算 changed。"""
import json, subprocess

EXE = r"D:\AI\MCP\SwDotNetCtrl-Mcp\bin\SwDotNetCtrl-Mcp.exe"
CODE = "RP-11-6(15导轨)"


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
call("swdotnet_tpl_set_param", {"session_id": sid, "name": "D1@草图1", "value": 35})

err, text = call("swdotnet_tpl_drawing_diff", {"session_id": sid})
diff = as_json(text).get("diff", {})
dw = diff.get("drawing", {})
print("DIFF standalone=", dw.get("standalone"), "dim_total=", dw.get("dim_total"),
      "dim_mapped=", dw.get("dim_mapped"))
print("changed=", diff.get("part_changes", {}).get("changed"))
print("insert=", diff.get("planned", {}).get("insert"))

err, text = call("swdotnet_tpl_drawing_apply", {"session_id": sid})
actions = as_json(text).get("actions", {})
print("APPLIED inserted=", len(actions.get("inserted", [])),
      "deleted=", len(actions.get("deleted", [])), "err=", err)

call("swdotnet_tpl_close", {"session_id": sid})
ok = (not dw.get("standalone") and dw.get("dim_mapped", 0) > 0 and not err)
print("=== RESULT:", "PASS" if ok else "FAIL")
