using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SwTplAddin;

namespace ManagerSmoke
{
    /// <summary>独立显示模板与图纸管理弹窗并截图，验证页签、列表和布局。</summary>
    internal static class Program
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            using (var form = new LibraryManagerForm())
            {
                form.Show();
                Pump(TimeSpan.FromSeconds(3));

                var grid = (DataGridView)Field(form, "_templateGrid");
                var drawingGrid = (DataGridView)Field(form, "_drawingGrid");
                var categoryGrid = (DataGridView)Field(form, "_categoryGrid");
                int tabs = form.TabCount;
                Console.WriteLine("manager tabs: " + tabs);
                Console.WriteLine("template rows: " + grid.Rows.Count);
                Console.WriteLine("drawing rows: " + drawingGrid.Rows.Count);
                Console.WriteLine("category rows: " + categoryGrid.Rows.Count);
                var split = FindSplit(form);
                if (split != null)
                    Console.WriteLine("split distance=" + split.SplitterDistance +
                        " panel1=" + split.Panel1.Width + " panel2=" + split.Panel2.Width);
                bool ok = tabs == 3 && grid.Rows.Count > 0 && drawingGrid.Rows.Count > 0 &&
                          categoryGrid.Rows.Count > 0;
                Console.WriteLine("check: tabs={0} templates={1} drawings={2} categories={3} => {4}",
                    tabs == 3, grid.Rows.Count > 0, drawingGrid.Rows.Count > 0,
                    categoryGrid.Rows.Count > 0, ok ? "PASS" : "FAIL");

                // 回归：搜索框为空时选择具体分类，验证不会触发“参数不足”异常。
                bool filterOk = false;
                var categoryFilter = (ComboBox)Field(form, "_categoryFilter");
                var search = (TextBox)Field(form, "_search");
                if (categoryFilter != null && search != null)
                {
                    try
                    {
                        search.Text = "";
                        if (categoryFilter.Items.Count > 1)
                            categoryFilter.SelectedIndex = 1;
                        Pump(TimeSpan.FromMilliseconds(500));
                        // 关键回归点：不抛“参数不足”异常且查询正常返回行。
                        // 单分类场景所有模板同属一类，行数等于总数是正常的，故不校验行数变少。
                        filterOk = grid.Rows.Count > 0;
                        Console.WriteLine("category filter (empty search): rows=" + grid.Rows.Count +
                            " => " + (filterOk ? "PASS (no exception)" : "FAIL"));
                        categoryFilter.SelectedIndex = 0;
                        Pump(TimeSpan.FromMilliseconds(300));
                    }
                    catch (Exception exc)
                    {
                        Console.WriteLine("category filter EXCEPTION: " + exc.Message);
                    }
                }
                // 回归：模板编辑区“新建”按钮走 CreateCategoryByName -> LoadCategories，
                // 旧代码把 CurrentCell 设到隐藏 id 列会抛“不能将当前单元格设置为不可见的单元格”。
                bool quickAddOk = false;
                string smokeCategory = "__smoke_category_" + DateTime.Now.ToString("yyyyMMddHHmmss");
                long smokeCategoryId = 0L;
                try
                {
                    object created = Call(form, "CreateCategoryByName", smokeCategory, true);
                    smokeCategoryId = Convert.ToInt64(created);
                    var categoryCombo = (ComboBox)Field(form, "_category");
                    var catGrid = (DataGridView)Field(form, "_categoryGrid");
                    bool comboOk = categoryCombo != null && categoryCombo.SelectedItem != null &&
                                   categoryCombo.SelectedItem.ToString() == smokeCategory;
                    bool cellOk = catGrid != null && catGrid.CurrentCell != null &&
                                  catGrid.CurrentCell.OwningColumn.Visible;
                    quickAddOk = smokeCategoryId > 0 && comboOk && cellOk;
                    Console.WriteLine("quick add category: id={0} combo={1} visible-cell={2} => {3}",
                        smokeCategoryId, comboOk, cellOk, quickAddOk ? "PASS" : "FAIL");
                }
                catch (Exception exc)
                {
                    Exception root = exc is TargetInvocationException && exc.InnerException != null
                        ? exc.InnerException : exc;
                    Console.WriteLine("quick add category EXCEPTION: " + root.Message);
                }
                finally
                {
                    if (smokeCategoryId > 0)
                    {
                        object db = Field(form, "_db");
                        Call(db, "Execute", "DELETE FROM category WHERE id = @p0",
                            new object[] { smokeCategoryId });
                        Call(form, "LoadCategories");
                    }
                }
                // 回归：导入新增后聚焦。先用一个不可能命中的搜索把目标行过滤掉，
                // 再调 FocusTemplate，验证筛选被清除、目标行被选中且右侧编辑区同步。
                bool focusOk = false;
                try
                {
                    var lastTag = grid.Rows[grid.Rows.Count - 1].Tag as System.Collections.Generic.Dictionary<string, object>;
                    long targetId = Convert.ToInt64(lastTag["id"]);
                    string targetCode = Convert.ToString(lastTag["code"]);
                    search.Text = "__smoke_no_match__";
                    Pump(TimeSpan.FromMilliseconds(300));
                    int hiddenRows = grid.Rows.Count;
                    object result = Call(form, "FocusTemplate", targetId);
                    Pump(TimeSpan.FromMilliseconds(300));
                    var currentTag = grid.CurrentRow == null ? null
                        : grid.CurrentRow.Tag as System.Collections.Generic.Dictionary<string, object>;
                    bool rowOk = currentTag != null && Convert.ToInt64(currentTag["id"]) == targetId;
                    bool visibleOk = grid.CurrentRow != null &&
                                     grid.CurrentRow.Index >= grid.FirstDisplayedScrollingRowIndex &&
                                     grid.CurrentRow.Index < grid.FirstDisplayedScrollingRowIndex +
                                         grid.DisplayedRowCount(false);
                    var codeBox = (TextBox)Field(form, "_code");
                    var title = (Label)Field(form, "_detailTitle");
                    bool editorOk = codeBox != null && codeBox.Text == targetCode &&
                                    title != null && title.Text.Contains(targetCode);
                    bool filterReset = string.IsNullOrEmpty(search.Text) &&
                                       categoryFilter.SelectedIndex == 0;
                    focusOk = hiddenRows == 0 && Convert.ToBoolean(result) &&
                              rowOk && visibleOk && editorOk && filterReset;
                    Console.WriteLine("focus after import (id={0}, code={1}): hidden={2} selected={3} " +
                        "visible={4} editor={5} filterReset={6} => {7}",
                        targetId, targetCode, hiddenRows == 0, rowOk, visibleOk, editorOk,
                        filterReset, focusOk ? "PASS" : "FAIL");
                }
                catch (Exception exc)
                {
                    Exception root = exc is TargetInvocationException && exc.InnerException != null
                        ? exc.InnerException : exc;
                    Console.WriteLine("focus after import EXCEPTION: " + root.Message);
                }
                // 回归：默认根目录作为模板源存在，且历史模板已归入它。
                bool sourceOk = false;
                try
                {
                    object db = Field(form, "_db");
                    var def = Call(db, "One",
                        "SELECT id, root_path FROM template_source WHERE code = @p0",
                        new object[] { "DEFAULT" })
                        as System.Collections.Generic.Dictionary<string, object>;
                    long assigned = Convert.ToInt64((Call(db, "One",
                        "SELECT COUNT(*) AS n FROM template WHERE source_id IS NOT NULL",
                        new object[0])
                        as System.Collections.Generic.Dictionary<string, object>)["n"]);
                    bool defOk = def != null && !string.IsNullOrEmpty(Convert.ToString(def["root_path"]));
                    sourceOk = defOk && assigned > 0;
                    Console.WriteLine("default source: exists={0} assignedTemplates={1} => {2}",
                        defOk, assigned, sourceOk ? "PASS" : "FAIL");
                }
                catch (Exception exc)
                {
                    Console.WriteLine("default source EXCEPTION: " + exc.Message);
                }
                // 回归：源目录下的文件可被台账路径解析（复制到源后相对/绝对路径往返）。
                bool sourcePathOk = false;
                string smokeSrc = Path.Combine(Path.GetTempPath(),
                    "swtpl_smoke_src_" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                try
                {
                    Directory.CreateDirectory(smokeSrc);
                    object db = Field(form, "_db");
                    string code = "SRC-SMOKE-" + DateTime.Now.ToString("HHmmssfff");
                    Call(db, "Execute",
                        "INSERT INTO template_source (code,label,root_path,note,created_at) " +
                        "VALUES (@p0,@p1,@p2,@p3,@p4)",
                        new object[] { code, "冒烟源", smokeSrc, null,
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") });
                    var row = Call(db, "One", "SELECT id FROM template_source WHERE code = @p0",
                        new object[] { code })
                        as System.Collections.Generic.Dictionary<string, object>;
                    long srcId = Convert.ToInt64(row["id"]);
                    Call(form, "LoadSources");
                    string file = Path.Combine(smokeSrc, "part.SLDPRT");
                    File.WriteAllText(file, "smoke");
                    bool allowed = Convert.ToBoolean(Call(form, "IsAllowedPath", file));
                    string stored = Convert.ToString(Call(form, "ToStoredPath", file));
                    string resolved = Convert.ToString(Call(form, "ResolveLibraryPath", stored));
                    sourcePathOk = allowed && File.Exists(resolved) &&
                                   string.Equals(Path.GetFullPath(file), Path.GetFullPath(resolved),
                                       StringComparison.OrdinalIgnoreCase);
                    Console.WriteLine("source path roundtrip: allowed={0} stored={1} => {2}",
                        allowed, stored, sourcePathOk ? "PASS" : "FAIL");
                    Call(db, "Execute", "DELETE FROM template_source WHERE id = @p0", new object[] { srcId });
                    Call(form, "LoadSources");
                }
                catch (Exception exc)
                {
                    Exception root = exc is TargetInvocationException && exc.InnerException != null
                        ? exc.InnerException : exc;
                    Console.WriteLine("source path EXCEPTION: " + root.Message);
                }
                finally
                {
                    try { if (Directory.Exists(smokeSrc)) Directory.Delete(smokeSrc, true); }
                    catch (Exception) { }
                }
                // 回归：模板管理页工具栏按操作/类型分组（分组标题控件存在）。
                bool groupsOk = false;
                try
                {
                    var page = ((TabControl)Field(form, "_tabs")).TabPages[0];
                    int captions = 0;
                    Func<Control, int> countCaptions = null;
                    countCaptions = c =>
                    {
                        int n = c is Label && ((Label)c).Text != null &&
                                (((Label)c).BackColor == Color.FromArgb(226, 232, 240)) ? 1 : 0;
                        foreach (Control child in c.Controls) n += countCaptions(child);
                        return n;
                    };
                    captions = countCaptions(page);
                    groupsOk = captions >= 5;
                    Console.WriteLine("toolbar group captions: {0} => {1}",
                        captions, groupsOk ? "PASS" : "FAIL");
                }
                catch (Exception exc)
                {
                    Console.WriteLine("toolbar groups EXCEPTION: " + exc.Message);
                }
                bool allOk = ok && filterOk && quickAddOk && focusOk && sourceOk && sourcePathOk && groupsOk;

                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "manager_smoke.png");
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                    bitmap.Save(path, ImageFormat.Png);
                }
                Console.WriteLine("screenshot: " + path);

                var tabsControl = (TabControl)Field(form, "_tabs");
                if (tabsControl != null && tabsControl.TabPages.Count > 1)
                {
                    tabsControl.SelectedIndex = 1;
                    Pump(TimeSpan.FromSeconds(1));
                    string drawingPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "manager_drawing_smoke.png");
                    using (var bitmap = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                        bitmap.Save(drawingPath, ImageFormat.Png);
                    }
                    Console.WriteLine("drawing screenshot: " + drawingPath);

                    if (tabsControl.TabPages.Count > 2)
                    {
                        tabsControl.SelectedIndex = 2;
                        Pump(TimeSpan.FromSeconds(1));
                        string categoryPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "manager_category_smoke.png");
                        using (var bitmap = new Bitmap(form.Width, form.Height))
                        {
                            form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                            bitmap.Save(categoryPath, ImageFormat.Png);
                        }
                        Console.WriteLine("category screenshot: " + categoryPath);
                    }
                }
                form.Close();
                return allOk ? 0 : 2;
            }
        }

        private static SplitContainer FindSplit(Control root)
        {
            var split = root as SplitContainer;
            if (split != null)
                return split;
            foreach (Control child in root.Controls)
            {
                var found = FindSplit(child);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static object Field(object target, string name)
        {
            var field = target.GetType().GetField(name, Private);
            return field == null ? null : field.GetValue(target);
        }

        private static object Call(object target, string name, params object[] args)
        {
            var method = target.GetType().GetMethod(name, Private | BindingFlags.Public);
            if (method == null)
                throw new MissingMethodException(target.GetType().Name, name);
            return method.Invoke(target, args);
        }

        private static void Pump(TimeSpan duration)
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < duration)
            {
                Application.DoEvents();
                Thread.Sleep(30);
            }
        }
    }
}
