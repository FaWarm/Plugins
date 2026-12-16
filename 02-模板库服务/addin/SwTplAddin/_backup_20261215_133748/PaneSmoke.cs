using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SwTplAddin;

namespace PaneSmoke
{
    /// <summary>把 SwTplPane 放进独立窗口做 UI 冒烟：等列表加载、选中模板与参数、窗口截图。</summary>
    internal static class Program
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();

            // 错误弹窗冒烟：PaneSmoke.exe --error-dialog
            // 用于验证“报错弹窗 + 处理建议”这一 UI 防御链路，不触碰 SolidWorks。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--error-dialog") >= 0)
            {
                TplDialog.Show(null, "图纸同步", new TplUserException(
                    "模拟：SolidWorks COM 服务端故障", "图纸同步/insert-dims",
                    TplGuard.SwRestartRemedy));
                Console.WriteLine("error dialog smoke done");
                return 0;
            }

            {
                var form = new Form
                {
                    Text = "SwTplPane smoke",
                    Width = 1280,
                    Height = 860,
                    StartPosition = FormStartPosition.CenterScreen
                };
                var pane = new SwTplPane { Dock = DockStyle.Fill };
                form.Controls.Add(pane);
                form.Show();

                Pump(TimeSpan.FromSeconds(9));
                var list = (ListView)Field(pane, "_list");
                var title = (Label)Field(pane, "_title");
                var grid = (DataGridView)Field(pane, "_grid");
                Console.WriteLine("list items: " + list.Items.Count);

                if (list.Items.Count > 0)
                {
                    // 主页面只显示 active 模板，其中可能含 basic（无参数）模板。
                    // 选第一个以保证冒烟验证落在有参数/缩略图的模板上。
                    list.Items[0].Selected = true;
                    list.Select();
                }
                Pump(TimeSpan.FromSeconds(6));
                Console.WriteLine("title: " + title.Text);
                Console.WriteLine("grid rows: " + grid.Rows.Count);
                if (grid.Rows.Count > 0)
                {
                    grid.CurrentCell = grid.Rows[0].Cells[0];
                    grid.Rows[0].Selected = true;
                    grid.Focus();
                    Console.WriteLine("selected rows: " + grid.SelectedRows.Count +
                                      " row0 tag: " + (grid.Rows[0].Tag == null ? "null" : grid.Rows[0].Tag.GetType().Name));
                    var caption = (Label)Field(pane, "_caption");
                    Console.WriteLine("caption: " + caption.Text);
                }
                Pump(TimeSpan.FromSeconds(4));

                var thumb = (PictureBox)Field(pane, "_thumb");
                Console.WriteLine("thumb image: " + (thumb.Image != null));
                bool valueReadOnly = grid.Columns["value"] != null && grid.Columns["value"].ReadOnly;
                Console.WriteLine("value column read-only (no session): " + valueReadOnly);
                var openBtn = (Button)Field(pane, "_openBtn");
                Console.WriteLine("3D button row visible: " +
                    (openBtn.Parent != null && openBtn.Parent.Height >= openBtn.Height));

                var tips = (ToolTip)Field(pane, "_tips");
                int missingTooltips = MissingTooltips(pane, tips);
                Console.WriteLine("buttons without tooltip: " + missingTooltips);

                int managerTabs;
                using (var manager = new LibraryManagerForm())
                {
                    managerTabs = manager.TabCount;
                    Console.WriteLine("manager tabs: " + managerTabs);
                }

                // 主页面只显示 active 模板（当前 1 个）；管理弹窗显示全部并保持 3 个页签。
                // DrawToBitmap may force control re-creation, so capture the pass criteria first.
                bool ok = list.Items.Count >= 1 && grid.Rows.Count > 0 &&
                          thumb.Image != null && valueReadOnly &&
                          missingTooltips == 0 && managerTabs == 3;
                Console.WriteLine("check: activeTemplates={0} params={1} thumb={2} readonly={3} tooltips={4} manager={5} => {6}",
                                  list.Items.Count >= 1, grid.Rows.Count > 0,
                                  thumb.Image != null, valueReadOnly, missingTooltips == 0,
                                  managerTabs == 3, ok ? "PASS" : "FAIL");

                var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pane_smoke.png");
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                    bitmap.Save(path, ImageFormat.Png);
                }
                Console.WriteLine("screenshot: " + path);
                form.Close();

                return ok ? 0 : 2;
            }
        }

        private static int MissingTooltips(Control root, ToolTip tips)
        {
            int missing = 0;
            foreach (Control child in root.Controls)
            {
                var button = child as Button;
                if (button != null && tips != null &&
                    string.IsNullOrEmpty(tips.GetToolTip(button)))
                    missing++;
                missing += MissingTooltips(child, tips);
            }
            return missing;
        }

        private static object Field(object target, string name)
        {
            var field = target.GetType().GetField(name, Private);
            return field == null ? null : field.GetValue(target);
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
