using System;
using System.Drawing;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class MainPanelOverlayForm : Form
    {
        private static readonly Color SurfaceColor = Color.FromArgb(242, 242, 242);
        private static readonly Color PressedSurfaceColor = Color.FromArgb(248, 248, 248);
        private const int ResizeGripThickness = 6;
        private const int MoveButtonWidth = 44;
        private const int MoveButtonHeight = 28;
        private const int ChromePadding = 6;
        private const int MinimumCaptureContentSize = 20;
        private const int CaptureFlashDurationMilliseconds = 1000;
        private const int CaptureFlashThickness = 4;

        private readonly IMainPanelViewActions _coordinator;
        private readonly CaptureOverlayColor _overlayColor;
        private readonly Button _btnMove = new Button();
        private readonly Timer _captureFlashTimer = new Timer();
        private Rectangle _captureFlashBounds = Rectangle.Empty;
        private bool _captureFlashVisible;
        private readonly Color _captureBorderColor;
        private int _captureBorderThickness = MainPanelSettings.DefaultCaptureOverlayThickness;

        public MainPanelOverlayForm(IMainPanelViewActions coordinator, CaptureOverlayColor overlayColor)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            _overlayColor = overlayColor;
            _captureBorderColor = CaptureOverlayColorCatalog.GetColor(overlayColor);
            InitializeUi();
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Magenta;
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = CaptureOverlayColorCatalog.GetDisplayName(_overlayColor) + " Capture Overlay";
            TransparencyKey = Color.Magenta;

            UpdateMinimumSize();
            _btnMove.Text = string.Empty;
            _btnMove.Size = new Size(MoveButtonWidth, MoveButtonHeight);
            _btnMove.Margin = Padding.Empty;
            _btnMove.Padding = Padding.Empty;
            _btnMove.FlatStyle = FlatStyle.Flat;
            _btnMove.UseVisualStyleBackColor = false;
            _btnMove.BackColor = SurfaceColor;
            _btnMove.ForeColor = Color.Black;
            _btnMove.FlatAppearance.BorderSize = 0;
            _btnMove.FlatAppearance.BorderColor = SurfaceColor;
            _btnMove.FlatAppearance.MouseDownBackColor = PressedSurfaceColor;
            _btnMove.FlatAppearance.MouseOverBackColor = SurfaceColor;
            _btnMove.Paint += BtnMove_Paint;
            _btnMove.Click += (s, e) =>
            {
                _coordinator.BeginSelectOverlayCaptureArea(_overlayColor);
            };

            _captureFlashTimer.Interval = CaptureFlashDurationMilliseconds;
            _captureFlashTimer.Tick += CaptureFlashTimer_Tick;

            Controls.Add(_btnMove);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearCaptureFlash();
                _captureFlashTimer.Dispose();
            }

            base.Dispose(disposing);
        }

        internal CaptureOverlayColor OverlayColor => _overlayColor;

        public Rectangle GetCaptureBoundsOnScreen()
        {
            return RectangleToScreen(GetCaptureContentBoundsClient());
        }

        public void SetCaptureBoundsOnScreen(Rectangle captureBoundsOnScreen)
        {
            if (captureBoundsOnScreen.Width <= 0 || captureBoundsOnScreen.Height <= 0)
            {
                return;
            }

            Bounds = GetWindowBoundsForCaptureBounds(captureBoundsOnScreen);
            Invalidate();
        }

        public void ApplyLayoutLock(bool locked)
        {
            _btnMove.Enabled = !locked;
            _btnMove.Visible = !locked;
            Invalidate();
        }

        public void SetOverlayOpacityPercent(int opacityPercent)
        {
            int clamped = Math.Max(0, Math.Min(100, opacityPercent));
            Opacity = clamped / 100d;
        }

        public void SetCaptureBorderThickness(int thickness)
        {
            int normalized = MainPanelSettings.NormalizeCaptureOverlayThickness(thickness);
            if (_captureBorderThickness == normalized)
            {
                return;
            }

            Rectangle captureBoundsOnScreen = IsHandleCreated
                ? GetCaptureBoundsOnScreen()
                : Rectangle.Empty;

            _captureBorderThickness = normalized;
            UpdateMinimumSize();

            if (captureBoundsOnScreen.Width > 0 && captureBoundsOnScreen.Height > 0)
            {
                Bounds = GetWindowBoundsForCaptureBounds(captureBoundsOnScreen);
            }

            if (_captureFlashVisible)
            {
                _captureFlashBounds = Rectangle.Inflate(GetCaptureContentBoundsClient(), CaptureFlashThickness, CaptureFlashThickness);
            }

            Invalidate();
        }

        public void FlashCaptureBorderInverted()
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                if (IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke(new Action(FlashCaptureBorderInverted));
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }

                return;
            }

            if (!Visible)
            {
                return;
            }

            ClearCaptureFlash();
            Rectangle captureBounds = GetCaptureContentBoundsClient();
            if (captureBounds.Width <= 0 || captureBounds.Height <= 0)
            {
                return;
            }

            _captureFlashBounds = Rectangle.Inflate(captureBounds, CaptureFlashThickness, CaptureFlashThickness);
            _captureFlashVisible = true;
            InvalidateCaptureFlash(_captureFlashBounds, true);
            _captureFlashTimer.Stop();
            _captureFlashTimer.Start();
        }

        private void CaptureFlashTimer_Tick(object sender, EventArgs e)
        {
            ClearCaptureFlash();
        }

        private void ClearCaptureFlash()
        {
            _captureFlashTimer.Stop();
            if (!_captureFlashVisible)
            {
                return;
            }

            Rectangle previousFlashBounds = _captureFlashBounds;
            _captureFlashVisible = false;
            _captureFlashBounds = Rectangle.Empty;
            InvalidateCaptureFlash(previousFlashBounds, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams createParams = base.CreateParams;
                createParams.ExStyle |= WindowManager.WS_EX_TOOLWINDOW | WindowManager.WS_EX_NOACTIVATE;
                return createParams;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _btnMove.Location = new Point(
                Math.Max(ChromePadding, (ClientSize.Width - MoveButtonWidth) / 2),
                ChromePadding);

            if (_captureFlashVisible)
            {
                _captureFlashBounds = Rectangle.Inflate(GetCaptureContentBoundsClient(), CaptureFlashThickness, CaptureFlashThickness);
            }

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle captureBounds = GetCaptureBorderBoundsClient();

            if (captureBounds.Width > 0 && captureBounds.Height > 0)
            {
                DrawCaptureBorder(e.Graphics, captureBounds);
            }

            DrawCaptureFlash(e.Graphics);
        }

        private void DrawCaptureBorder(Graphics graphics, Rectangle captureBounds)
        {
            ControlPaint.DrawBorder(
                graphics,
                captureBounds,
                _captureBorderColor,
                _captureBorderThickness,
                ButtonBorderStyle.Solid,
                _captureBorderColor,
                _captureBorderThickness,
                ButtonBorderStyle.Solid,
                _captureBorderColor,
                _captureBorderThickness,
                ButtonBorderStyle.Solid,
                _captureBorderColor,
                _captureBorderThickness,
                ButtonBorderStyle.Solid);
        }

        private void DrawCaptureFlash(Graphics graphics)
        {
            if (!_captureFlashVisible || _captureFlashBounds.Width <= 0 || _captureFlashBounds.Height <= 0)
            {
                return;
            }

            Rectangle drawBounds = new Rectangle(
                _captureFlashBounds.Left,
                _captureFlashBounds.Top,
                Math.Max(1, _captureFlashBounds.Width - 1),
                Math.Max(1, _captureFlashBounds.Height - 1));

            using (Pen lightPen = new Pen(Color.White, CaptureFlashThickness))
            using (Pen darkPen = new Pen(Color.Black, Math.Max(1, CaptureFlashThickness / 2)))
            {
                graphics.DrawRectangle(lightPen, drawBounds);

                Rectangle innerBounds = Rectangle.Inflate(drawBounds, -CaptureFlashThickness, -CaptureFlashThickness);
                if (innerBounds.Width > 0 && innerBounds.Height > 0)
                {
                    graphics.DrawRectangle(darkPen, innerBounds);
                }
            }
        }

        private void BtnMove_Paint(object sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            Rectangle glyphBounds = new Rectangle(
                (_btnMove.ClientSize.Width - 16) / 2,
                (_btnMove.ClientSize.Height - 16) / 2,
                16,
                16);

            using (Pen outlinePen = new Pen(Color.FromArgb(40, 40, 40), 2f))
            using (Pen hatchPen = new Pen(Color.FromArgb(80, 80, 80), 1f))
            {
                System.Drawing.Drawing2D.GraphicsState state = e.Graphics.Save();
                Rectangle hatchBounds = Rectangle.Inflate(glyphBounds, -2, -2);
                e.Graphics.SetClip(hatchBounds);

                for (int offset = -glyphBounds.Height; offset < glyphBounds.Width; offset += 5)
                {
                    int x1 = glyphBounds.Left + Math.Max(0, offset);
                    int y1 = glyphBounds.Top + Math.Max(0, -offset);
                    int x2 = glyphBounds.Left + Math.Min(glyphBounds.Width, offset + glyphBounds.Height);
                    int y2 = glyphBounds.Top + Math.Min(glyphBounds.Height, glyphBounds.Height - Math.Max(0, -offset));
                    e.Graphics.DrawLine(hatchPen, x1, y1, x2, y2);
                }

                e.Graphics.Restore(state);
                e.Graphics.DrawRectangle(outlinePen, glyphBounds);
            }
        }

        private int GetCaptureTopInset()
        {
            return (ChromePadding * 2) + MoveButtonHeight;
        }

        private void UpdateMinimumSize()
        {
            MinimumSize = new Size(
                MinimumCaptureContentSize + (_captureBorderThickness * 2),
                GetCaptureTopInset() + _captureBorderThickness + MinimumCaptureContentSize);
        }

        private Rectangle GetCaptureContentBoundsClient()
        {
            int topInset = GetCaptureTopInset();
            return new Rectangle(
                _captureBorderThickness,
                topInset,
                Math.Max(1, ClientSize.Width - (_captureBorderThickness * 2)),
                Math.Max(1, ClientSize.Height - topInset - _captureBorderThickness));
        }

        private Rectangle GetCaptureBorderBoundsClient()
        {
            int topInset = GetCaptureTopInset();
            return new Rectangle(
                0,
                Math.Max(0, topInset - _captureBorderThickness),
                Math.Max(0, ClientSize.Width),
                Math.Max(0, ClientSize.Height - topInset + _captureBorderThickness));
        }

        private void InvalidateCaptureFlash(Rectangle bounds, bool updateImmediately)
        {
            if (!IsHandleCreated || bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            Invalidate(Rectangle.Inflate(bounds, CaptureFlashThickness + 1, CaptureFlashThickness + 1));
            if (updateImmediately)
            {
                Update();
            }
        }

        private Rectangle GetWindowBoundsForCaptureBounds(Rectangle captureBounds)
        {
            int topInset = GetCaptureTopInset();
            return new Rectangle(
                captureBounds.Left - _captureBorderThickness,
                captureBounds.Top - topInset,
                Math.Max(MinimumSize.Width, captureBounds.Width + (_captureBorderThickness * 2)),
                Math.Max(MinimumSize.Height, captureBounds.Height + topInset + _captureBorderThickness));
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == WindowManager.WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)WindowManager.MA_NOACTIVATE;
                return;
            }

            if (!_coordinator.IsLayoutLocked &&
                m.Msg == WindowManager.WM_NCHITTEST &&
                WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                if ((int)m.Result == WindowManager.HTCLIENT)
                {
                    Point clientPoint = PointToClient(Cursor.Position);
                    m.Result = (IntPtr)GetResizeHit(clientPoint);
                }

                return;
            }

            base.WndProc(ref m);
        }

        private int GetResizeHit(Point clientPoint)
        {
            return BorderlessResizeHitTester.GetResizeHit(ClientSize, clientPoint, ResizeGripThickness);
        }
    }

}
