using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

namespace SwTplAddin
{
    /// <summary>
    /// TaskPane COM 外壳：SolidWorks ITaskpaneView.AddControl 需要一个 COM 可见的 WinForms
    /// UserControl，因此这里只做承载；真正的界面是 WPF TaskPaneView（DESIGN.md §10）。
    /// GUID / ProgID 与旧版保持一致，注册脚本无需改动，升级即原位替换。
    /// </summary>
    [ComVisible(true)]
    [Guid("B3C9F1D2-8A44-4F6B-A1E0-2D7C5E9B4A63")]
    [ProgId("SwTplAddin.SwTplPane")]
    public class SwTplPane : UserControl
    {
        private readonly ElementHost _host;
        private readonly TaskPaneView _view;

        public SwTplPane()
        {
            Dock = DockStyle.Fill;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = System.Drawing.Color.White;
            _view = new TaskPaneView(this);
            _host = new ElementHost { Dock = DockStyle.Fill, Child = _view };
            Controls.Add(_host);
        }

        /// <summary>承载的 WPF 视图，供 PaneSmoke 断言与驱动。</summary>
        public TaskPaneView View { get { return _view; } }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _host != null)
            {
                _host.Child = null;
                _host.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
