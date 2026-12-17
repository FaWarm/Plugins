# -*- coding: utf-8 -*-
"""
从标准模板 DWG 中提取文字样式、标注样式、引线样式（MLEADERSTYLE）与表格样式（TABLESTYLE），
生成可写入 dwg-style-profile.json 的 template_styles 配置。

用法：
  python extract_dwg_styles.py <template.dwg> [--profile <dwg-style-profile.json>]

不指定 --profile 时仅把提取结果打印为 JSON；指定时合并写入 profile 的 template_styles 字段。
依赖：ezdxf + LibreDWG dwg2dxf（与 polish_dwg.py 相同）。
"""
import datetime
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
from postprocess_geometry_layers import find_tool


def _sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def _jsonable(value):
    if isinstance(value, (str, int, float, bool)) or value is None:
        return value
    if hasattr(value, "x") and hasattr(value, "y"):
        z = getattr(value, "z", 0.0)
        return [float(value.x), float(value.y), float(z)]
    try:
        return float(value)
    except Exception:
        return str(value)


def _dxfattribs(entity):
    result = {}
    for key, value in entity.dxfattribs().items():
        if key in ("handle", "owner", "reactors", "xdictionary"):
            continue
        result[key] = _jsonable(value)
    return result


def _handle_name(doc, handle, kind):
    if not handle or str(handle) == "0":
        return ""
    try:
        ent = doc.entitydb.get(handle)
        if ent is None:
            return ""
        if kind == "style":
            return ent.dxf.name
        if kind == "linetype":
            return ent.dxf.name
        if kind == "block":
            name = ent.dxf.name
            return name
        if kind == "block_record":
            # BLOCK_RECORD 的 dxf.name 即块名
            return ent.dxf.name
    except Exception:
        return ""
    return ""


def _read_raw_object(dxf_path, encoding, handle):
    """读取 DXF 文本中指定 handle 的对象原始标签，返回 [(code, value), ...]。"""
    tags = []
    with open(dxf_path, "r", encoding=encoding, errors="replace") as fh:
        lines = fh.read().splitlines()
    start = None
    for i in range(0, len(lines) - 1, 2):
        if lines[i].strip() == "5" and lines[i + 1].strip().upper() == handle.upper():
            # 回退到该对象的 0 组起点
            j = i
            while j >= 2 and lines[j - 2].strip() != "0":
                j -= 2
            start = j - 2 if j >= 2 else 0
            break
    if start is None:
        return tags
    j = start
    while j < len(lines) - 1:
        code = lines[j].strip()
        value = lines[j + 1]
        if j > start and code == "0":
            break
        tags.append([int(code), value.rstrip("\r\n")])
        j += 2
    return tags


def _table_style_from_raw(tags):
    body = []
    began = False
    for code, value in tags:
        if code == 100 and value.strip() == "AcDbTableStyle":
            began = True
            body.append([code, value])
            continue
        if began:
            body.append([code, value])
    if not body:
        body = [list(t) for t in tags]
    name = ""
    direction = 0
    margins = []
    name_seen = False
    seen_40 = False
    seen_41 = False
    for code, value in body:
        text = str(value).strip()
        if code == 3 and not name:
            name = text
            name_seen = True
        elif code == 70 and direction == 0:
            try:
                direction = int(float(text))
            except Exception:
                pass
        elif name_seen and code == 40 and not seen_40:
            seen_40 = True
            try:
                margins.append(float(text))
            except Exception:
                margins.append(0.0)
        elif name_seen and code == 41 and not seen_41:
            seen_41 = True
            try:
                margins.append(float(text))
            except Exception:
                margins.append(0.0)
    return {
        "name": name,
        "direction": direction,
        "margins": margins,
        "raw": body,
    }


def _find_accoreconsole():
    env = os.environ.get("ACAD_CORE_CONSOLE", "").strip()
    candidates = []
    if env:
        candidates.append(env)
    candidates += [
        r"C:\SoftwareInstall\AutoCAD2021\AutoCAD 2021\accoreconsole.exe",
    ]
    for pattern in (
        r"C:\Program Files\Autodesk\AutoCAD*\accoreconsole.exe",
        r"C:\Program Files\Autodesk\AutoCAD *\accoreconsole.exe",
        r"C:\SoftwareInstall\AutoCAD*\AutoCAD *\accoreconsole.exe",
        r"D:\Program Files\Autodesk\AutoCAD*\accoreconsole.exe",
    ):
        candidates += sorted(__import__("glob").glob(pattern))
    for path in candidates:
        if path and os.path.isfile(path):
            return path
    return ""


def _convert_acad_dxf(src_dwg, out_dxf):
    """用 AutoCAD 核心控制台导出 DXF：TABLESTYLE 等对象只有 AutoCAD 自身 DXF 才是完整格式。"""
    console = _find_accoreconsole()
    if not console:
        return False
    work = tempfile.mkdtemp(prefix="sw-style-acad-")
    try:
        src_copy = os.path.join(work, "src.dwg")
        shutil.copyfile(src_dwg, src_copy)
        scr = os.path.join(work, "export.scr")
        with open(scr, "w", encoding="ascii") as fh:
            fh.write("FILEDIA\n0\n_.DXFOUT\n" + out_dxf + "\n16\n_.QUIT\n_Y\n")
        if os.path.exists(out_dxf):
            os.remove(out_dxf)
        proc = subprocess.run([console, "/i", src_copy, "/s", scr],
                              stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=240)
        return os.path.isfile(out_dxf) and os.path.getsize(out_dxf) > 0
    except Exception:
        return False
    finally:
        shutil.rmtree(work, ignore_errors=True)


def _extract_arrow_blocks(doc, block_names):
    blocks = []
    for name in sorted(set(n for n in block_names if n)):
        try:
            block = doc.blocks.get(name)
        except Exception:
            block = None
        if block is None:
            continue
        entities = []
        for ent in block:
            etype = ent.dxftype()
            if etype == "LINE":
                entities.append({
                    "type": "LINE",
                    "layer": ent.dxf.get("layer", "0"),
                    "color": int(ent.dxf.get("color", 256)),
                    "linetype": ent.dxf.get("linetype", "BYLAYER"),
                    "lineweight": int(ent.dxf.get("lineweight", -1)),
                    "start": _jsonable(ent.dxf.start),
                    "end": _jsonable(ent.dxf.end),
                })
            elif etype == "LWPOLYLINE":
                pts = [[float(x), float(y)] for x, y in ent.get_points("xy")]
                entities.append({
                    "type": "LWPOLYLINE",
                    "layer": ent.dxf.get("layer", "0"),
                    "color": int(ent.dxf.get("color", 256)),
                    "linetype": ent.dxf.get("linetype", "BYLAYER"),
                    "lineweight": int(ent.dxf.get("lineweight", -1)),
                    "closed": bool(ent.closed),
                    "const_width": float(ent.dxf.get("const_width", 0.0)),
                    "points": pts,
                })
            elif etype == "SOLID":
                entities.append({
                    "type": "SOLID",
                    "layer": ent.dxf.get("layer", "0"),
                    "color": int(ent.dxf.get("color", 256)),
                    "vtx0": _jsonable(ent.dxf.vtx0),
                    "vtx1": _jsonable(ent.dxf.vtx1),
                    "vtx2": _jsonable(ent.dxf.vtx2),
                    "vtx3": _jsonable(ent.dxf.vtx3),
                })
        base = _jsonable(block.block.dxf.base_point)
        blocks.append({"name": name, "base": base, "entities": entities})
    return blocks


def extract(src_dwg):
    import ezdxf

    work = tempfile.mkdtemp(prefix="sw-style-extract-")
    dxf = os.path.join(work, "template.dxf")
    try:
        if os.path.isfile(dxf):
            os.remove(dxf)
        if not _convert_acad_dxf(src_dwg, dxf):
            # 回退 LibreDWG；注意其 TABLESTYLE 为旧格式，AutoCAD 打开会被重置为默认值
            tool = find_tool("dwg2dxf")
            if not tool:
                raise RuntimeError("找不到 LibreDWG 工具 dwg2dxf，请设置 LIBREDWG_DIR。")
            proc = subprocess.run([tool, "-o", dxf, src_dwg], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
            if not os.path.isfile(dxf) or os.path.getsize(dxf) == 0:
                raise RuntimeError("dwg2dxf 转换失败: " + proc.stderr.decode("utf-8", "replace")[:300])
        doc = ezdxf.readfile(dxf)
        encoding = doc.encoding or "gbk"

        text_styles = []
        for style in doc.styles:
            attrs = _dxfattribs(style)
            attrs.pop("name", None)
            entry = {"name": style.dxf.name}
            entry.update(attrs)
            text_styles.append(entry)

        dim_styles = []
        for ds in doc.dimstyles:
            name = ds.dxf.name
            attrs = _dxfattribs(ds)
            attrs.pop("name", None)
            entry = {"name": name}
            entry.update(attrs)
            dim_styles.append(entry)

        # 引线样式：以 ACAD_MLEADERSTYLE 字典键名作为样式名（对象 group 3 可能重复）。
        leader_styles = []
        seen_leader = set()
        try:
            leader_dict = doc.rootdict.get("ACAD_MLEADERSTYLE")
            for key in leader_dict.keys():
                obj = leader_dict.get(key)
                if obj is None or obj.dxftype() != "MLEADERSTYLE":
                    continue
                name = key
                if name in seen_leader:
                    continue
                seen_leader.add(name)
                raw = _dxfattribs(obj)
                entry = {"name": name}
                for k, v in raw.items():
                    if k in ("name", "handle", "owner", "text_style_handle", "leader_linetype_handle",
                             "arrow_head_handle", "block_record_handle"):
                        continue
                    entry[k] = v
                entry["text_style"] = _handle_name(doc, raw.get("text_style_handle"), "style")
                entry["leader_linetype"] = _handle_name(doc, raw.get("leader_linetype_handle"), "linetype")
                entry["arrow_block"] = _handle_name(doc, raw.get("arrow_head_handle"), "block_record") or \
                    _handle_name(doc, raw.get("arrow_head_handle"), "block")
                entry["block_record"] = _handle_name(doc, raw.get("block_record_handle"), "block_record")
                leader_styles.append(entry)
        except Exception:
            pass
        if not leader_styles:
            for obj in doc.objects:
                if obj.dxftype() != "MLEADERSTYLE":
                    continue
                raw = _dxfattribs(obj)
                name = raw.get("name") or "Standard"
                if name in seen_leader:
                    continue
                seen_leader.add(name)
                entry = {"name": name}
                for k, v in raw.items():
                    if k in ("name", "handle", "owner", "text_style_handle", "leader_linetype_handle",
                             "arrow_head_handle", "block_record_handle"):
                        continue
                    entry[k] = v
                entry["text_style"] = _handle_name(doc, raw.get("text_style_handle"), "style")
                entry["leader_linetype"] = _handle_name(doc, raw.get("leader_linetype_handle"), "linetype")
                entry["arrow_block"] = ""
                entry["block_record"] = ""
                leader_styles.append(entry)

        table_styles = []
        seen_table = set()
        try:
            table_dict = doc.rootdict.get("ACAD_TABLESTYLE")
            for key in table_dict.keys():
                obj = table_dict.get(key)
                if obj is None or obj.dxftype() != "TABLESTYLE":
                    continue
                if key in seen_table:
                    continue
                seen_table.add(key)
                raw_tags = _read_raw_object(dxf, encoding, obj.dxf.handle)
                parsed = _table_style_from_raw(raw_tags)
                if not parsed.get("name"):
                    parsed["name"] = key
                table_styles.append(parsed)
        except Exception:
            pass

        # 标注样式引用的箭头块（_Open30/_Oblique/_DotSmall 等）一并保存，导出时补建。
        arrow_names = set()
        for ds in dim_styles:
            for key in ("dimblk", "dimblk1", "dimblk2", "dimldrblk"):
                name = ds.get(key)
                if isinstance(name, str) and name:
                    arrow_names.add(name)
        arrow_blocks = _extract_arrow_blocks(doc, arrow_names)

        try:
            active_dim_style = doc.header.get("$DIMSTYLE") or ""
        except Exception:
            active_dim_style = ""
        try:
            active_text_style = doc.header.get("$TEXTSTYLE") or ""
        except Exception:
            active_text_style = ""
        template_dimscale = None
        try:
            template_dimscale = float(doc.header.get("$DIMSCALE") or 0.0) or None
        except Exception:
            template_dimscale = None
        template_ltscale = None
        try:
            template_ltscale = float(doc.header.get("$LTSCALE") or 0.0) or None
        except Exception:
            template_ltscale = None

        result = {
            "source_dwg": os.path.abspath(src_dwg),
            "source_sha256": _sha256(src_dwg),
            "extracted_at": datetime.datetime.now().astimezone().isoformat(timespec="seconds"),
            "units": "mm",
            "template_scale_factor": template_dimscale,
            "template_ltscale": template_ltscale,
            "default_text_style": active_text_style or (text_styles[0]["name"] if text_styles else "Standard"),
            "default_dim_style": active_dim_style or (dim_styles[0]["name"] if dim_styles else "Standard"),
            "default_leader_style": "Standard" if any(x["name"] == "Standard" for x in leader_styles)
                else (leader_styles[0]["name"] if leader_styles else "Standard"),
            "default_table_style": table_styles[0]["name"] if table_styles else "Standard",
            "sync_dimscale_to_sheet": True,
            "text_styles": text_styles,
            "dim_styles": dim_styles,
            "leader_styles": leader_styles,
            "table_styles": table_styles,
            "arrow_blocks": arrow_blocks,
        }
        return result
    finally:
        shutil.rmtree(work, ignore_errors=True)


def main():
    if len(sys.argv) < 2:
        print("用法: python extract_dwg_styles.py <template.dwg> [--profile <profile.json>]")
        return 2
    src = os.path.abspath(sys.argv[1])
    if not os.path.isfile(src):
        print("模板 DWG 不存在:", src)
        return 2
    profile_path = None
    if "--profile" in sys.argv:
        idx = sys.argv.index("--profile")
        if idx + 1 < len(sys.argv):
            profile_path = os.path.abspath(sys.argv[idx + 1])
    result = extract(src)
    if not profile_path:
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return 0
    with open(profile_path, "r", encoding="utf-8-sig") as fh:
        profile = json.load(fh)
    profile["template_styles"] = result
    with open(profile_path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(profile, fh, ensure_ascii=False, indent=2)
        fh.write("\n")
    print("已写入模板样式: %s" % profile_path)
    print("文字样式 %d, 标注样式 %d, 引线样式 %d, 表格样式 %d, 箭头块 %d" % (
        len(result["text_styles"]), len(result["dim_styles"]), len(result["leader_styles"]),
        len(result["table_styles"]), len(result["arrow_blocks"])))
    return 0


if __name__ == "__main__":
    sys.exit(main())
