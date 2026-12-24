using System;
using System.Drawing;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class MainPanelCaptureAreaSelectionForm : Form
    {
        private const int MinimumSelectionSize = 10;

        private readonly Color _selectionColor;
        private Point _startPoint;
        private Point _startScreenPoint;
        private Rectangle _selectionRect;
        private Rectangle _selectionScreenRect;
        private bool _isSelecting;

        public Rectangle SelectedBoundsOnScreen { get; private set; }

        public MainPanelCaptureAreaSelectionForm(CaptureOverlayColor overlayColor)
        {
            _selectionColor = GetSelectionColor(overlayColor);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            TopMost = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            Opacity = 0.3;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Location = SystemInformation.VirtualScreen.Location;
            Size = SystemInformation.VirtualScreen.Size;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams createParams = base.CreateParams;
                createParams.ExStyle |= WindowManager.WS_EX_NOACTIVATE | WindowManager.WS_EX_TOOLWINDOW;
                return createParams;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _isSelecting = true;
                Capture = true;
                _startPoint = e.Location;
                _startScreenPoint = Cursor.Position;
                _selectionRect = new Rectangle(e.Location, Size.Empty);
                _selectionScreenRect = new Rectangle(_startScreenPoint, Size.Empty);
                Invalidate();
            }
            else if (e.Button == MouseButtons.Right)
            {
                Capture = false;
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_isSelecting)
            {
                return;
            }

            int x = Math.Min(_startPoint.X, e.X);
            int y = Math.Min(_startPoint.Y, e.Y);
            int width = Math.Abs(_startPoint.X - e.X);
            int height = Math.Abs(_startPoint.Y - e.Y);
            _selectionRect = new Rectangle(x, y, width, height);

            Point screenPoint = Cursor.Position;
            _selectionScreenRect = CreateNormalizedRectangle(_startScreenPoint, screenPoint);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!_isSelecting)
            {
                return;
            }

            _isSelecting = false;
            Capture = false;
            _selectionScreenRect = CreateNormalizedRectangle(_startScreenPoint, Cursor.Position);
            if (_selectionScreenRect.Width < MinimumSelectionSize || _selectionScreenRect.Height < MinimumSelectionSize)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            SelectedBoundsOnScreen = _selectionScreenRect;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static Rectangle CreateNormalizedRectangle(Point start, Point end)
        {
            int x = Math.Min(start.X, end.X);
            int y = Math.Min(start.Y, end.Y);
            int width = Math.Abs(start.X - end.X);
            int height = Math.Abs(start.Y - end.Y);
            return new Rectangle(x, y, width, height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_selectionRect.Width <= 0 || _selectionRect.Height <= 0)
            {
                return;
            }

            using (Pen pen = new Pen(_selectionColor, 2))
            {
                e.Graphics.DrawRectangle(pen, _selectionRect);
            }
        }

        private static Color GetSelectionColor(CaptureOverlayColor overlayColor)
        {
            switch (overlayColor)
            {
                case CaptureOverlayColor.Green:
                    return Color.LimeGreen;
                case CaptureOverlayColor.Blue:
                    return Color.DodgerBlue;
                default:
                    return Color.Red;
            }
        }
    }}
