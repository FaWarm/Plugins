import io

p = 'Services/DimLayoutEngine.cs'
s = io.open(p, encoding='utf-8-sig').read()
start = s.index('            // 第三阶段：文字压线')
end = s.index('                if (item.OldOffsetText)', start)
new = '''            // 第三阶段：文字压线（仅实际标注图线：尺寸线/尺寸界线/引线/符号框线）。
            // 非线性尺寸（半径/直径/角度/孔标注）默认不参与重叠移动，但文字压线属于国标可读性硬约束：
            // 开启压线整理后同样按最小位移避开，除非人工偏移文字或受边界/障碍限制。
            foreach (var item in items)
            {
                if (item.Hidden || item.Locked || item.Moved) continue;
                bool nonLinearPending = item.Skipped && item.Reason == "非线性尺寸（半径/直径/角度）保持原位";
                if (item.Skipped && !nonLinearPending) continue;
                if (!options.FixLineConflicts)
                {
                    if (!item.Skipped) item.Reason = "保持原位置";
                    continue;
                }
                List<TextRect> hitRects;
                List<DimItem> owners;
                List<Segment2D> hitSegs;
                if (!FindLineConflicts(item, space, textH, out hitRects, out owners, out hitSegs))
                {
                    if (!item.Skipped) item.Reason = "保持原位置";
                    continue;
                }
                if (nonLinearPending)
                {
                    item.Skipped = false;
                    item.Reason = "";
                }
                RecordLineConflict(item, hitRects, owners, hitSegs);
'''
s = s[:start] + new + s[end:]
io.open(p, 'w', encoding='utf-8-sig').write(s)
print('engine ok')

p = 'Tests/CoreSmoke.cs'
s = io.open(p, encoding='utf-8-sig').read()
anchor = '''            space.SheetLines.Add(new SheetLine { Segment = new Segment2D { X1 = 30, Y1 = 93, X2 = 70, Y2 = 93 } });
'''
assert anchor in s
insert = '''            // 非线性（半径/直径/角度）默认不动；开启压线整理后仍按国标避开穿字图线。
            var radial = Add(new List<DimItem>(), "R1", "R5", 50, 50);
            var radialItems = new List<DimItem> { radial };
            radialItems[0].TypeName = "Radial";
            var radialSpace = new LayoutSpace { Bounds = new double[] { 5, 5, 195, 195 } };
            radialSpace.SheetLines.Add(new SheetLine { Segment = new Segment2D { X1 = 50, Y1 = 40, X2 = 50, Y2 = 60 } });
            var lineOpts = new LayoutOptions { FixLineConflicts = true, IncludeNonLinear = false };
            DimLayoutEngine.Plan(radialItems, new double[] { 0, 0, 200, 200 }, lineOpts, radialSpace);
            Check(radial.Moved && radial.Reason.Contains("文字压线"), "非线性标注开启压线整理后也应避开穿字图线。");
            var radial2 = Add(new List<DimItem>(), "R2", "R5", 50, 50);
            var radialItems2 = new List<DimItem> { radial2 };
            radialItems2[0].TypeName = "Radial";
            DimLayoutEngine.Plan(radialItems2, new double[] { 0, 0, 200, 200 }, new LayoutOptions(), radialSpace);
            Check(radial2.Skipped && !radial2.Moved, "未开启压线整理时非线性标注保持原位。");
'''
s = s.replace(anchor, insert + anchor)
io.open(p, 'w', encoding='utf-8-sig').write(s)
print('test ok')
