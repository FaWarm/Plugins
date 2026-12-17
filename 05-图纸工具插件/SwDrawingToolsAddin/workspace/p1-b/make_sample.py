import csv
import io

src = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\p1-b\check-report.txt"
dst = r"D:\09-功能测试（临时文件）\SW插件研究\05-图纸工具插件\SwDrawingToolsAddin\workspace\p1-b\manual-sample.csv"

rows = []
for line in io.open(src, encoding="utf-8-sig"):
    line = line.strip()
    if not line.startswith("["):
        continue
    head, _, rest = line.partition(" | ")
    obj, _, detail = rest.partition(" | ")
    parts = head.split()
    if len(parts) < 3:
        continue
    level = parts[0].strip("[]")
    code = parts[1]
    view = " ".join(parts[2:])
    rows.append(["实图", code, view, obj.strip(), "是", level, detail.strip(), "", "", ""])

controls = [
    ["构造对照", "D02", "端点相接", "水平线段端点接触竖直线段", "否", "", "CoreSmoke 断言不报交叉", "", "", ""],
    ["构造对照", "D02", "断开线", "间隙内竖线不与两侧线段相交", "否", "", "CoreSmoke 断言不报交叉", "", "", ""],
    ["构造对照", "D02", "斜向交叉", "两条斜线内部相交", "是", "", "CoreSmoke 断言检出", "", "", ""],
    ["构造对照", "D05", "压弧", "文字实际范围与圆弧内部相交", "是", "", "CoreSmoke 断言检出", "", "", ""],
    ["构造对照", "D01", "旋转文字", "旋转 90° 文字按有向范围不按轴对齐框", "否", "", "CoreSmoke 断言重叠率<0.8", "", "", ""],
]

with io.open(dst, "w", encoding="utf-8-sig", newline="") as f:
    writer = csv.writer(f)
    writer.writerow(["来源", "检查项", "视图/场景", "对象", "自动判定", "等级", "自动说明", "人工判定(是/否/无法判断)", "人工证据", "结论/备注"])
    writer.writerows(rows)
    writer.writerows(controls)

print("实图样本", len(rows), "构造对照", len(controls))
