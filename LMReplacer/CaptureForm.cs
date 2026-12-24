using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    public class CaptureForm : Form
    {
        private const int MinimumSelectionSize = 10;
        private const int CaptureDelayMs = 50;
        private const int FlashDurationMs = 1000;

        private Point _startPoint;
        private Rectangle _selectionRect;
        private bool _isSelecting;
        private bool _isProcessingCapture;
        private Color _borderColor = Color.Red;

        // Callback: returns the captured bitmap
        public Action<Bitmap> OnCaptured;

        public CaptureForm()
        {
            this.FormBorderStyle = FormBorderStyle.None;
            this.TopMost = true;
            this.ShowInTaskbar = false;
            this.Cursor = Cursors.Cross;
            this.DoubleBuffered = true;
            this.StartPosition = FormStartPosition.Manual;
            this.BackColor = Color.Black;
            this.Opacity = 0.3;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            this.Location = SystemInformation.VirtualScreen.Location;
            this.Size = SystemInformation.VirtualScreen.Size;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get
            {
                return true;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (_isProcessingCapture)
            {
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                _isSelecting = true;
                _startPoint = e.Location;
                _selectionRect = new Rectangle(e.Location, Size.Empty);
                _borderColor = Color.Red;
                Invalidate();
            }
            else if (e.Button == MouseButtons.Right)
            {
                this.Close();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_isSelecting || _isProcessingCapture)
            {
                return;
            }

            int x = Math.Min(_startPoint.X, e.X);
            int y = Math.Min(_startPoint.Y, e.Y);
            int w = Math.Abs(_startPoint.X - e.X);
            int h = Math.Abs(_startPoint.Y - e.Y);
            _selectionRect = new Rectangle(x, y, w, h);
            Invalidate();
        }

        protected override async void OnMouseUp(MouseEventArgs e)
        {
            if (!_isSelecting || _isProcessingCapture)
            {
                return;
            }

            _isSelecting = false;
            if (_selectionRect.Width <= MinimumSelectionSize || _selectionRect.Height <= MinimumSelectionSize)
            {
                this.Close();
                return;
            }

            _isProcessingCapture = true;
            Bitmap capturedBitmap = null;
            bool delivered = false;

            try
            {
                this.Hide();
                await Task.Delay(CaptureDelayMs);

                using (Bitmap sc = new Bitmap(_selectionRect.Width, _selectionRect.Height))
                {
                    using (Graphics g = Graphics.FromImage(sc))
                    {
                        g.CopyFromScreen(this.PointToScreen(_selectionRect.Location), Point.Empty, _selectionRect.Size);
                    }

                    capturedBitmap = (Bitmap)sc.Clone();
                }

                this.Show();
                this.BringToFront();
                _borderColor = Color.Yellow;
                Refresh();
                await Task.Delay(FlashDurationMs);

                if (OnCaptured != null)
                {
                    OnCaptured(capturedBitmap);
                    delivered = true;
                }
            }
            catch (Exception ex)
            {
                if (!delivered && capturedBitmap != null)
                {
                    capturedBitmap.Dispose();
                }

                DiagnosticMessageBox.Show("Capture Failed: " + ex.Message, exception: ex);
            }
            finally
            {
                this.Close();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_selectionRect.Width <= 0 || _selectionRect.Height <= 0)
            {
                return;
            }

            using (Pen pen = new Pen(_borderColor, 2))
            {
                e.Graphics.DrawRectangle(pen, _selectionRect);
            }
        }
    }
}
