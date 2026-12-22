#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""P0-B DWG 导出后外部核验。

用法: python verify_exported_dwg.py <input.dwg> [evidence.json]
通过时输出 VERIFY_OK 并退出 0；否则输出 FAILED: <原因> 并退出非 0。
第三个参数可传导出配置以核验图层线宽，不修改输入 DWG；证据 JSON 写到第二个参数指定路径。
"""
import json
import os
import shutil
import sys
import tempfile

import ezdxf

from postprocess_geometry_layers import find_tool, convert


def verify(src, spec=None):
    report = {"input": src, "status": "failed"}
    if not os.path.isfile(src) or os.path.getsize(src) == 0:
        raise RuntimeError("输入 DWG 不存在或为空: %s" % src)

    tool = find_tool("dwg2dxf")
    if not tool:
        raise RuntimeError("找不到 dwg2dxf，请设置 LIBREDWG_DIR")

    tmpdir = tempfile.mkdtemp(prefix="swdwg-verify-")
    try:
        dxf = os.path.join(tmpdir, "audit.dxf")
        convert(src, dxf, tool)
        doc = ezdxf.readfile(dxf)
        if spec and str(spec.get("enabled", True)).lower() != "false":
            errors = []
            checked = {}
            for name, row in spec["layers"].items():
                if row.get("lineweight") is None:
                    continue
                expected = round(float(row["lineweight"]) * 100)
                actual = doc.layers.get(name).dxf.lineweight if name in doc.layers else None
                checked[name] = actual
                if actual != expected:
                    errors.append(f"{name} 预期 {expected/100:.2f} mm 实际 " +
                                  ("缺层" if actual is None else {-1:"随层",-2:"随块",-3:"默认"}.get(actual,f"{actual/100:.2f} mm")))
            if errors:
                raise RuntimeError("图层线宽不符：" + "；".join(errors))
            report["lineweights"] = checked
            print("LINEWEIGHTS_OK", checked)
        entity_count = sum(1 for _ in doc.modelspace())
        layer_count = len(doc.layers)
        style_names = [d.dxf.name for d in doc.dimstyles]
        bad_colors = []
        for style in doc.dimstyles:
            for attr in ("dimclrd", "dimclre", "dimclrt"):
                try:
                    value = int(style.dxf.get(attr, 256))
                except (ValueError, TypeError, AttributeError):
                    continue
                # LibreDWG 的 dwg2dxf 会把 ByLayer(256) 编码成 0xC0xxxxxx/0xC2xxxxxx 负值；
                # 这是审计转换器的表示方式，不能据此判定 DWG 本身颜色损坏。
                if value < 0:
                    continue
                if value > 256:
                    bad_colors.append("%s.%s=%d" % (style.dxf.name, attr, value))
        report["entities"] = entity_count
        report["layers"] = layer_count
        report["dimstyles"] = len(style_names)
        if entity_count == 0:
            raise RuntimeError("DWG 模型空间没有实体")
        if layer_count == 0:
            raise RuntimeError("DWG 没有图层表")
        if not style_names:
            raise RuntimeError("DWG 没有标注样式")
        if bad_colors:
            raise RuntimeError("DIMSTYLE 颜色位编码异常: " + ", ".join(bad_colors[:8]))
        report["status"] = "passed"
        return report
    finally:
        shutil.rmtree(tmpdir, ignore_errors=True)


def main():
    if len(sys.argv) < 2:
        print("FAILED: 用法 verify_exported_dwg.py <input.dwg> [evidence.json]")
        return 2
    src = os.path.abspath(sys.argv[1])
    evidence = os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else None
    report = {"input": src, "status": "failed"}
    try:
        spec = None
        if len(sys.argv) > 3:
            with open(sys.argv[3],encoding="utf-8-sig") as f:
                spec=json.load(f)
        report = verify(src, spec)
        print("VERIFY_OK entities=%d layers=%d dimstyles=%d" %
              (report["entities"], report["layers"], report["dimstyles"]))
        code = 0
    except Exception as exc:
        report["error"] = str(exc)
        print("FAILED: %s" % exc)
        code = 1
    if evidence:
        try:
            with open(evidence, "w", encoding="utf-8") as handle:
                json.dump(report, handle, ensure_ascii=False, indent=2)
        except OSError:
            pass
    return code


if __name__ == "__main__":
    sys.exit(main())
