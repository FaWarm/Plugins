"""为缺少 profile.json 的模板生成基线：从主库原始零件的新会话快照写入。"""
import json, os, sqlite3, subprocess

EXE = r"D:\AI\MCP\SwDotNetCtrl-Mcp\bin\SwDotNetCtrl-Mcp.exe"
DB = r"D:\09-功能测试（临时文件）\SW插件研究\02-模板库服务\template_lib\templates.db"
PROFILE = (r"D:\09-功能测试（临时文件）\SW插件研究\02-模板库服务\template_lib"
           r"\parts\CJ01006327防撞块2\profile.json")
SID = 62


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


conn = sqlite3.connect(DB)
copy_path = conn.execute("SELECT copy_path FROM edit_session WHERE id=?", (SID,)).fetchone()[0]
sha = conn.execute("SELECT model_sha256 FROM template WHERE id=23").fetchone()[0]
conn.close()
print("COPY=", copy_path)

err, text = call("swdotnet_part_snapshot", {"path": copy_path})
print("SNAPSHOT err=", err)
snap = as_json(text)
if err or not snap:
    print(text[:800])
    raise SystemExit(1)

dims = snap.get("dimensions")
items = dims.get("items", []) if isinstance(dims, dict) else (dims or [])
feats = snap.get("features")
fitems = feats.get("items", []) if isinstance(feats, dict) else (feats or [])
print("SNAP dims=", len(items), "features=", len(fitems))
if not items:
    print("keys=", list(snap.keys()), text[:600])
    raise SystemExit(2)

# 基线补充原始 SHA，便于溯源
snap.setdefault("file", {})
snap["file"]["sha256"] = sha
with open(PROFILE, "w", encoding="utf-8") as fh:
    json.dump(snap, fh, ensure_ascii=False, indent=2)
print("WROTE", PROFILE, os.path.getsize(PROFILE), "bytes")

err, text = call("swdotnet_tpl_close", {"session_id": SID})
print("CLOSE err=", err, text[:150])
