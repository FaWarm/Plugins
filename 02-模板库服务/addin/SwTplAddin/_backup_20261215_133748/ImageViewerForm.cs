using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SwTplAddin
{
    /// <summary>
    /// 大图查看器：以鼠标位置为中心滚轮缩放、按住左键拖动平移，
    /// 提供适应窗口 / 1:1 / 放大 / 缩小按钮，Esc 或双击关闭。
    /// 用于 TaskPane 里尺寸截图和缩略图的放大查看。
    /// </summary>
    public sealed class ImageViewerForm : Form
    {
        private readonly Image _image;
        private readonly PictureBox _canvas;
        private readonly Label _hint;
        private ToolStripLabel _zoomLabel;
        private double _zoom = 1.0;
        private Point _pan = Point.Empty;
        private Point _dragStart;
        private bool _dragging;
        private bool _fitOnOpen = true;

        private static readonly Bitmap ZoomInIcon = MakeGlyph("+");
        private static readonly Bitmap ZoomOutIcon = MakeGlyph("-");
        private static readonly Bitmap FitIcon = MakeGlyph("F");
        private static readonly Bitmap ActualIcon = MakeGlyph("1");

        public ImageViewerForm(Image image, string title)
        {
            _image = image;
            Text = "放大查看 - " + (title ?? "图片");
            StartPosition = FormStartPosition.CenterScreen;
            Width = Math.Min(1100, Screen.PrimaryScreen.WorkingArea.Width - 80);
            Height = Math.Min(820, Screen.PrimaryScreen.WorkingArea.Height - 80);
            MinimumSize = new Size(480, 360);
            BackColor = Color.FromArgb(32, 36, 44);
            ShowInTaskbar = false;

            var toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, BackColor = Color.FromArgb(48, 54, 65), ForeColor = Color.White };
            toolbar.Items.Add(new ToolStripButton("放大", ZoomInIcon, delegate { ZoomBy(1.25); })
            {
                ForeColor = Color.White,
                ToolTipText = "放大（滚轮向上也可以放大）"
            });
            toolbar.Items.Add(new ToolStripButton("缩小", ZoomOutIcon, delegate { ZoomBy(0.8); })
            {
                ForeColor = Color.White,
                ToolTipText = "缩小（滚轮向下也可以缩小）"
            });
            toolbar.Items.Add(new ToolStripSeparator());
            toolbar.Items.Add(new ToolStripButton("适应窗口", FitIcon, delegate { FitToWindow(); })
            {
                ForeColor = Color.White,
                ToolTipText = "缩放并居中，使整张图适应窗口"
            });
            toolbar.Items.Add(new ToolStripButton("1:1", ActualIcon, delegate { SetZoom(1.0, true); })
            {
                ForeColor = Color.White,
                ToolTipText = "按原始像素尺寸显示"
            });
            toolbar.Items.Add(new ToolStripSeparator());
            _zoomLabel = new ToolStripLabel("100%") { ForeColor = Color.White, AutoSize = true };
            toolbar.Items.Add(_zoomLabel);

            _canvas = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Normal,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            _canvas.Paint += CanvasPaint;
            _canvas.MouseWheel += CanvasMouseWheel;
            _canvas.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    _dragging = true;
                    _dragStart = new Point(e.X - _pan.X, e.Y - _pan.Y);
                    _canvas.Cursor = Cursors.SizeAll;
                }
            };
            _canvas.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_dragging) return;
                _pan = new Point(e.X - _dragStart.X, e.Y - _dragStart.Y);
                _canvas.Invalidate();
            };
            _canvas.MouseUp += delegate(object s, MouseEventArgs e)
            {
                _dragging = false;
                _canvas.Cursor = Cursors.Hand;
            };
            _canvas.DoubleClick += delegate { Close(); };

            _hint = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(200, 205, 215),
                BackColor = Color.FromArgb(32, 36, 44),
                Text = "滚轮缩放 · 左键拖动平移 · 双击/Esc 关闭 · 原图 " + _image.Width + "×" + _image.Height
            };

            Controls.Add(_canvas);
            Controls.Add(toolbar);
            Controls.Add(_hint);

            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
            Shown += delegate { if (_fitOnOpen) FitToWindow(); };
            Resize += delegate { if (_fitOnOpen) FitToWindow(); };
        }

        private void CanvasPaint(object sender, PaintEventArgs e)
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.SmoothingMode = SmoothingMode.HighQuality;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            int w = Math.Max(1, (int)Math.Round(_image.Width * _zoom));
            int h = Math.Max(1, (int)Math.Round(_image.Height * _zoom));
            var rect = new Rectangle(_pan.X, _pan.Y, w, h);
            e.Graphics.DrawImage(_image, rect);
            using (var pen = new Pen(Color.FromArgb(90, 96, 110), 1))
                e.Graphics.DrawRectangle(pen, rect);
        }

        private void CanvasMouseWheel(object sender, MouseEventArgs e)
        {
            // 以光标位置为锚点缩放，缩放后保持光标下的像素不动。
            double oldZoom = _zoom;
            double factor = e.Delta > 0 ? 1.18 : 1.0 / 1.18;
            double newZoom = Math.Max(0.05, Math.Min(20.0, oldZoom * factor));
            double px = (e.X - _pan.X) / oldZoom;
            double py = (e.Y - _pan.Y) / oldZoom;
            _zoom = newZoom;
            _pan = new Point((int)Math.Round(e.X - px * newZoom), (int)Math.Round(e.Y - py * newZoom));
            _fitOnOpen = false;
            _canvas.Invalidate();
            UpdateZoomLabel();
        }

        private void ZoomBy(double factor)
        {
            int cx = _canvas.ClientSize.Width / 2;
            int cy = _canvas.ClientSize.Height / 2;
            double oldZoom = _zoom;
            double newZoom = Math.Max(0.05, Math.Min(20.0, oldZoom * factor));
            double ix = (cx - _pan.X) / oldZoom;
            double iy = (cy - _pan.Y) / oldZoom;
            _zoom = newZoom;
            _pan = new Point((int)Math.Round(cx - ix * newZoom), (int)Math.Round(cy - iy * newZoom));
            _fitOnOpen = false;
            _canvas.Invalidate();
            UpdateZoomLabel();
        }

        private void SetZoom(double zoom, bool center)
        {
            _zoom = zoom;
            _fitOnOpen = false;
            if (center)
                _pan = new Point((_canvas.ClientSize.Width - (int)(_image.Width * _zoom)) / 2,
                                 (_canvas.ClientSize.Height - (int)(_image.Height * _zoom)) / 2);
            _canvas.Invalidate();
            UpdateZoomLabel();
        }

        private void FitToWindow()
        {
            if (_image == null || _canvas.ClientSize.Width <= 0 || _canvas.ClientSize.Height <= 0)
                return;
            double sx = (double)(_canvas.ClientSize.Width - 24) / _image.Width;
            double sy = (double)(_canvas.ClientSize.Height - 24) / _image.Height;
            _zoom = Math.Max(0.05, Math.Min(20.0, Math.Min(sx, sy)));
            _pan = new Point((_canvas.ClientSize.Width - (int)(_image.Width * _zoom)) / 2,
                             (_canvas.ClientSize.Height - (int)(_image.Height * _zoom)) / 2);
            _fitOnOpen = true;
            _canvas.Invalidate();
            UpdateZoomLabel();
        }

        private void UpdateZoomLabel()
        {
            if (_zoomLabel != null)
                _zoomLabel.Text = ((int)Math.Round(_zoom * 100)) + "%";
        }

        private static Bitmap MakeGlyph(string text)
        {
            var bmp = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                using (var font = new Font("Segoe UI", 11F, FontStyle.Bold))
                using (var brush = new SolidBrush(Color.White))
                    g.DrawString(text, font, brush, new PointF(1, -1));
            }
            return bmp;
        }

        // 工具栏小图标为 static 共享，随进程存活即可；不在此处释放，
        // 否则关闭一个查看器会让其他实例的 ToolStrip 图标失效。
    }
}
