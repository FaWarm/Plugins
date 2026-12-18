"""把独立几何复核结果回填到标注样本的判定列。
证据注明来源为 SVG 坐标独立重算，不冒充真人目视验收。"""
import csv
from pathlib import Path

out = Path(__file__).resolve().parent
review = {}
with (out / 'independent-review.csv').open(encoding='utf-8-sig') as f:
    for r in list(csv.reader(f))[1:]:
        review[int(r[0])] = (r[5], r[6], r[7])

path = out / '逐项复核.csv'
with path.open(encoding='utf-8-sig') as f:
    rows = list(csv.reader(f))

filled = 0
for i, row in enumerate(rows[1:], 1):
    if row[0] != '实图' or row[1] not in ('D02', 'D03', 'D05'):
        continue
    fig = row[12] if len(row) > 12 else ''
    if not fig.startswith('case-'):
        continue  # D07 越界此前已由 A0 坐标独立判为「是」
    idx = int(fig.split('-')[1].split('.')[0])
    if idx not in review:
        continue
    verdict, evidence, _ = review[idx]
    if verdict == '是':
        row[7] = '是'
        row[8] = '独立几何复核（SVG 坐标重算）：' + evidence
        row[9] = '独立几何复核确认命中；真人目视仍可复核'
    else:
        row[7] = '否'
        row[8] = '独立几何复核（SVG 坐标重算）：' + evidence
        row[9] = '独立几何复核判为否，与自动判定不一致，需真人确认'
    filled += 1

with path.open('w', encoding='utf-8-sig', newline='') as f:
    csv.writer(f).writerows(rows)
print(f'回填 {filled} 条')
