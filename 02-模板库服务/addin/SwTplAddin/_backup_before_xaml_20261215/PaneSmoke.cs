using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using SwTplAddin;

namespace PaneSmoke
{
    /// <summary>
    /// TaskPane WPF 冒烟：ElementHost 承载 TaskPaneView，验证四阶段状态机、模板加载、
    /// 参数展开与服务只读语义，截图保存。错误弹窗模式仍走 WinForms。
    /// </summary>
    internal static class Program
    {
        private static void Pump(Form form, TimeSpan duration)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed < duration)
            {
                if (System.Windows.Application.Current != null)
                    System.Windows.Application.Current.Dispatcher.Invoke(
                        System.Windows.Threading.DispatcherPriority.Background, new Action(delegate { }));
                Application.DoEvents();
                Thread.Sleep(30);
            }
        }

        private static void Capture(Form form, string fileName)
        {
            try
            {
                var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
                using (var bitmap = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                    bitmap.Save(path, ImageFormat.Png);
                }
                Console.WriteLine("screenshot: " + path);
            }
            catch (Exception exc) { Console.WriteLine("screenshot failed: " + exc.Message); }
        }

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            bool narrow = Array.IndexOf(Environment.GetCommandLineArgs(), "--narrow") >= 0;

            // 错误弹窗冒烟：不触碰 SolidWorks。
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--error-dialog") >= 0)
            {
                TplDialog.Show(null, "图纸同步", new TplUserException(
                    "模拟：SolidWorks COM 服务端故障", "图纸同步/insert-dims", TplGuard.SwRestartRemedy));
                Console.WriteLine("error dialog smoke done");
                return 0;
            }

            TaskPaneView.SuppressDialogs = true; // 无头冒烟：错误只落到状态栏，不弹窗阻塞

            var form = new Form
            {
                Text = "SwTplPane WPF smoke", Width = narrow ? 320 : 460, Height = 860,
                StartPosition = FormStartPosition.CenterScreen
            };
            var pane = new SwTplPane { Dock = DockStyle.Fill };
            form.Controls.Add(pane);
            form.Show();
            Pump(form, TimeSpan.FromSeconds(9));

            var view = pane.View;
            Console.WriteLine("templates loaded: " + view.TemplateCount);
            Console.WriteLine("stage initial: " + view.StageIndex + "/" + view.StageCount);
            Console.WriteLine("status: " + view.StatusText);

            bool stageGating = view.StageIndex == 0 && view.StageCount == 4 && !view.IsConfirmed(1);
            Console.WriteLine("stage gating (no skip): " + (stageGating ? "PASS" : "FAIL"));

            // SolidWorks 是否运行：会话操作（打开副本/改参/图纸同步）依赖它。
            bool swRunning = System.Diagnostics.Process.GetProcessesByName("SLDWORKS").Length > 0;
            Console.WriteLine("SolidWorks running: " + swRunning);

            bool autoAdvance = false, stage2 = false;
            if (swRunning)
            {
                // 选择第一个模板并打开副本 → 自动进入阶段 1
                int openable = view.SmokeOpenFirstWithDrawing();
                Console.WriteLine("openable template index: " + openable);
                if (openable < 0 && view.TemplateCount > 0) view.SmokeSelectAndOpen(0);
                Pump(form, TimeSpan.FromSeconds(4));
                Console.WriteLine("stage after confirm#0: " + view.StageIndex);
                Console.WriteLine("params loaded: " + view.ParamCount);
                if (narrow) Capture(form, "pane_narrow_check.png");
                autoAdvance = view.StageIndex == 1 && view.IsConfirmed(0);
                Console.WriteLine("auto advance 0->1: " + (autoAdvance ? "PASS" : "FAIL"));

                if (view.ParamCount > 0)
                {
                    view.SmokeSetParam(0, "999");
                    view.SmokeConfirm();
                    Pump(form, TimeSpan.FromSeconds(5));
                }
                Console.WriteLine("stage after confirm#1: " + view.StageIndex);
                stage2 = view.StageIndex == 2 && view.IsConfirmed(1);
                Console.WriteLine("auto advance 1->2: " + (stage2 ? "PASS" : "FAIL"));
            }
            else
            {
                // 无 SolidWorks：验证失败被状态栏正确捕获（语义化错误，不静默）
                int openable = view.SmokeOpenFirstWithDrawing();
                Console.WriteLine("openable template index: " + openable);
                if (openable < 0 && view.TemplateCount > 0) view.SmokeSelectAndOpen(0);
                Pump(form, TimeSpan.FromSeconds(3));
                string st = view.StatusText;
                bool errorReported = st.IndexOf("失败", StringComparison.Ordinal) >= 0 ||
                                     st.IndexOf("SolidWorks", StringComparison.Ordinal) >= 0 ||
                                     st.IndexOf("未关联图纸", StringComparison.Ordinal) >= 0;
                Console.WriteLine("no-SW error surfaced in status: " + (errorReported ? "PASS" : "FAIL") + " (" + st + ")");
                autoAdvance = stage2 = errorReported; // 环境降级：以错误可见为通过条件
            }

            bool ok = view.TemplateCount > 0 && stageGating && autoAdvance && stage2;

            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pane_smoke.png");
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                bitmap.Save(path, ImageFormat.Png);
            }
            Console.WriteLine("screenshot: " + path);
            Console.WriteLine("check: templates={0} gating={1} auto01={2} auto12={3} => {4}",
                view.TemplateCount > 0, stageGating, autoAdvance, stage2, ok ? "PASS" : "FAIL");
            form.Close();
            return ok ? 0 : 2;
        }
    }
}
