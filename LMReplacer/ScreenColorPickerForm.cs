using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    // The frozen display stays in memory only; no screen content is logged or saved.
    internal sealed class ScreenColorPickerForm : Form
    {
        private readonly Bitmap _snapshot;
        private readonly TaskCompletionSource<Color?> _completion = new TaskCompletionSource<Color?>(TaskCreationOptions.RunContinuationsAsynchronously);
        private TransientMenuInput _input;
        private Color? _pendingColor;
        private Color? _selectedColor;
        private MouseButtons _pressedButton;

        public ScreenColorPickerForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            ShowInTaskbar = false;
            TopMost = true;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            Text = "배경색 스포이트";
            _snapshot = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(_snapshot))
                    graphics.CopyFromScreen(Location, Point.Empty, Size, CopyPixelOperation.SourceCopy);
            }
            catch { _snapshot.Dispose(); throw; }
        }

        public Task<Color?> SelectAsync(Form owner)
        {
            if (IsDisposed || Visible) throw new InvalidOperationException("The screen color picker is already open or disposed.");
            Show(owner);
            try { _input = new TransientMenuInput(this, (point, leftDown) => true, Close, watchEscape: true); }
            catch { Close(); throw; }
            return _completion.Task;
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var value = base.CreateParams;
                value.ExStyle |= WindowManager.WS_EX_TOOLWINDOW | WindowManager.WS_EX_NOACTIVATE;
                return value;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.DrawImageUnscaled(_snapshot, Point.Empty);
            TextRenderer.DrawText(e.Graphics, "스포이트: 화면을 클릭하세요.  Esc / 오른쪽 클릭: 취소", Font,
                new Rectangle(20, 20, 460, 30), Color.White, Color.Black,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Right) return;
            _pressedButton = e.Button;
            _pendingColor = e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)
                ? (Color?)_snapshot.GetPixel(e.X, e.Y) : null;
            Capture = true;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressedButton == MouseButtons.None || e.Button != _pressedButton) return;
            _selectedColor = ClientRectangle.Contains(e.Location) ? _pendingColor : null;
            _pressedButton = MouseButtons.None;
            Capture = false;
            Close();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_pressedButton == MouseButtons.None || Capture) return;
            _pressedButton = MouseButtons.None;
            _pendingColor = null;
            Close();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) return;
            _input?.Dispose();
            _completion?.TrySetResult(_selectedColor);
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == WindowManager.WM_MOUSEACTIVATE) { m.Result = (IntPtr)WindowManager.MA_NOACTIVATE; return; }
            if (m.Msg == 0x007E) { Close(); return; } // Display topology changed; the snapshot is stale.
            base.WndProc(ref m);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _input?.Dispose();
            _input = null;
            _completion.TrySetResult(_selectedColor);
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _input?.Dispose();
                _completion.TrySetResult(null);
                _snapshot?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
