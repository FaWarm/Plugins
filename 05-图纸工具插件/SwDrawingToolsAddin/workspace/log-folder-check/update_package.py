import hashlib
import io
import json
import os
import datetime

root = os.path.join("D:", os.sep, "09-功能测试（临时文件）", "SW插件研究",
                    "05-图纸工具插件", "SwDrawingToolsAddin")
pkg = os.path.join(root, "workspace", "package")
src = os.path.join(root, "bin", "SwDrawingToolsAddin.dll")
dst = os.path.join(pkg, "SwDrawingToolsAddin-Setup", "files", "payload",
                   "SwDrawingToolsAddin.dll")
manifest_path = os.path.join(pkg, "SwDrawingToolsAddin-Setup", "files", "manifest.json")

data = open(src, "rb").read()
digest = hashlib.sha256(data).hexdigest()
with open(dst, "wb") as f:
    f.write(data)

m = json.load(io.open(manifest_path, encoding="utf-8"))
key = "files/payload/SwDrawingToolsAddin.dll"
m["files"][key] = {"sha256": digest, "bytes": len(data)}
m["dll_sha256"] = digest
now = datetime.datetime.now().astimezone()
m["dll_version_stamp"] = now.strftime("%Y%m%d-%H%M")
m["built_at"] = now.isoformat(timespec="seconds")
with io.open(manifest_path, "w", encoding="utf-8") as f:
    json.dump(m, f, ensure_ascii=False, indent=2)
    f.write("\n")
print("UPDATED", digest, len(data), m["dll_version_stamp"], m["built_at"])
