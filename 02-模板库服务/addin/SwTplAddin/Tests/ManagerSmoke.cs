using System;
using System.IO;
using System.Threading;
using System.Windows;
using SwTplAddin;

namespace ManagerSmoke
{
    /// <summary>
    /// WPF 管理窗冒烟：四分区切换、台账行数、分类快速创建、路径往返，截图验证。
    /// 使用公开冒烟驱动面，不依赖控件私有字段（WPF 可视化树与 WinForms 不同）。
    /// </summary>
    internal static class Program
    {
        private static void Pump(TimeSpan duration)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed < duration)
            {
                if (System.Windows.Application.Current != null)
                    System.Windows.Application.Current.Dispatcher.Invoke(
                        System.Windows.Threading.DispatcherPriority.Background, new Action(delegate { }));
                Thread.Sleep(30);
            }
        }

        /// <summary>点击行首勾选框（开关各一次），验证上方批量条“已选 N / M”与全选状态同步。</summary>
        private static bool CheckTopSync(ManagerWindow win, string key, int rows)
        {
            if (rows <= 0) return true;
            bool toggledOn = win.SmokeToggleRowCheckbox(key, 0, true);
            Pump(TimeSpan.FromMilliseconds(350));
            string on = win.SmokeTopSummary(key);
            int selOn = win.SmokeSelectedCount(key);
            bool toggledOff = win.SmokeToggleRowCheckbox(key, 0, false);
            Pump(TimeSpan.FromMilliseconds(350));
            string off = win.SmokeTopSummary(key);
            int selOff = win.SmokeSelectedCount(key);
            bool ok = toggledOn && toggledOff && selOn == 1 && selOff == 0 &&
                      on.StartsWith("已选 1 /", StringComparison.Ordinal) &&
                      off.StartsWith("已选 0 /", StringComparison.Ordinal);
            Console.WriteLine("top sync [{0}]: on=[{1}] sel={2}; off=[{3}] sel={4} => {5}",
                key, on, selOn, off, selOff, ok ? "PASS" : "FAIL");
            return ok;
        }

        [STAThread]
        private static int Main()
        {
            var app = new Application();
            var win = new ManagerWindow();
            win.Show();
            Pump(TimeSpan.FromSeconds(3));

            bool tabs = win.TabCount == 4;
            Console.WriteLine("manager partitions: " + win.TabCount);

            win.SmokeSwitchTab("templates");
            Pump(TimeSpan.FromMilliseconds(600));
            int templates = win.SmokeRowCount("templates");
            Console.WriteLine("template rows: " + templates);
            bool topSyncTemplates = CheckTopSync(win, "templates", templates);

            win.SmokeSwitchTab("drawing");
            Pump(TimeSpan.FromMilliseconds(600));
            int drawings = win.SmokeRowCount("drawing");
            Console.WriteLine("drawing rows: " + drawings);

            // 图纸台账：切换选中行后，最近同步详情必须随选中记录更新（至少模板行/结果变化）
            bool detailOk = false;
            if (drawings > 0)
            {
                string d0 = win.SmokeSelectDrawingRow(0);
                Console.WriteLine("drawing detail row0: " + d0);
                detailOk = d0.IndexOf("|", StringComparison.Ordinal) > 0 && !d0.StartsWith("—|");
                if (drawings > 1)
                {
                    string d1 = win.SmokeSelectDrawingRow(1);
                    Console.WriteLine("drawing detail row1: " + d1);
                    detailOk = detailOk && !string.Equals(d0, d1, StringComparison.Ordinal) &&
                               !d1.StartsWith("—|");
                }
                win.SmokeSelectDrawingRow(0);
            }
            Console.WriteLine("drawing detail follows selection: " + (detailOk ? "PASS" : "FAIL"));
            bool topSyncDrawing = CheckTopSync(win, "drawing", drawings);

            win.SmokeSwitchTab("category");
            Pump(TimeSpan.FromMilliseconds(600));
            int categories = win.SmokeRowCount("category");
            Console.WriteLine("category rows: " + categories);
            bool topSyncCategory = CheckTopSync(win, "category", categories);

            win.SmokeSwitchTab("source");
            Pump(TimeSpan.FromMilliseconds(600));
            int sources = win.SmokeRowCount("source");
            Console.WriteLine("source rows: " + sources);
            bool topSyncSource = CheckTopSync(win, "source", sources);

            bool pathRoundtrip = win.SmokeVerifyPaths();
            Console.WriteLine("source path verify: " + (pathRoundtrip ? "PASS" : "FAIL"));

            // 逐项确认 1：四分区行首勾选列存在，且全选后计数与行数一致
            bool checkCols = win.SmokeHasCheckColumn("templates") && win.SmokeHasCheckColumn("drawing") &&
                             win.SmokeHasCheckColumn("category") && win.SmokeHasCheckColumn("source");
            win.SmokeSwitchTab("templates");
            win.SmokeSelectGrid("templates");
            Pump(TimeSpan.FromMilliseconds(350));
            int selected = win.SmokeSelectedCount("templates");
            string allSummary = win.SmokeTopSummary("templates");
            Console.WriteLine("select columns={0} selected={1}/{2} top=[{3}]", checkCols, selected, templates, allSummary);
            bool checkedOk = checkCols && selected == templates &&
                             allSummary.StartsWith("已选 " + templates + " / " + templates, StringComparison.Ordinal) &&
                             allSummary.EndsWith("|1", StringComparison.Ordinal);
            bool topSyncOk = topSyncTemplates && topSyncDrawing && topSyncCategory && topSyncSource;

            // 逐项确认 2：模板资料含分类与状态编辑控件
            bool editors = win.SmokeInspectorHasEditors();
            Console.WriteLine("inspector category/status editors: " + (editors ? "PASS" : "FAIL"));

            // 逐项确认 3：分类新建不被当前行回填，保存后确实入库
            bool newMode = win.SmokeCategoryNewKeepsEmpty();
            string catCode = "SMOKECAT" + DateTime.Now.ToString("HHmmss");
            win.SmokeCategoryFill(catCode, catCode);
            win.SmokeCategorySave();
            bool catSaved = win.SmokeCategoryExists(catCode);
            win.SmokeDeleteCategoryByName(catCode);
            Console.WriteLine("category new/save: newMode={0} saved={1}", newMode, catSaved);
            bool categoryOk = newMode && catSaved;

            // 逐项确认 4：导入图纸后 drawing_path 确实写进台账（测试数据结束后清理）
            string tmp = Path.Combine(Path.GetTempPath(), "swtpl_smoke_" + DateTime.Now.ToString("HHmmssfff"));
            Directory.CreateDirectory(tmp);
            string sm = Path.Combine(tmp, "SMOKEPART.SLDPRT");
            string sd = Path.Combine(tmp, "SMOKEDWG.SLDDRW");
            File.WriteAllText(sm, "smoke-model");
            File.WriteAllText(sd, "smoke-drawing");
            string importCode = win.SmokeImportWithDrawing(sm, sd);
            string importDrawing = win.SmokeTemplateDrawingPath(importCode);
            string importLink = win.SmokeLastImportLinkInfo();
            Console.WriteLine("import with drawing: code={0} drawing_path={1} link=[{2}]", importCode, importDrawing, importLink);
            // 同名文件再次导入必须生成新编码（不能静默忽略为同一模板）
            string importCode2 = win.SmokeImportWithDrawing(sm, sd);
            Console.WriteLine("import duplicate name: code={0}", importCode2);
            win.SmokeRemoveTemplateByCode(importCode);
            if (importCode2 != importCode) win.SmokeRemoveTemplateByCode(importCode2);
            try { Directory.Delete(tmp, true); } catch (Exception) { }
            bool importOk = !string.IsNullOrEmpty(importCode) && !string.IsNullOrEmpty(importDrawing) &&
                            !string.IsNullOrEmpty(importLink) &&
                            importLink.IndexOf("尺寸", StringComparison.Ordinal) >= 0 &&
                            !string.IsNullOrEmpty(importCode2) && importCode2 != importCode;

            // 图纸台账允许为空（没有带图纸的模板时 0 行是合法状态，不作为失败条件）。
            bool rowsOk = templates > 0 && categories > 0 && sources > 0;
            bool ok = tabs && rowsOk && pathRoundtrip && checkedOk && editors && categoryOk && importOk && detailOk && topSyncOk;
            Console.WriteLine("check: tabs={0} rows={1} drawings={2} paths={3} checkboxes={4} editors={5} category={6} import={7} detail={8} topSync={9} => {10}",
                tabs, rowsOk, drawings, pathRoundtrip,
                checkedOk, editors, categoryOk, importOk, detailOk, topSyncOk, ok ? "PASS" : "FAIL");

            // 截图：用 WPF RenderTargetBitmap 保存四个分区
            Capture(win, "manager_smoke.png");
            win.SmokeSwitchTab("templates"); Pump(TimeSpan.FromMilliseconds(400));
            Capture(win, "manager_smoke_templates.png");
            win.SmokeSwitchTab("drawing"); Pump(TimeSpan.FromMilliseconds(400));
            Capture(win, "manager_drawing_smoke.png");
            win.SmokeSwitchTab("category"); Pump(TimeSpan.FromMilliseconds(400));
            Capture(win, "manager_category_smoke.png");
            win.SmokeSwitchTab("source"); Pump(TimeSpan.FromMilliseconds(400));
            Capture(win, "manager_source_smoke.png");

            win.Close();
            return ok ? 0 : 2;
        }

        private static void Capture(Window win, string fileName)
        {
            try
            {
                var target = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)win.ActualWidth, (int)win.ActualHeight, 96, 96,
                    System.Windows.Media.PixelFormats.Pbgra32);
                target.Render(win);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(target));
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
                using (var fs = File.Create(path)) encoder.Save(fs);
                Console.WriteLine("screenshot: " + path);
            }
            catch (Exception exc) { Console.WriteLine("screenshot failed: " + exc.Message); }
        }
    }
}
