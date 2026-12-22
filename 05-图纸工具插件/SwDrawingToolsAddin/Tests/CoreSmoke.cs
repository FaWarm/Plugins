using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;

namespace SwDrawingToolsAddin.Smoke
{
    /// <summary>
    /// 离线冒烟：不连接 SolidWorks，验证尺寸布局算法、样式映射生成、字体映射合并。
    /// </summary>
    public static class CoreSmoke
    {
        public static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--layout")
            {
                TestLayout();
                TestAutoLayout();
                TestMovedLinesAgainstText();
                TestSeparatedDuplicates();
                TestLayoutSpace();
                TestTextGeometry();
                TestAvoidanceAndPages();
                Console.WriteLine("CoreSmoke layout OK");
                return 0;
            }
            string temp = Path.Combine(Path.GetTempPath(), "SwDrawingToolsSmoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var export = new ExportResult();
                var publish = typeof(ExportResult).Assembly.GetType("SwDrawingToolsAddin.DwgPostProcessor")
                    .GetMethod("Publish", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                string raw = Path.Combine(temp,"raw.dwg"), staged = raw + ".tmp";
                File.WriteAllText(raw,"raw");
                File.WriteAllText(staged,"finished");
                var locked = new ExportResult { OutputPath = raw };
                using (File.Open(raw,FileMode.Open,FileAccess.Read,FileShare.Read))
                    publish.Invoke(null,new object[] { staged,raw,locked });
                Check(locked.OutputPath != raw && File.ReadAllText(locked.OutputPath) == "finished" &&
                    File.ReadAllText(raw) == "raw","Locked DWG fallback");
                if (!export.Summary.StartsWith("导出失败")) throw new Exception("Missing DWG");
                export.OutputPath = "sample.dwg";
                if (!export.Summary.StartsWith("部分成功")) throw new Exception("Incomplete polish");
                export.PolishComplete = true;
                if (!export.Summary.StartsWith("导出完成")) throw new Exception("Completed export");
                export.RecoveryFailed = true;
                if (!export.Summary.StartsWith("部分成功")) throw new Exception("Recovery failure");
                var defaults = DwgExportOptions.FromProfile(ToolsJson.Parse("{}"));
                if (!defaults.UseMapping || defaults.FontMode != 0 || defaults.LineStyles != 0)
                    throw new Exception("Export defaults");
                var config = ToolsJson.Parse("{'export':{'fonts':1,'use_mapping':false}}");
                var snapshot = DwgExportOptions.FromProfile(config);
                config.Clear();
                if (snapshot.UseMapping || snapshot.FontMode != 1) throw new Exception("Export snapshot");
                foreach (string bad in new[] { "[]", "{'fonts':'bad'}", "{'line_styles':-1}",
                    "{'dwg_version':'invalid'}", "{'use_mapping':'maybe'}" })
                {
                    try { DwgExportOptions.FromProfile(ToolsJson.Parse("{'export':" + bad + "}")); }
                    catch (InvalidDataException) { continue; }
                    throw new Exception("Invalid export accepted: " + bad);
                }
                TestLayout();
                TestAutoLayout();
                TestMovedLinesAgainstText();
                TestSeparatedDuplicates();
                TestLayoutSpace();
                TestMapping(temp);
                TestProfileEditor(temp);
                TestTemplateStyles(temp);
                TestFontMap(temp);
                TestCheckRules();
                TestTextGeometry();
                TestRegionClassification();
                TestAvoidanceAndPages();
                TestExportVerification(temp);
                TestBatch(temp);
                var axis = new CheckRules.Axis(false, 5, 10, 0);
                Check(axis.Crosses(new CheckRules.Axis(true, 3, 0, 10)), "Interior crossing");
                Check(!axis.Crosses(new CheckRules.Axis(true, 0, 0, 10)), "Endpoint contact");
                Check(axis.TooClose(new CheckRules.Axis(false, 9, 4, 12), 5), "Spacing below limit");
                Check(!axis.TooClose(new CheckRules.Axis(false, 10, 4, 12), 5), "Gap at threshold");
                Check(!axis.TooClose(new CheckRules.Axis(false, 8, 12, 16), 5), "Disjoint span");
                TestPythonOutputEncoding(temp);
                Console.WriteLine("CoreSmoke OK");
                return 0;
            }
            catch (Exception exc)
            {
                Console.Error.WriteLine(exc.ToString());
                return 1;
            }
            finally
            {
                if (Environment.GetEnvironmentVariable("SWSMOKE_KEEP") == "1")
                {
                    Console.WriteLine("Smoke temp kept: " + temp);
                }
                else
                {
                    try { Directory.Delete(temp, true); }
                    catch (Exception) { }
                }
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static bool Close(double a, double b)
        {
            return Math.Abs(a - b) < 0.01;
        }

        private static int CountOccurrences(string text, string token)
        {
            int n = 0, at = 0;
            while ((at = text.IndexOf(token, at, StringComparison.Ordinal)) >= 0) { n++; at += token.Length; }
            return n;
        }

        private static DimItem Add(List<DimItem> items, string name, string text, double x, double y)
        {
            var item = new DimItem();
            item.Name = name;
            item.Text = text;
            item.OldX = x;
            item.OldY = y;
            item.NewX = x;
            item.NewY = y;
            items.Add(item);
            return item;
        }

        private static DimItem AutoDim(List<DimItem> items, LayoutSpace space, string name,
            double ax, double ay, double from, double to, bool horizontal, double textW)
        {
            double textH = 3.5;
            DimItem item = Add(items, name, "25", ax, ay);
            item.TypeCode = 2;
            var g = new TextGeometry { HasActualData = true };
            if (horizontal)
            {
                g.Lines.Add(new Segment2D { X1 = from, Y1 = ay, X2 = to, Y2 = ay });
                g.Lines.Add(new Segment2D { X1 = from, Y1 = ay - 20, X2 = from, Y2 = ay + 2 });
                g.Lines.Add(new Segment2D { X1 = to, Y1 = ay - 20, X2 = to, Y2 = ay + 2 });
                g.Texts.Add(new TextRect(ax, ay + 0.72 * textH, 0, textW, textH, true));
            }
            else
            {
                g.Lines.Add(new Segment2D { X1 = ax, Y1 = from, X2 = ax, Y2 = to });
                g.Lines.Add(new Segment2D { X1 = ax + 20, Y1 = from, X2 = ax - 2, Y2 = from });
                g.Lines.Add(new Segment2D { X1 = ax + 20, Y1 = to, X2 = ax - 2, Y2 = to });
                g.Texts.Add(new TextRect(ax - 0.72 * textH, (from + to) / 2,
                    Math.PI / 2, textW, textH, true));
            }
            item.Geometry = g;
            item.TextRects = g.Texts;
            if (space != null) space.AddAnnotationGeometry(item, g);
            return item;
        }

        private static void TestAutoLayout()
        {
            var defaults = new LayoutOptions();
            Check(!defaults.AutoArrange && Close(defaults.AutoFirstMm, 7) &&
                  Close(defaults.AutoSpacingMm, 7) && Close(defaults.AutoMaxMoveMm, 60),
                "国标自动布局默认参数不符。");

            // 1) 上侧两条重叠：小尺寸在内、大尺寸在外；当前反置时应互换到 7 / 14 mm 标准层。
            var items = new List<DimItem>();
            var body = new double[] { 0, 0, 100, 80 };
            var space = new LayoutSpace { Bounds = new double[] { -200, -200, 400, 400 }, BodyBounds = body };
            var small = AutoDim(items, space, "S", 42.5, 100, 40, 45, true, 5);
            var big = AutoDim(items, space, "B", 40, 90, 10, 70, true, 5);
            var opts = new LayoutOptions { AutoArrange = true };
            DimLayoutEngine.Plan(items, body, opts, space);
            Check(space.AutoStats != null && space.AutoStats.CandidateCount == 2 &&
                  space.AutoStats.MovedCount == 2 && space.AutoStats.LimitedCount == 0,
                "上侧自动分层统计不符：" + (space.AutoStats == null ? "null" : space.AutoStats.MovedCount.ToString()));
            Check(small.Moved && Close(small.NewY, 87.0) && small.Reason.Contains("按国标自动分层"),
                "小尺寸应移到内层 7 mm；实际 Y=" + small.NewY + " 原因=" + small.Reason);
            Check(big.Moved && Close(big.NewY, 94.0) && big.Reason.Contains("按国标自动分层"),
                "大尺寸应移到外层 14 mm；实际 Y=" + big.NewY + " 原因=" + big.Reason);

            // 2) 小尺寸箭头在外导致尺寸线两端伸出：跨度应取尺寸界线间距 10，而不是尺寸线总长 40。
            items = new List<DimItem>();
            space = new LayoutSpace { Bounds = new double[] { -200, -200, 400, 400 }, BodyBounds = body };
            var tail = AutoDim(items, null, "T", 50, 100, 45, 55, true, 4);
            tail.Geometry.Lines[0] = new Segment2D { X1 = 30, Y1 = 100, X2 = 70, Y2 = 100 };
            space.AddAnnotationGeometry(tail, tail.Geometry);
            var cover = AutoDim(items, space, "U", 50, 100, 40, 65, true, 4);
            DimLayoutEngine.Plan(items, body, opts, space);
            Check(tail.Moved && Close(tail.NewY, 87.0) && cover.Moved && Close(cover.NewY, 94.0),
                "箭头在外时跨度应按尺寸界线计算：tail=" + tail.NewY + " cover=" + cover.NewY);

            // 3) 左侧竖直尺寸：向右(内)收拢到距轮廓 7 / 14 mm。
            items = new List<DimItem>();
            space = new LayoutSpace { Bounds = new double[] { -200, -200, 400, 400 }, BodyBounds = body };
            var leftSmall = AutoDim(items, space, "L1", -10, 30, 20, 40, false, 4);
            var leftBig = AutoDim(items, space, "L2", -20, 30, 10, 50, false, 4);
            DimLayoutEngine.Plan(items, body, opts, space);
            Check(leftSmall.Moved && Close(leftSmall.NewX, -7.0) && leftBig.Moved && Close(leftBig.NewX, -14.0),
                "左侧竖直尺寸分层不符：L1=" + leftSmall.NewX + " L2=" + leftBig.NewX);

            // 4) 超过自动布局位移上限：保留原位并注明待复核。
            items = new List<DimItem>();
            space = new LayoutSpace { Bounds = new double[] { -200, -200, 400, 400 }, BodyBounds = body };
            var tooFar = AutoDim(items, space, "F", 50, 100, 40, 60, true, 4);
            DimLayoutEngine.Plan(items, body, new LayoutOptions { AutoArrange = true, AutoMaxMoveMm = 5 }, space);
            Check(tooFar.Moved && Close(tooFar.NewY, 95) && space.AutoStats.MovedCount == 1,
                "过远尺寸应在上限内向轮廓收拢：" + tooFar.Reason);

            items = new List<DimItem>();
            space = new LayoutSpace { Bounds = new[] { 0.0, 0.0, 100.0, 110.0 }, BodyBounds = body };
            var availableLayer = AutoDim(items, space, "available", 50, 100, 40, 60, true, 4);
            space.Neighbors.Add(new[] { 45.0, 88.0, 55.0, 91.0 });
            DimLayoutEngine.Plan(items, body, opts, space);
            Check(availableLayer.Moved && Close(availableLayer.NewY, 94),
                "首层有邻视图占用时应尝试纸面容许的下一层。");

            // 5) 目标位置受纸张留边限制：不得越出纸张，保留原位并提示。
            items = new List<DimItem>();
            space = new LayoutSpace { Bounds = new double[] { 0, 0, 100, 88 }, BodyBounds = body };
            var sheetBound = AutoDim(items, space, "P", 50, 90, 40, 60, true, 4);
            DimLayoutEngine.Plan(items, body, opts, space);
            Check(!sheetBound.Moved && space.AutoStats.LimitedCount == 1 &&
                  sheetBound.Reason.Contains("图纸留边") && sheetBound.Reason.Contains("待复核"),
                "纸张留边约束不符：" + sheetBound.Reason);

            items = new List<DimItem>();
            space = new LayoutSpace { Bounds = new double[] { -200, -200, 400, 400 }, BodyBounds = body };
            var blocked = AutoDim(items, space, "blocked", 50, 90, 40, 60, true, 4);
            space.SheetLines.Add(new SheetLine { Segment = new Segment2D { X1 = 50, Y1 = 88, X2 = 50, Y2 = 96 } });
            DimLayoutEngine.Plan(items, body, new LayoutOptions { AutoArrange = true, FixLineConflicts = true }, space);
            Check(space.AutoStats.LimitedCount == 1 && blocked.Moved && !blocked.Skipped &&
                  blocked.Reason.Contains("文字压线"), "分层位置受阻时仍应尝试小范围压线整理：" + blocked.Reason);

            // 6) 视图内部尺寸、隐藏/锁定尺寸不参与自动分层。
            items = new List<DimItem>();
            space = new LayoutSpace { Bounds = new double[] { -200, -200, 400, 400 }, BodyBounds = body };
            var inner = AutoDim(items, space, "I", 50, 40, 30, 60, true, 4);
            var hidden = AutoDim(items, space, "H", 50, 100, 40, 60, true, 4);
            hidden.Hidden = true;
            var locked = AutoDim(items, space, "K", 50, 100, 40, 60, true, 4);
            locked.Locked = true;
            DimLayoutEngine.Plan(items, body, opts, space);
            Check(!inner.Moved && !hidden.Moved && !locked.Moved &&
                  space.AutoStats.CandidateCount == 0, "内部/隐藏/锁定尺寸不应参与自动分层。");

            // 7) 位移换算：尺寸界线靠尺寸线一端随动、靠轮廓一端固定。
            var stretchOwner = AutoDim(new List<DimItem>(), null, "E", 50, 100, 40, 60, true, 4);
            var ext = new SheetLine {
                Owner = stretchOwner,
                Segment = new Segment2D { X1 = 40, Y1 = 80, X2 = 40, Y2 = 102 }
            };
            Segment2D movedExt = SheetLineRules.Displace(ext, 0, -5);
            Check(Close(movedExt.X1, 40) && Close(movedExt.Y1, 80) &&
                  Close(movedExt.X2, 40) && Close(movedExt.Y2, 97),
                "尺寸界线应仅靠尺寸线一端随动：(" + movedExt.Y1 + "," + movedExt.Y2 + ")");
            var dimLine = new SheetLine {
                Owner = stretchOwner,
                Segment = new Segment2D { X1 = 40, Y1 = 100, X2 = 60, Y2 = 100 }
            };
            Segment2D movedDim = SheetLineRules.Displace(dimLine, 0, -5);
            Check(Close(movedDim.Y1, 95) && Close(movedDim.Y2, 95), "尺寸线应整体随法向位移。");
        }

        private static void TestLayoutSpace()
        {
            var items = new List<DimItem>();
            var a = Add(items, "D1", "25", 50, 85);
            var b = Add(items, "D2", "25", 50, 85);
            var opts = new LayoutOptions();
            var outline = new double[] { 0, 0, 100, 80 };
            var space = new LayoutSpace { Bounds = new double[] { 5, 5, 95, 94 } };
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(b.Moved && b.Reason.Contains("文字重叠") && Close(b.NewX, b.OldX) && b.NewY > 85 && b.NewY < 94,
                "Minimal separation move failed");
            space.Bounds = new double[] { 5, 5, 95, 86.5 };
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!b.Moved && b.Reason.Contains("留边"), "Full text box must stay on sheet");
            space.Bounds = null;
            space.Neighbors.Add(new double[] { 48, 86.2, 70, 94 });
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!b.Moved && b.Reason.Contains("相邻"), "Neighbor guard failed");
            space.Neighbors.Clear();
            b.Hidden = true;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!a.Moved && !b.Moved && b.Skipped, "Hidden dimension must not cause a collision");
            b.Hidden = false;
            opts.MaxMoveMm = 2;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!b.Moved && b.Skipped && b.NewY == 85, "Travel cap failed");
            opts.MaxMoveMm = 15;
            Check(!space.ReadPolylines(new double[] { 0, 0, 1 }), "Truncated polyline");
            Check(space.ReadPolylines(new double[] { 0,17,0,0,0,0,0,0,2,.1,.015,0,.4,.015,0,0,0,0 },
                new double[] { 1,0,0,0,1,0,0,0,1,0,.09,0,.2 }), "Line parse");
            var mapped = new LayoutSpace();
            Check(mapped.ReadPolylines(new double[] { 0,17,0,0,0,0,0,0,2,.1,.015,0,.4,.015,0,0,0,0 }), "Raw line parse");
            mapped.MapProjection(0.2, 500, 600);
            double[] mappedBounds = mapped.ProjectionBounds();
            Check(mappedBounds != null && Close(mappedBounds[0], 520) && Close(mappedBounds[2], 580) &&
                  Close(mappedBounds[1], 603) && Close(mappedBounds[3], 603), "Projection map failed");
            // 视图投影线含被遮挡边，不再作为压线判据或避让障碍。
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(b.Moved, "Projection polylines must not block layout");
            items.Remove(b);
            a.OldY = 93;
            // 非线性（半径/直径/角度）默认不动；开启压线整理后仍按国标避开穿字图线。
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
            space.SheetLines.Add(new SheetLine { Segment = new Segment2D { X1 = 30, Y1 = 93, X2 = 70, Y2 = 93 } });
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!a.Moved && a.Reason == "保持原位置", "Existing line conflicts require opt-in");
            opts.FixLineConflicts = true;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(a.Moved && a.NewY > 93 && a.NewY <= 100, "Line avoidance failed");
            a.OldOffsetText = true;
            DimLayoutEngine.Plan(items, outline, opts, space);
            Check(!a.Moved && a.Skipped && a.NewY == 93, "Offset dimension was changed");
        }

        private static void TestMovedLinesAgainstText()
        {
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var canPlace = typeof(DimLayoutEngine).GetMethod("CanPlace", flags);
            var findConflicts = typeof(DimLayoutEngine).GetMethod("FindLineConflicts", flags);
            foreach (double angle in new[] { 0.0, Math.PI / 2, Math.PI, -Math.PI / 2, Math.PI / 4 })
            {
                double ux = Math.Cos(angle), uy = Math.Sin(angle);
                double dx = -10 * uy, dy = 10 * ux;
                var items = new List<DimItem>();
                var mover = Add(items, "mover", "25", 50, 50);
                var target = Add(items, "target", "50", 50 + dx, 50 + dy);
                mover.Geometry = new TextGeometry();
                mover.TextRects = mover.Geometry.Texts;
                mover.TextRects.Add(new TextRect(50 - 4 * uy, 50 + 4 * ux, angle, 4, 3, true));
                mover.Geometry.Lines.Add(new Segment2D
                {
                    X1 = 50 - 10 * ux, Y1 = 50 - 10 * uy,
                    X2 = 50 + 10 * ux, Y2 = 50 + 10 * uy
                });
                target.TextRects = new List<TextRect>
                {
                    new TextRect(90, 90, angle, 4, 3, true),
                    new TextRect(target.OldX, target.OldY, angle, 4, 3, true)
                };
                var space = new LayoutSpace();
                space.AddAnnotationGeometry(mover, mover.Geometry);
                object[] candidate = { mover, dx, dy, items, space, 3.5, null };
                Check(!(bool)canPlace.Invoke(null, candidate) && (string)candidate[6] == "其他标注文字",
                    "移动尺寸线不能压住其他标注的第二段文字，角度=" + angle);
                target.Hidden = true;
                Check((bool)canPlace.Invoke(null, candidate), "隐藏文字不应阻止移动，角度=" + angle);
                target.Hidden = false;
                object[] scan = { target, space, 3.5, null, null, null };
                Check(!(bool)findConflicts.Invoke(null, scan), "原位无压线，角度=" + angle);
                mover.NewX += dx;
                mover.NewY += dy;
                Check((bool)findConflicts.Invoke(null, scan), "应扫描已移动的线段，角度=" + angle);
                mover.Hidden = true;
                Check(!(bool)findConflicts.Invoke(null, scan), "隐藏尺寸线不应参与扫描，角度=" + angle);
            }

            var arcItems = new List<DimItem>();
            var arcOwner = Add(arcItems, "arc", "90°", 50, 50);
            arcOwner.Geometry = new TextGeometry();
            arcOwner.Geometry.Arcs.Add(new Arc2D { Cx = 50, Cy = 40, R = 10, Start = 1.2, End = 1.9 });
            Add(arcItems, "target", "25", 50, 60);
            object[] arcCandidate = { arcOwner, 0.0, 10.0, arcItems, new LayoutSpace(), 3.5, null };
            Check(!(bool)canPlace.Invoke(null, arcCandidate) && (string)arcCandidate[6] == "其他标注文字",
                "角度尺寸移动后的圆弧不能穿过其他文字。");
        }

        private static void TestSeparatedDuplicates()
        {
            var match = typeof(CheckRules).GetMethod("HasMatchingDimensionGeometry",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var items = new List<DimItem>();
            var a = AutoDim(items, null, "a", 44, 100, 40, 48, true, 4);
            var b = AutoDim(items, null, "b", 44, 120, 40, 48, true, 4);
            a.Text = b.Text = "8";
            const System.Reflection.BindingFlags identityFlags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var identity = typeof(DimItem).GetField("MeasurementKey", identityFlags);
            var signature = typeof(TextGeometry).GetField("DisplaySignature", identityFlags);
            var confirmed = typeof(CheckRules).GetMethod("IsConfirmedDuplicate",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            signature.SetValue(a.Geometry, "8");
            signature.SetValue(b.Geometry, "8");
            identity.SetValue(a, "part|config|dimension");
            identity.SetValue(b, "part|config|dimension");
            Check((bool)confirmed.Invoke(null, new object[] { a, b }), "同模型引用与显示内容应确认重复。");
            signature.SetValue(b.Geometry, "8 ±0.1");
            Check(!(bool)confirmed.Invoke(null, new object[] { a, b }), "不同制造要求不能确认重复。");
            signature.SetValue(b.Geometry, "8");
            identity.SetValue(b, "part|other-config|dimension");
            Check(!(bool)confirmed.Invoke(null, new object[] { a, b }), "不同模型配置不能确认重复。");
            for (int i = 1; i <= 2; i++)
            {
                Segment2D line = b.Geometry.Lines[i];
                line.Y1 = 80;
                b.Geometry.Lines[i] = line;
            }
            Check((bool)match.Invoke(null, new object[] { a, b }), "两处尺寸 8 共用固定端点，应识别为疑似重复。");
            Segment2D otherEnd = b.Geometry.Lines[2];
            otherEnd.Y1 = 82;
            b.Geometry.Lines[2] = otherEnd;
            Check(!(bool)match.Invoke(null, new object[] { a, b }), "同为尺寸 8 但测量端点不同，不应识别为重复。");

            a.Text = b.Text = "M5";
            a.Geometry.Lines.Clear();
            b.Geometry.Lines.Clear();
            var hole = new Arc2D { Cx = 44, Cy = 80, R = 2.5, Start = 0, End = 1 };
            a.Geometry.Arcs.Add(hole);
            b.Geometry.Arcs.Add(hole);
            Check((bool)match.Invoke(null, new object[] { a, b }), "同孔 M5 圆弧应识别为疑似重复。");
            hole.Cy += 8;
            b.Geometry.Arcs[0] = hole;
            Check(!(bool)match.Invoke(null, new object[] { a, b }), "不同孔的 M5 应分别保留。");

            a.Geometry.Arcs.Clear();
            b.Geometry.Arcs.Clear();
            a.Geometry.Lines.Add(new Segment2D { X1 = a.OldX, Y1 = a.OldY, X2 = 44, Y2 = 80 });
            b.Geometry.Lines.Add(new Segment2D { X1 = b.OldX, Y1 = b.OldY, X2 = 44, Y2 = 80 });
            Check((bool)match.Invoke(null, new object[] { a, b }), "指向同一点的 M5 引线应识别为疑似重复。");

            items.Clear();
            var m5 = Add(items, "thread", "M5", 50, 50);
            m5.TextRects = new List<TextRect> { new TextRect(50, 50, 0, 3, 3, true) };
            var space = new LayoutSpace();
            space.SheetLines.Add(new SheetLine { Segment = new Segment2D { X1 = 20, Y1 = 50, X2 = 80, Y2 = 50 } });
            space.SheetLines.Add(new SheetLine { Segment = new Segment2D { X1 = 50, Y1 = 20, X2 = 50, Y2 = 80 } });
            DimLayoutEngine.Plan(items, new[] { 0.0, 0.0, 100.0, 100.0 },
                new LayoutOptions { FixLineConflicts = true }, space);
            Check(m5.Moved && Math.Abs(m5.NewX - m5.OldX) > .5 && Math.Abs(m5.NewY - m5.OldY) > .5,
                "M5 遇到交叉图线时应尝试斜向换位。");
        }

        private static void TestLayout()
        {
            var items = new List<DimItem>();
            DimItem topKeep = Add(items, "D1", "25", 30, 85);
            DimItem topOverlap = Add(items, "D2", "25", 31, 85);
            DimItem topFar = Add(items, "D3", "70", 70, 85);
            DimItem bottom = Add(items, "D4", "60", 50, -5);
            DimItem left = Add(items, "D5", "40", -5, 40);
            DimItem radius = Add(items, "R1", "R6", 50, 85);

            var options = new LayoutOptions();
            options.GapMm = 4;
            options.TextHeightMm = 3.5;
            options.IncludeNonLinear = false;

            DimLayoutEngine.Plan(items, new double[] { 0, 0, 100, 80 }, options);

            int moved = 0;
            int skipped = 0;
            foreach (DimItem item in items)
            {
                if (item.Moved) moved++;
                if (item.Skipped) skipped++;
            }

            Check(moved == 1, "仅应移动真正重叠的 1 个尺寸，实际=" + moved.ToString(CultureInfo.InvariantCulture));
            Check(skipped == 1, "布局算法应跳过半径尺寸，实际=" + skipped.ToString(CultureInfo.InvariantCulture));
            Check(!topKeep.Moved && Close(topKeep.NewX, topKeep.OldX) && Close(topKeep.NewY, topKeep.OldY),
                "未重叠尺寸必须保持原位置。");
            Check(topOverlap.Moved && Close(topOverlap.NewX, topOverlap.OldX) && topOverlap.NewY > topOverlap.OldY,
                "重叠的上方尺寸应仅向外移动 Y，保留原 X。");
            Check(topOverlap.Requested && !topKeep.Requested, "Only proposed moves selected");
            topOverlap.Included = false;
            Check(!topOverlap.Requested, "Unchecked dimensions must not move");
            topOverlap.Included = true;
            Check(!topFar.Moved, "远处尺寸不应被重排。");
            Check(!bottom.Moved && !left.Moved, "未冲突的下方/左侧尺寸不应被重排。");
            Check(radius.Skipped && Close(radius.NewX, radius.OldX) && Close(radius.NewY, radius.OldY),
                "非线性尺寸应保持原位。");
        }

        private static string FindProfile()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "config", "dwg-style-profile.json"),
                ToolConfig.ProfilePath,
                Path.Combine(baseDir, "dwg-style-profile.json")
            };
            foreach (string path in candidates)
            {
                if (File.Exists(path))
                    return path;
            }
            return candidates[0];
        }

        private static bool HasDataLine(string text)
        {
            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("*"))
                    continue;
                string[] parts = trimmed.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                    return true;
            }
            return false;
        }

        private static void TestMapping(string temp)
        {
            string profilePath = FindProfile();
            Check(File.Exists(profilePath), "未找到样式配置文件：" + profilePath);

            object profile = DwgMappingBuilder.LoadProfile(profilePath);
            Check(ToolsJson.Array(profile, "layers").Length > 0, "样式配置缺少图层。");
            Check(ToolsJson.Array(profile, "entities").Length > 0, "样式配置缺少实体映射。");
            Check(ToolsJson.Array(profile, "fonts").Length > 0, "样式配置缺少字体映射。");

            string mapPath = Path.Combine(temp, "map.txt");
            string fontPath = Path.Combine(temp, "font.fragment.txt");
            DwgMappingBuilder.GenerateMapFile(profile, mapPath);
            DwgMappingBuilder.GenerateFontFragment(profile, fontPath);

            string map = File.ReadAllText(mapPath, Encoding.Default);
            Check(map.Contains("[Version]") && map.Contains("SW990001"), "映射文件缺少版本段。");
            Check(map.Contains("[Layers]") && map.Contains("[Entities]") && map.Contains("[Colors]"),
                "映射文件缺少必要段。");
            Check(map.Contains("05中心线层"), "映射文件缺少参考图层。");

            string font = File.ReadAllText(fontPath, Encoding.Default);
            Check(HasDataLine(font), "字体映射片段没有有效映射行。");
        }

        private static T FindRow<T>(IEnumerable<T> rows, Func<T, bool> predicate)
        {
            foreach (T row in rows)
            {
                if (predicate(row)) return row;
            }
            return default(T);
        }

        private static void TestProfileEditor(string temp)
        {
            string profilePath = FindProfile();
            object profile = DwgMappingBuilder.LoadProfile(profilePath);

            var layers = new ObservableCollection<LayerMapRow>();
            var fonts = new ObservableCollection<FontMapRow>();
            var entities = new ObservableCollection<EntityMapRow>();
            DwgProfileService.Read(profile, layers, fonts, entities);
            Check(layers.Count > 0 && fonts.Count > 0 && entities.Count > 0, "映射编辑器未读到配置行。");

            LayerMapRow center = FindRow(layers, r => r.Name == "05中心线层");
            Check(center != null, "配置中缺少 05中心线层。");
            center.ColorId = 5;
            center.LineWeightMm = 0.35;

            // 图层文本样式字段：字体/大字体/字高/宽度/倾斜应可读写并校验范围。
            LayerMapRow textLayer = FindRow(layers, r => r.Name == "11文本层");
            Check(textLayer != null, "配置中缺少 11文本层。");
            textLayer.TextFont = "simfang.ttf";
            textLayer.TextBigFont = "gbcbig.shx";
            textLayer.TextHeightText = "4";
            textLayer.TextWidthText = "0.9";
            textLayer.TextObliqueText = "0";
            Check(string.IsNullOrEmpty(DwgProfileService.Validate(fonts, layers)),
                "合法图层文本样式不应报校验错误。");
            textLayer.TextWidthText = "0.05";
            Check(!string.IsNullOrEmpty(DwgProfileService.Validate(fonts, layers)),
                "图层宽度因子超范围（0.05）应报校验错误。");
            textLayer.TextHeightText = "600";
            textLayer.TextWidthText = "0.9";
            Check(!string.IsNullOrEmpty(DwgProfileService.Validate(fonts, layers)),
                "图层字高超范围（600mm）应报校验错误。");
            textLayer.TextHeightText = "4";

            FontMapRow hz = FindRow(fonts, r => r.CadFont == "hztxt");
            Check(hz != null, "配置中缺少 hztxt 字体映射。");
            hz.WindowsFont = "SmokeFont";

            EntityMapRow dim = FindRow(entities, r => r.Entity == "尺寸");
            Check(dim != null, "配置中缺少尺寸实体映射。");
            dim.Layer = "11文本层";

            DwgProfileService.SetExportValue(profile, "output_font", "SimSun");
            DwgProfileService.SetPostValue(profile, "text", "font_kind", "shx");
            Check(string.IsNullOrEmpty(DwgProfileService.Validate(fonts, layers)), "字体宽度/图层线宽校验不应报错。");

            bool hasDefaultShx = false;
            foreach (string file in DwgProfileService.ShxFontFiles)
                if (string.Equals(file, "gbenor.shx", StringComparison.OrdinalIgnoreCase)) hasDefaultShx = true;
            Check(hasDefaultShx, "SHX 字形扫描结果缺少默认 gbenor.shx。");
            DwgProfileService.Write(profile, layers, fonts, entities);

            string activeDir = Path.Combine(temp, "active-config");
            string activeProfile = Path.Combine(activeDir, "dwg-style-profile.json");
            DwgProfileService.ApplyResult applied = DwgProfileService.Apply(
                profile, activeProfile, activeDir, Path.Combine(temp, "active-workspace"));

            Check(File.Exists(applied.ProfilePath), "立即生效未写入活动配置。");
            Check(File.Exists(applied.MapPath) && File.Exists(applied.FontFragmentPath),
                "立即生效未重新生成活动映射/字体片段。");
            Check(File.Exists(applied.LineWeightsPath),
                "立即生效未重新生成活动线宽配置。");
            Check(File.Exists(applied.PolishPath),
                "立即生效未重新生成活动样式后处理配置。");
            string activePolish = File.ReadAllText(applied.PolishPath, Encoding.UTF8);
            Check(activePolish.Contains("regroup_layer0_geometry") &&
                  activePolish.Contains("zero_suppress") && activePolish.Contains("font_file"),
                  "活动样式后处理配置缺少字体/标注/归层设置。");
            Check(activePolish.Contains("\"font_kind\": \"shx\"") &&
                  activePolish.Contains("\"shx_font\": \"GBENOR.SHX\"") &&
                  activePolish.Contains("\"shx_bigfont\": \"GBCBIG.SHX\"") &&
                  activePolish.Contains("\"font_display\": \"GBENOR.SHX + GBCBIG.SHX\""),
                  "活动样式后处理配置缺少固定 SHX 字形设置；实际：" + activePolish);
            Check(activePolish.Contains("\"prefer_source_font\": false") &&
                  activePolish.Contains("\"font_file\": \"gbenor.shx\"") &&
                  activePolish.Contains("\"fallback_fonts\": []"),
                  "活动样式后处理配置缺少固定字体参数（GBENOR.SHX + GBCBIG.SHX）；实际：" + activePolish);
            Check(activePolish.Contains("\"color\": 246") &&
                  activePolish.Contains("\"linetype\": \"PHANTOM\"") &&
                  activePolish.Contains("\"lineweight\": 1") &&
                  activePolish.Contains("\"内框层\"") && activePolish.Contains("\"外框层\""),
                  "活动样式后处理配置缺少国标图层颜色/线型/线宽和内/外框层；实际：" + activePolish);
            Check(activePolish.Contains("\"text_color\": 2"),
                  "标注文本颜色未设为黄色（ACI 2）；实际：" + activePolish);
            Check(activePolish.Contains("\"text_font\": \"simfang.ttf\"") &&
                  activePolish.Contains("\"text_bigfont\": \"gbcbig.shx\"") &&
                  activePolish.Contains("\"text_height\": 4") &&
                  activePolish.Contains("\"text_width\": 0.9") &&
                  activePolish.Contains("\"text_oblique\": 0"),
                  "活动样式后处理配置缺少图层文本字体/字高/宽度/倾斜；实际：" + activePolish);
            // 回归：text/dim 对象键必须有引号，否则 Python json.load 失败、后处理整条链路被跳过。
            var parsedPolish = ToolsJson.ParseAny(activePolish) as Dictionary<string, object>;
            Check(parsedPolish != null && parsedPolish.ContainsKey("text") && parsedPolish.ContainsKey("dim"),
                  "活动样式后处理配置不是合法 JSON（text/dim 键缺少引号）；实际：" + activePolish);
            Check(parsedPolish.ContainsKey("normalize_dimension_text") &&
                  parsedPolish.ContainsKey("hatch_color_bylayer"),
                  "活动样式后处理配置缺少数值去尾0/剖面线ByLayer开关；实际：" + activePolish);
            // 回归：EnsurePolishSpec 必须每次按当前配置重写，不能沿用旧缓存。
            string specPath = DwgProfileService.EnsurePolishSpec(profile, activeProfile);
            string specText = File.ReadAllText(specPath, Encoding.UTF8);
            Check(specText.Contains("\"font_kind\": \"shx\"") &&
                  specText.Contains("\"shx_font\": \"GBENOR.SHX\"") &&
                  specText.Contains("\"shx_bigfont\": \"GBCBIG.SHX\"") &&
                  specText.Contains("\"font_display\": \"GBENOR.SHX + GBCBIG.SHX\""),
                  "EnsurePolishSpec 未刷新为固定 SHX 配置。");
            Check(specText.Contains("\"default_dim_style\": \"auto\"") &&
                  specText.Contains("\"default_text_style\": \"SLDTEXTSTYLE0\"") &&
                  specText.Contains("\"normalize_dim_styles\": \"Standard,ISO-25\"") &&
                  specText.Contains("\"normalize_defaults\": true") &&
                  specText.Contains("\"sync_standard_text_style\": true") &&
                  specText.Contains("\"force_horizontal_dim_text\": false") &&
                  specText.Contains("\"freeze_note_dimensions\": true"),
                  "活动后处理配置缺少默认标注/文字样式可编辑字段；实际：" + specText);
            // 默认样式字段可编辑：写入自定义值后应读回并进入活动后处理配置。
            DwgProfileService.SetPostValue(profile, "dim", "default_dim_style", "SLDDIMSTYLE21");
            DwgProfileService.SetPostValue(profile, "dim", "default_text_style", "Standard");
            DwgProfileService.SetPostValue(profile, "dim", "normalize_dim_styles", "SLDDIMSTYLE3");
            DwgProfileService.SetPostValue(profile, "dim", "normalize_defaults", false);
            DwgProfileService.SetPostValue(profile, "dim", "sync_standard_text_style", false);
            Check(DwgProfileService.GetPostValue(profile, "dim", "default_dim_style", "") == "SLDDIMSTYLE21" &&
                  DwgProfileService.GetPostValue(profile, "dim", "default_text_style", "") == "Standard" &&
                  DwgProfileService.GetPostValue(profile, "dim", "normalize_dim_styles", "") == "SLDDIMSTYLE3" &&
                  DwgProfileService.GetPostValue(profile, "dim", "normalize_defaults", "") == "False" &&
                  DwgProfileService.GetPostValue(profile, "dim", "sync_standard_text_style", "") == "False",
                  "默认标注/文字样式配置读写不一致。");
            string specText2 = File.ReadAllText(DwgProfileService.EnsurePolishSpec(profile, activeProfile), Encoding.UTF8);
            Check(specText2.Contains("\"default_dim_style\": \"SLDDIMSTYLE21\"") &&
                  specText2.Contains("\"default_text_style\": \"Standard\"") &&
                  specText2.Contains("\"normalize_dim_styles\": \"SLDDIMSTYLE3\"") &&
                  specText2.Contains("\"normalize_defaults\": false") &&
                  specText2.Contains("\"sync_standard_text_style\": false"),
                  "默认标注/文字样式编辑未同步到活动后处理配置；实际：" + specText2);

            string activeJson = File.ReadAllText(applied.ProfilePath, Encoding.UTF8);
            Check(activeJson.Contains("\"color\": 5"), "活动配置未保存新颜色。");
            Check(activeJson.Contains("SmokeFont"), "活动配置未保存新字体。");
            Check(activeJson.Contains("\"output_font\": \"SimSun\""), "活动配置未保存输出字体。");
            Check(activeJson.Contains("\"lineweight\": 0.35"), "活动配置未保存新线宽。");
            Check(activeJson.Contains("\"text_font\": \"simfang.ttf\"") &&
                  activeJson.Contains("\"text_bigfont\": \"gbcbig.shx\"") &&
                  activeJson.Contains("\"text_height\": 4") &&
                  activeJson.Contains("\"text_width\": 0.9") &&
                  activeJson.Contains("\"text_oblique\": 0"),
                  "活动配置未保存图层文本字体/字高/宽度/倾斜。");
            string activeLineWeights = File.ReadAllText(applied.LineWeightsPath, Encoding.UTF8);
            Check(activeLineWeights.Contains("\"05中心线层\": 0.35"), "活动线宽文件未使用新线宽。");

            string activeMap = File.ReadAllText(applied.MapPath, Encoding.Default);
            Check(activeMap.Contains("05中心线层 = 5, 7"), "活动映射文件未使用新颜色；实际内容：" + activeMap);
            string activeFont = File.ReadAllText(applied.FontFragmentPath, Encoding.Default);
            Check(activeFont.Contains("hztxt SmokeFont"), "活动字体片段未使用新字体。");

            Dictionary<string, string> entityLayers = DwgProfileService.EntityLayers(profile);
            string dimLayer;
            Check(entityLayers.TryGetValue("尺寸", out dimLayer) && dimLayer == "11文本层",
                "实体图层映射未写回配置。");
        }

        private static void TestTemplateStyles(string temp)
        {
            object profile = DwgMappingBuilder.LoadProfile(FindProfile());
            var textRows = new ObservableCollection<TextStyleRow>();
            var dimRows = new ObservableCollection<DimStyleRow>();
            var leaderRows = new ObservableCollection<LeaderStyleRow>();
            var tableRows = new ObservableCollection<TableStyleRow>();
            DwgProfileService.ReadTemplateStyles(profile, textRows, dimRows, leaderRows, tableRows);
            Check(textRows.Count >= 12 && dimRows.Count >= 17 && leaderRows.Count >= 2 && tableRows.Count >= 1,
                "模板样式读取不完整：文字 " + textRows.Count + " 标注 " + dimRows.Count +
                " 引线 " + leaderRows.Count + " 表格 " + tableRows.Count);

            DimStyleRow line = FindRow(dimRows, r => r.Name == "线性标注");
            Check(line != null && line.DimTxtText == "4" && line.DimTxSty == "Standard",
                "模板标注样式‘线性标注’参数未正确解析。");
            line.DimTxtText = "4.5";
            LeaderStyleRow leader = FindRow(leaderRows, r => r.Name == "Standard");
            Check(leader != null && leader.CharHeightText == "4" && leader.DoglegText == "8",
                "模板引线样式 Standard 参数未正确解析。");
            leader.DoglegText = "6";
            TableStyleRow table = tableRows[0];
            Check(table.Name == "Standard" && table.HorizontalMarginText == "1.5" && table.VerticalMarginText == "1.5",
                "模板表格样式边距参数未正确解析：水平=" + table.HorizontalMarginText + " 垂直=" + table.VerticalMarginText);
            table.HorizontalMarginText = "2";

            DwgProfileService.WriteTemplateStyles(profile, textRows, dimRows, leaderRows, tableRows);
            string dir = Path.Combine(temp, "template-styles");
            Directory.CreateDirectory(dir);
            string profilePath = Path.Combine(dir, "dwg-style-profile.json");
            DwgProfileService.Apply(profile, profilePath, dir, Path.Combine(dir, "workspace"));

            string polishPath = DwgProfileService.EnsurePolishSpec(profile, profilePath, 1, 5);
            string polishText = File.ReadAllText(polishPath, Encoding.UTF8);
            var parsed = ToolsJson.ParseAny(polishText) as Dictionary<string, object>;
            Check(parsed != null && parsed.ContainsKey("template_styles") && parsed.ContainsKey("drawing_scale"),
                "活动后处理配置缺少 template_styles 或 drawing_scale。");
            Check(polishText.Contains("\"numerator\": 1") && polishText.Contains("\"denominator\": 5") &&
                  polishText.Contains("\"factor\": 5"), "活动后处理配置未写入 SW 图纸比例 1:5 → 系数 5。");

            object reloaded = DwgMappingBuilder.LoadProfile(profilePath);
            var text2 = new ObservableCollection<TextStyleRow>();
            var dim2 = new ObservableCollection<DimStyleRow>();
            var leader2 = new ObservableCollection<LeaderStyleRow>();
            var table2 = new ObservableCollection<TableStyleRow>();
            DwgProfileService.ReadTemplateStyles(reloaded, text2, dim2, leader2, table2);
            Check(FindRow(dim2, r => r.Name == "线性标注").DimTxtText == "4.5", "标注样式编辑未写回配置。");
            Check(FindRow(leader2, r => r.Name == "Standard").DoglegText == "6", "引线样式编辑未写回配置。");
            Check(table2[0].HorizontalMarginText == "2" && table2[0].VerticalMarginText == "1.5",
                "表格样式边距编辑未写回配置。");
        }

        private static void TestFontMap(string temp)
        {
            string target = Path.Combine(temp, "drawfontmap.txt");
            string fragment = Path.Combine(temp, "drawfontmap.fragment.txt");
            string backup = Path.Combine(temp, "drawfontmap.backup.txt");
            string cadFont = "SMOKEFONT" + Guid.NewGuid().ToString("N").Substring(0, 6);

            File.WriteAllText(target, "EXISTINGFONTSMOKE SimSun 1.0" + Environment.NewLine, Encoding.Default);
            File.WriteAllText(fragment,
                "* Added by SwDrawingToolsAddin smoke test" + Environment.NewLine +
                cadFont + " SimSun 1" + Environment.NewLine,
                Encoding.Default);

            string first = FontMapInstaller.Apply(fragment, target, backup);
            Check(File.Exists(backup), "字体映射安装未生成备份。");
            string after = File.ReadAllText(target, Encoding.Default);
            Check(after.Contains(cadFont + " SimSun"), "字体映射未追加到目标文件。");

            string second = FontMapInstaller.Apply(fragment, target, backup);
            Check(second.Contains("无需修改"), "字体映射安装应保持幂等；实际结果：" + second);
        }

        private static void TestCheckRules()
        {
            double[] outline = { 0, 0, 100, 80 };
            DimItem a = Add(new List<DimItem>(), "D1", "50", 50, 85);
            a.WidthM = DimLayoutEngine.EstimateWidth("50", 3.5);
            a.Side = CheckRules.Side(a, outline);
            DimItem b = Add(new List<DimItem>(), "D2", "50", 51, 85);
            b.WidthM = DimLayoutEngine.EstimateWidth("50", 3.5);
            b.Side = CheckRules.Side(b, outline);
            Check(CheckRules.IsOverlap(a, b, 3.5, 0.8), "几乎重合尺寸应判定为 D01 重叠。");
            Check(CheckRules.IsDuplicate(a, b, 2.0), "文字相同且位置接近应判定为 C01 重复。");

            DimItem c = Add(new List<DimItem>(), "D3", "50", 10, -5);
            c.WidthM = DimLayoutEngine.EstimateWidth("50", 3.5);
            c.Side = CheckRules.Side(c, outline);
            Check(!CheckRules.IsOverlap(a, c, 3.5, 0.8), "远处尺寸不应判定为重叠。");
            Check(!CheckRules.IsDuplicate(a, c, 2.0), "远处同文字尺寸不应判定为重复。");

            Check(CheckRules.UnitIssue("50 mm") != null, "显式长度单位应判定为 A05 问题。");
            Check(CheckRules.UnitIssue("(20)") == null, "(20) 属参考尺寸 C05，不应判定为单位问题。");
        }

        private static void TestTextGeometry()
        {
            var horizontal = new TextRect(50, 50, 0, 10, 3.5, true);
            var rotated = new TextRect(53, 50, Math.PI / 2, 10, 3.5, true);
            Check(horizontal.OverlapRatio(rotated) < .8,
                "旋转文字应按实际有向范围判定，不按轴对齐框误报 D01。");

            var endpoint = new Segment2D { X1 = 0, Y1 = 0, X2 = 10, Y2 = 0 };
            var atEnd = new Segment2D { X1 = 10, Y1 = -5, X2 = 10, Y2 = 5 };
            var inside = new Segment2D { X1 = 5, Y1 = -5, X2 = 5, Y2 = 5 };
            Check(!endpoint.ProperIntersects(atEnd, .02), "端点相接不得报交叉。");
            Check(endpoint.ProperIntersects(inside, .02), "内部交叉必须报交叉。");

            var brokenA = new Segment2D { X1 = 0, Y1 = 0, X2 = 10, Y2 = 0 };
            var brokenB = new Segment2D { X1 = 12, Y1 = 0, X2 = 20, Y2 = 0 };
            var inGap = new Segment2D { X1 = 11, Y1 = -5, X2 = 11, Y2 = 5 };
            Check(!brokenA.ProperIntersects(inGap, .02) && !brokenB.ProperIntersects(inGap, .02),
                "断开线间隙内的线段不得误报交叉。");

            var diagonal = new Segment2D { X1 = 0, Y1 = 0, X2 = 10, Y2 = 10 };
            var parallel = new Segment2D { X1 = 0, Y1 = 5, X2 = 10, Y2 = 15 };
            Check(diagonal.ProperIntersects(new Segment2D { X1 = 0, Y1 = 10, X2 = 10, Y2 = 0 }, .02),
                "斜向内部交叉必须检出。");
            double? gap = diagonal.ParallelGap(parallel);
            Check(gap.HasValue && gap.Value > 3 && gap.Value < 4, "斜向平行线间距计算错误。");
            Check(!diagonal.ParallelGap(new Segment2D { X1 = 20, Y1 = 20, X2 = 30, Y2 = 30 }).HasValue,
                "无投影重叠的平行线不应计入间距。");

            var arc = new Arc2D { Cx = 0, Cy = 0, R = 10, Start = 0, End = Math.PI / 2 };
            var geometry = new TextGeometry();
            geometry.Texts.Add(new TextRect(10, 0, 0, 2, 2, true));
            geometry.Arcs.Add(arc);
            Check(geometry.TextHits(arc), "文字实际范围压到圆弧必须检出。");
            var clear = new TextGeometry();
            clear.Texts.Add(new TextRect(40, 40, 0, 2, 2, true));
            Check(!clear.TextHits(arc), "远离圆弧的文字不得误报压弧。");

            // 锚点换算：文本框底边贴尺寸线属标准排布，不判压线；图线进入字形区域才判压线。
            TextRect viaAnchor = TextLineRules.FromAnchor(100, 50, 0, 20, 3.5, true);
            Check(Math.Abs(viaAnchor.CenterY - (50 + 3.5 * 0.72)) < 1e-9 && Math.Abs(viaAnchor.CenterX - 110) < 1e-9,
                "文字框中心应按锚点沿字向+法向换算。");
            var baseline = new Segment2D { X1 = 90, Y1 = 50, X2 = 130, Y2 = 50 };
            var through = new Segment2D { X1 = 110, Y1 = 40, X2 = 110, Y2 = 60 };
            Check(!TextLineRules.Crosses(viaAnchor, baseline), "文字框底边贴尺寸线不得误判压线。");
            Check(TextLineRules.Crosses(viaAnchor, through), "穿过文字框内部的图线必须判压线。");
            TextRect rotatedAnchor = TextLineRules.FromAnchor(0, 0, Math.PI / 2, 20, 3.5, true);
            Check(Math.Abs(rotatedAnchor.CenterX + 3.5 * 0.72) < 1e-9 && Math.Abs(rotatedAnchor.CenterY - 10) < 1e-9,
                "竖排文字框中心换算错误。");
            var stackedA = new TextRect(0, 1.76, 0, 7.67, 3.5, true);
            var stackedB = new TextRect(0, 0, 0, 7.67, 3.5, true);
            Check(TextLineRules.InkOverlapRatio(stackedA, stackedB) >= TextLineRules.PreciseOverlapRatio,
                "偏置 1.76 mm 的上下文字墨迹重叠应超过阈值。");
            Check(TextLineRules.InkOverlapRatio(stackedA, new TextRect(0, 5.0, 0, 7.67, 3.5, true)) == 0,
                "墨迹框分离的上下文字不得判重叠。");

            // 实测实图标定：框宽含两端留白，用实际文字收紧；基线下方 0.22×字高为与尺寸线间距。
            TextRect trimmed = TextLineRules.TrimToInk(new TextRect(0, 0, 0, 6.135, 3.5, true), " 25 ");
            Check(Math.Abs(trimmed.Width - 2.66) < 0.02, "数字文字框应按字形收紧（2×0.38×字高）。");
            Check(TextLineRules.TrimToInk(new TextRect(0, 0, 0, 6.12, 3.5, true), "配作").Width > 6.1,
                "汉字文字框已紧贴字形，不得继续大幅内缩。");
            Check(TextLineRules.TrimToInk(new TextRect(0, 0, 0, 4.11, 3.5, true), "<MOD-DIAM>").Width < 4.1,
                "符号占位符按单符号估宽。");
            TextRect rd34 = TextLineRules.TrimToInk(
                TextLineRules.FromAnchor(571.646, 797.371, 0, 6.135, 3.5, true), " 25 ");
            Check(!TextLineRules.Crosses(rd34, new Segment2D { X1 = 572.41, Y1 = 754.5, X2 = 572.41, Y2 = 799.37 }),
                "落在文字框两端留白内的竖线不得误判压线。");
            Check(!TextLineRules.Crosses(rd34, new Segment2D { X1 = 566.06, Y1 = 797.37, X2 = 583.76, Y2 = 797.37 }),
                "尺寸线位于文字下方标准间距处不得误判压线。");
            Check(TextLineRules.Crosses(rd34, new Segment2D { X1 = 574.7, Y1 = 787, X2 = 574.7, Y2 = 809 }),
                "穿过数字字形内部的竖线必须判压线。");

            // 实图回归（CJ03000218 滑座）：竖排 90° 文字锚点沿 -X 偏移 0.72×字高。
            TextRect rd6 = TextLineRules.TrimToInk(
                TextLineRules.FromAnchor(1297.618, 679.08, Math.PI / 2, 6.13, 3.5, true), " 60 ");
            Check(Math.Abs(rd6.CenterX - 1295.098) < 0.01 && Math.Abs(rd6.CenterY - 682.145) < 0.01,
                "竖排文字框中心换算错误（实图 RD6）。");
            Check(TextLineRules.Crosses(rd6, new Segment2D { X1 = 1295.43, Y1 = 636.03, X2 = 1295.43, Y2 = 753.63 }),
                "竖排数字被其他标注竖线穿过字形时必须判压线（实图 RD6）。");
            Check(!TextLineRules.Crosses(rd6, new Segment2D { X1 = 1297.618, Y1 = 670.33, X2 = 1297.618, Y2 = 695.03 }),
                "竖排文字自身尺寸线位于文字右侧留白处，不得误判压线。");
            TextRect rd9 = TextLineRules.TrimToInk(
                TextLineRules.FromAnchor(1297.618, 651.357, Math.PI / 2, 7.671, 3.5, true), " 255 ");
            Check(TextLineRules.Crosses(rd9, new Segment2D { X1 = 1295.43, Y1 = 636.03, X2 = 1295.43, Y2 = 753.63 }) &&
                  TextLineRules.Crosses(rd9, new Segment2D { X1 = 1296.38, Y1 = 636.03, X2 = 1296.38, Y2 = 674.3 }),
                "竖排三位数字被两条竖线穿过时必须判压线（实图 RD9）。");
            // 实图 RD19：横向尺寸界线端点抵住竖排个位数字上沿（间隙≈0），按贴线压线计入，布局避让 0.5mm。
            TextRect rd19 = TextLineRules.TrimToInk(
                TextLineRules.FromAnchor(1052.996, 419.907, Math.PI / 2, 4.599, 3.5, true), " 3 ");
            Check(TextLineRules.Crosses(rd19, new Segment2D { X1 = 1036.195, Y1 = 422.711, X2 = 1049.928, Y2 = 422.711 }),
                "与竖排个位数字贴边的横向标注线必须判压线（实图 RD19）。");
            Check(!TextLineRules.Crosses(rd19, new Segment2D { X1 = 1036.195, Y1 = 423.6, X2 = 1049.928, Y2 = 423.6 }),
                "距竖排文字 0.9mm 以上的平行线不得误判压线。");
        }

        private static void TestRegionClassification()
        {
            var report = new RegionReport {
                Paper = new RegionRect(0, 0, 1189, 841),
                Frame = new RegionRect(5, 5, 1184, 836),
                FrameFrom = "模板草图"
            };
            var options = new RegionOptions();
            var inside = new ViewRegion { Body = new RegionRect(100, 100, 300, 250) };
            DrawingRegionService.Classify(inside, report, options);
            Check(inside.Classification == "框内", "框内视图分类错误：" + inside.Classification);
            var outside = new ViewRegion { Body = new RegionRect(1250, 100, 1400, 250) };
            DrawingRegionService.Classify(outside, report, options);
            Check(outside.Classification == "框外", "纸外视图分类错误：" + outside.Classification);
            var cross = new ViewRegion { Body = new RegionRect(1150, 100, 1400, 250) };
            DrawingRegionService.Classify(cross, report, options);
            Check(cross.Classification == "跨框", "跨框视图分类错误：" + cross.Classification);
            var unknown = new ViewRegion();
            DrawingRegionService.Classify(unknown, report, options);
            Check(unknown.Classification == "无法判定", "缺投影视图应保留为无法判定。");
            var markupsOutside = new ViewRegion {
                Body = new RegionRect(100, 100, 300, 250),
                Markups = new RegionRect(60, 100, 330, 250)
            };
            DrawingRegionService.Classify(markupsOutside, report, options);
            Check(markupsOutside.Classification == "框内", "标注在留边内仍应算框内。");
            var crossMarkup = new ViewRegion {
                Body = new RegionRect(100, 100, 300, 250),
                Markups = new RegionRect(60, 100, 1200, 250)
            };
            DrawingRegionService.Classify(crossMarkup, report, options);
            Check(crossMarkup.Classification == "跨框", "局部越界标注不得整视图漏报。");
            var all = new List<ViewRegion> { inside, outside, cross, unknown, markupsOutside, crossMarkup };
            var summary = new RegionReport { Views = all, FrameFrom = "模板草图" };
            Check(summary.Summary().Contains("视图 6"), "范围汇总数量错误。");
            RegionSelection.ToggleAuxiliary(outside);
            Check(outside.IsAuxiliary && !outside.IncludeInCheck, "辅助视图应默认退出检查汇总。");
            Check(RegionSelection.VisibleCount(summary, true) == 5, "收起辅助视图后数量错误。");
            Check(RegionSelection.VisibleCount(summary, false) == 6, "展开后应恢复全部视图。");
            RegionSelection.SelectAll(summary);
            Check(!outside.IsAuxiliary && outside.IncludeInCheck &&
                  RegionSelection.VisibleCount(summary, true) == 6, "恢复全选后数量应一致。");
        }

        private static void TestAvoidanceAndPages()
        {
            var zone = new AvoidZone("表区", "测试表区", new double[] { 40, 0, 60, 10 }, "实际");
            var space = new LayoutSpace { Bounds = new double[] { 0, 0, 200, 100 } };
            space.AvoidZones.Add(zone);
            Check(space.Obstacle(50, 5, 2, 2) == "表区", "布局空间应识别表区避让。");
            Check(space.Obstacle(10, 5, 2, 2) == null, "远离避让区不得误判。");
            Check(AvoidanceRules.Hits(zone.Rect, new double[] { 61, 0, 70, 10 }, 2), "避让外扩 2 mm 应命中。");
            Check(!AvoidanceRules.Hits(zone.Rect, new double[] { 62.5, 0, 70, 10 }, 2), "超出外扩范围不应命中。");

            var avoidance = new AvoidanceReport { SheetName = "S1" };
            avoidance.Zones.Add(zone);
            avoidance.Zones.Add(new AvoidZone("符号说明", "注释1", new double[] { 5, 5, 8, 7 }, "估算"));
            AvoidanceRules.Count(avoidance);
            Check(avoidance.ExactCount == 1 && avoidance.EstimatedCount == 1, "避让区统计错误。");

            var options = new LayoutOptions { MaxMoveMm = 10, GapMm = 3 };
            var locked = new DimItem { Name = "LOCK", Text = "123", OldX = 20, OldY = 20, Side = "右", Locked = true };
            var free = new DimItem { Name = "FREE", Text = "123", OldX = 20, OldY = 20, Side = "右" };
            DimLayoutEngine.Plan(new List<DimItem> { locked }, new[] { 0d, 0d, 100d, 100d }, options, space);
            Check(locked.Skipped && !locked.Moved && locked.OldX == locked.NewX && locked.OldY == locked.NewY,
                "锁定尺寸不得参与避让移动。");
            DimLayoutEngine.Plan(new List<DimItem> { free }, new[] { 0d, 0d, 100d, 100d }, options, space);
            Check(!free.Locked && !free.Skipped && free.Reason == "保持原位置", "未锁定尺寸不应被当作锁定跳过。");

            var scope = new PageScopeSpec { Scope = "当前页" };
            Check(scope.Includes("S1", "S1"), "当前页范围应包含活动页。");
            Check(!scope.Includes("S2", "S1"), "当前页范围不得包含其他页。");
            scope.Scope = "指定页";
            scope.SheetName = "S2";
            Check(scope.Includes("S2", "S1") && !scope.Includes("S1", "S1"), "指定页范围错误。");
            scope.Scope = "全部页";
            Check(scope.Includes("S1", "S1") && scope.Includes("S2", "S1"), "全部页范围错误。");

            var scales = new List<double> { .2, .2, .5, .1 };
            Check(Math.Abs(PageRules.ModeScale(scales) - .2) < 1e-9, "页比例众数错误。");
            Check(PageRules.IsDetail(3, "局部视图 I (1:2)", .5, .2), "局部放大视图应被识别。");
            Check(!PageRules.IsDetail(4, "工程图视图12", .2, .2), "同页比例普通视图不应误判放大。");
            Check(PageRules.ScaleText(.2) == "1:5" && PageRules.ScaleText(.5) == "1:2", "比例文本格式错误。");
        }

        private static void TestExportVerification(string temp)
        {
            Check(DwgVerificationService.ParseOutcome(0, "VERIFY_OK entities=3", "", false) == "Passed",
                "核验 PASS 分支失败。");
            Check(DwgVerificationService.ParseOutcome(1, "VERIFY_OK entities=3", "", false) == "Failed",
                "非零退出码必须判为核验失败。");
            Check(DwgVerificationService.ParseOutcome(0, "FAILED: 颜色位编码异常", "", false) == "Failed",
                "颜色异常输出必须判为核验失败。");
            Check(DwgVerificationService.ParseOutcome(0, "", "", true) == "Failed",
                "超时必须判为核验失败。");
            Check(DwgVerificationService.ParseOutcome(0, "验证通过但没有成功标记", "", false) == "Failed",
                "缺少成功标记必须判为核验失败。");
            // 核验证据 JSON 必须只有一个 status 字段（旧实现先写 failed 占位再追加 passed，
            // 导致同文件出现两个 status 且 JSON 损坏）；失败路径也必须显式写 status=failed。
            string missingDwg = Path.Combine(temp, "verify-missing.dwg");
            var sharpMissing = AcadSharpDwgVerifier.Verify(missingDwg, "{}");
            Check(!sharpMissing.Ok && !string.IsNullOrEmpty(sharpMissing.EvidencePath),
                "核验不存在的 DWG 应失败并写出证据。");
            string evidenceFail = File.ReadAllText(sharpMissing.EvidencePath);
            Check(CountOccurrences(evidenceFail, "\"status\"") == 1 &&
                  evidenceFail.Contains("\"status\": \"failed\""),
                "失败证据必须只有唯一 status=failed；实际：" + evidenceFail);

            var r = new ExportResult();
            r.OutputPath = "sample.dwg";
            r.VerificationStatus = "Passed";
            Check(r.Summary.StartsWith("验证通过"), "验证通过摘要不正确。");
            r.VerificationStatus = "Failed";
            r.VerificationEvidence = "evidence.log";
            Check(r.Summary.StartsWith("验证失败") && r.Summary.Contains("evidence.log"),
                "验证失败摘要必须含证据路径。");
            r.VerificationStatus = "NotRun";
            Check(r.Summary.StartsWith("部分成功"), "未核验时摘要应保持部分成功。");

            var missing = new DwgVerificationService(Path.Combine(temp, "missing-verify.py"), 1000);
            var missingResult = new ExportResult();
            missing.Run("missing.dwg", missingResult);
            Check(missingResult.VerificationStatus == "Failed" &&
                  missingResult.VerificationDetail.Contains("missing-verify.py"),
                "核验脚本缺失必须返回失败原因。");

            string absent = Path.Combine(temp, "no-drawfontmap.txt");
            Check(FontMapInstaller.CheckWriteCondition(absent) != null,
                "字体映射目标不存在时必须阻止写入。");
            string writable = Path.Combine(temp, "drawfontmap.txt");
            File.WriteAllText(writable, "FONT_MAP");
            Check(FontMapInstaller.CheckWriteCondition(writable) == null,
                "可写字体映射目标应通过写入条件检查。");
        }

        private static void TestBatch(string temp)
        {
            string dirA = Path.Combine(temp, "batch-a");
            string dirB = Path.Combine(temp, "batch-b");
            string outDir = Path.Combine(temp, "batch-out");
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            Directory.CreateDirectory(outDir);
            string a = Path.Combine(dirA, "SameName.SLDDRW");
            string b = Path.Combine(dirB, "SameName.slddrw");
            string c = Path.Combine(dirB, "Other.SLDDRW");
            File.WriteAllText(a, "a");
            File.WriteAllText(b, "b");
            File.WriteAllText(c, "c");
            File.WriteAllText(Path.Combine(outDir, "Other.dwg"), "existing");

            var sources = BatchRules.Normalize(new string[] { a, b, c, a, Path.Combine(temp, "missing.SLDDRW") }, outDir);
            Check(sources.Count == 4, "批处理队列应去除重复文件，缺失文件保留由逐张报告说明。");
            Check(sources[0].OutputName == "SameName" && sources[1].OutputName == "SameName_2",
                "同名图纸必须分配不同输出基名。");
            Check(sources[2].OutputName == "Other_2", "已有 DWG 不得被同名输出覆盖。");

            var options = new BatchOptions { MaxRetries = 99 };
            Check(options.Clamped().MaxRetries == 5, "重试次数必须收敛到 0–5。");
            var failing = new BatchItemResult { Status = "失败", Error = "打开图纸失败（errors=1）。", Retryable = true };
            var permanent = new BatchItemResult { Status = "失败", Error = "图纸只读，已停止。" };
            var verification = new BatchItemResult { Status = "验证失败", Error = "核验失败" };
            Check(BatchRules.IsRetryable(failing), "打开失败应允许重试。");
            Check(!BatchRules.IsRetryable(permanent), "只读等前置失败不应重试。");
            Check(!BatchRules.IsRetryable(verification), "核验失败应保留 DWG 供人工复核，不重试。");

            var report = new BatchReport();
            report.Items.Add(new BatchItemResult { Status = "成功" });
            report.Items.Add(new BatchItemResult { Status = "失败" });
            report.Items.Add(new BatchItemResult { Status = "跳过" });
            report.Items.Add(new BatchItemResult { Status = "取消" });
            report.Items.Add(new BatchItemResult { Status = "部分成功" });
            report.Recompute();
            Check(report.SuccessCount == 1 && report.FailedCount == 1 && report.SkippedCount == 1 &&
                  report.CancelledCount == 1 && report.PartialCount == 1, "批处理汇总统计错误。");
            string reportPath = BatchRules.WriteReport(report, temp);
            Check(File.Exists(reportPath) && File.ReadAllText(reportPath).Contains("成功 1"),
                "批处理报告未写入统计。");

            var cancel = new BatchCancel();
            Check(!cancel.IsRequested, "取消标志默认应为 false。");
            cancel.Cancel();
            Check(cancel.IsRequested, "取消标志应可置位。");
        }

        private static void TestPythonOutputEncoding(string temp)
        {
            var psi = DwgExportService.CreatePythonProcess("python", "-c \"print('样式后处理完成')\"");
            Check(psi.StandardOutputEncoding != null && psi.StandardOutputEncoding.WebName == "utf-8",
                "Python 子进程 stdout 必须按 UTF-8 解码。");
            Check(psi.StandardErrorEncoding != null && psi.StandardErrorEncoding.WebName == "utf-8",
                "Python 子进程 stderr 必须按 UTF-8 解码。");
            Check(psi.EnvironmentVariables["PYTHONIOENCODING"] == "utf-8" &&
                  psi.EnvironmentVariables["PYTHONUTF8"] == "1",
                "Python 子进程必须强制 UTF-8 输出。");

            try
            {
                // 端到端：真正启动 Python，验证中文不被解码成“鏍峰紡…”。
                using (var process = System.Diagnostics.Process.Start(psi))
                {
                    if (process == null) return;
                    string stdout = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(10000);
                    Check(stdout.Contains("样式后处理完成"),
                        "Python 中文输出应按 UTF-8 解码；实际：" + stdout);
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // 未安装 Python 时跳过端到端部分，编码契约断言仍然生效。
            }
        }
    }
}
