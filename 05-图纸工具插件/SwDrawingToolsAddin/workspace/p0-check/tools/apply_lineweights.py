# -*- coding: utf-8 -*-
"""
把映射配置中的图层线宽写入 SolidWorks 导出的 DWG。

SolidWorks 的 SW990001 映射文件只支持图层颜色与线型，无法写图层线宽；
本脚本在导出后经 LibreDWG 转 DXF，用 ezdxf 修改 LAYER 表记录的 group 370
（单位 1/100 mm），同时把属于这些图层的实体线宽改为 BYLAYER，使图层线宽生效。

依赖：ezdxf + LibreDWG 的 dwg2dxf/dxf2dwg（自动查找，见 postprocess_geometry_layers.py）。
用法：python apply_lineweights.py <input.dwg> <lineweights.json> <output.dwg>
"""
import json
import os
import shutil
import sys
import tempfile

from postprocess_geometry_layers import find_tool, convert

BYLAYER = -1


def main():
    import ezdxf
    if len(sys.argv) < 4:
        print("用法: python apply_lineweights.py <input.dwg> <lineweights.json> <output.dwg>")
        return 2
    src = os.path.abspath(sys.argv[1])
    spec_path = os.path.abspath(sys.argv[2])
    dst = os.path.abspath(sys.argv[3])
    if not os.path.isfile(src):
        print("输入文件不存在:", src)
        return 2
    if not os.path.isfile(spec_path):
        print("线宽配置不存在:", spec_path)
        return 2

    with open(spec_path, "r", encoding="utf-8-sig") as fh:
        spec = json.load(fh)
    layers = spec.get("layers", {})
    if not isinstance(layers, dict) or not layers:
        print("线宽配置中没有 layers 项。")
        return 2

    work = tempfile.mkdtemp(prefix="sw-lineweight-")
    mid_dxf = os.path.join(work, "mid.dxf")
    out_dxf = os.path.join(work, "out.dxf")
    try:
        convert(src, mid_dxf, find_tool("dwg2dxf"))
        doc = ezdxf.readfile(mid_dxf)
        applied = 0
        missing = []
        values = {}
        for name, mm in layers.items():
            try:
                value = int(round(float(mm) * 100))
            except (TypeError, ValueError):
                continue
            if value < 0 or value > 21100:
                continue
            values[name] = value
            if name in doc.layers:
                doc.layers.get(name).dxf.lineweight = value
                applied += 1
            else:
                missing.append(name)

        # 属于已配置图层的实体使用 BYLAYER，避免实体自带线宽覆盖图层设置。
        bylayer = 0
        for layout in [doc.modelspace()] + list(doc.layouts):
            for ent in layout:
                if ent.dxf.layer not in values:
                    continue
                if ent.dxf.get("lineweight", BYLAYER) >= 0:
                    ent.dxf.lineweight = BYLAYER
                    bylayer += 1

        doc.saveas(out_dxf)
        convert(out_dxf, dst, find_tool("dxf2dwg"))
        print("图层线宽已写入: %d 层" % applied)
        if missing:
            print("DWG 中不存在的图层: " + ", ".join(missing))
        print("实体线宽改为 BYLAYER: %d 个" % bylayer)
        print("输出: " + dst)
        return 0
    except Exception as exc:
        print("线宽后处理失败: %s" % exc)
        return 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
