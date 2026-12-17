using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

namespace SwDrawingToolsAddin
{
    /// <summary>COM 可见的 WinForms 外壳，承载 WPF 视图。</summary>
    [ComVisible(true)]
    [Guid("E5C1A8F4-6D20-4B73-9A05-1C8F2E4D7B69")]
    [ProgId("SwDrawingToolsAddin.Pane")]
    public class SwDrawingToolsPane : UserControl
    {
        private readonly ElementHost _host;
        private readonly ToolPaneView _view;

        public SwDrawingToolsPane()
        {
            Dock = DockStyle.Fill;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = System.Drawing.Color.White;
            _view = new ToolPaneView();
            _host = new ElementHost { Dock = DockStyle.Fill, Child = _view };
            Controls.Add(_host);
        }

        public ToolPaneView View { get { return _view; } }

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
