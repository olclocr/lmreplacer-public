using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LMReplacer
{
    internal class FixedBorderButton : Button
    {
        private bool _isMousePressed;
        private bool _isMouseOver;

        private Point? _mouseReleasePoint;

        // Set only by the main panel; keyboard/programmatic clicks never forward input.
        internal Action<Point> BeforeLeftMouseClick { get; set; }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg != 0x0202) { base.WndProc(ref m); return; } // WM_LBUTTONUP
            long point = m.LParam.ToInt64();
            _mouseReleasePoint = new Point((short)(point & 0xffff), (short)((point >> 16) & 0xffff));
            try { base.WndProc(ref m); }
            finally { _mouseReleasePoint = null; }
        }

        protected override void OnClick(EventArgs e)
        {
            if (_mouseReleasePoint.HasValue) BeforeLeftMouseClick?.Invoke(_mouseReleasePoint.Value);
            base.OnClick(e);
        }

        public FixedBorderButton()
        {
            TextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        public TextFormatFlags TextFlags { get; set; }
        public Color? PressedBackColor { get; set; }
        public Size ImageDrawSize { get; set; }
        public bool ShowHoverBorder { get; set; }

        // Alpha rendering substitutes the fill without changing the logical button color.
        internal Color? RenderBackgroundOverride { get; set; }
        internal bool IsHoverBorderVisible => ShowHoverBorder && Enabled && _isMouseOver
            && ClientSize.Width > 1 && ClientSize.Height > 1;

        protected override bool ShowFocusCues
        {
            get { return false; }
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            base.OnMouseDown(mevent);
            if (mevent.Button == MouseButtons.Left)
            {
                _isMousePressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            base.OnMouseUp(mevent);
            if (_isMousePressed)
            {
                _isMousePressed = false;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isMouseOver = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            ResetMouseState();
        }

        internal void ResetMouseState()
        {
            if (!_isMouseOver && !_isMousePressed) return;
            _isMouseOver = false;
            _isMousePressed = false;
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled) ResetMouseState();
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) ResetMouseState();
            Invalidate();
        }

        protected Color GetPaintBackColor()
        {
            if (RenderBackgroundOverride.HasValue) return RenderBackgroundOverride.Value;
            if (Enabled && _isMousePressed)
            {
                return PressedBackColor ?? LightenColor(BackColor, 8);
            }

            return BackColor;
        }

        protected virtual void DrawTextContent(PaintEventArgs e, Rectangle textBounds, Color textColor)
        {
            TextRenderer.DrawText(
                e.Graphics,
                Text ?? string.Empty,
                Font,
                textBounds,
                textColor,
                TextFlags);
        }

        protected virtual void DrawImageContent(PaintEventArgs e, Rectangle imageBounds)
        {
            Image image = Image;
            if (image == null || imageBounds.Width <= 0 || imageBounds.Height <= 0)
            {
                return;
            }

            Size targetSize = ImageDrawSize.IsEmpty ? image.Size : ImageDrawSize;
            int maxWidth = Math.Max(1, Math.Min(targetSize.Width, imageBounds.Width));
            int maxHeight = Math.Max(1, Math.Min(targetSize.Height, imageBounds.Height));
            float scale = Math.Min(maxWidth / (float)image.Width, maxHeight / (float)image.Height);
            int drawWidth = Math.Max(1, (int)Math.Round(image.Width * scale));
            int drawHeight = Math.Max(1, (int)Math.Round(image.Height * scale));
            Rectangle drawBounds = new Rectangle(
                imageBounds.Left + ((imageBounds.Width - drawWidth) / 2),
                imageBounds.Top + ((imageBounds.Height - drawHeight) / 2),
                drawWidth,
                drawHeight);

            InterpolationMode previousInterpolationMode = e.Graphics.InterpolationMode;
            PixelOffsetMode previousPixelOffsetMode = e.Graphics.PixelOffsetMode;
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            e.Graphics.DrawImage(image, drawBounds);
            e.Graphics.InterpolationMode = previousInterpolationMode;
            e.Graphics.PixelOffsetMode = previousPixelOffsetMode;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color fillColor = GetPaintBackColor();
            using (SolidBrush backgroundBrush = new SolidBrush(fillColor))
            {
                e.Graphics.FillRectangle(backgroundBrush, ClientRectangle);
            }

            Rectangle textBounds = new Rectangle(
                Padding.Left,
                Padding.Top,
                Math.Max(0, ClientSize.Width - Padding.Horizontal),
                Math.Max(0, ClientSize.Height - Padding.Vertical));
            if (Image != null)
            {
                DrawImageContent(e, textBounds);
            }
            else
            {
                Color textColor = Enabled ? ForeColor : SystemColors.GrayText;
                DrawTextContent(e, textBounds, textColor);
            }

            // The layered surface draws its own border after alpha composition.
            if (IsHoverBorderVisible && !RenderBackgroundOverride.HasValue)
                DrawHoverBorder(e.Graphics, ClientRectangle);
        }

        internal void DrawHoverBorder(Graphics graphics, Rectangle bounds)
        {
            using (var borderPen = new Pen(GetHoverBorderColor(BackColor)))
                graphics.DrawRectangle(borderPen, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
        }

        private static Color GetHoverBorderColor(Color background)
        {
            // Shift HSV value by 50 percentage points, wrapping at 100%.
            // Scaling RGB preserves hue/saturation and cannot leave middle gray unchanged.
            int value = Math.Max(background.R, Math.Max(background.G, background.B));
            if (value == 0) return Color.FromArgb(128, 128, 128);
            double shiftedValue = value < 128 ? value + 127.5 : value - 127.5;
            return Color.FromArgb(
                (int)Math.Round(background.R * shiftedValue / value, MidpointRounding.AwayFromZero),
                (int)Math.Round(background.G * shiftedValue / value, MidpointRounding.AwayFromZero),
                (int)Math.Round(background.B * shiftedValue / value, MidpointRounding.AwayFromZero));
        }

        private static Color LightenColor(Color color, int amount)
        {
            int red = Math.Min(255, color.R + amount);
            int green = Math.Min(255, color.G + amount);
            int blue = Math.Min(255, color.B + amount);
            return Color.FromArgb(color.A, red, green, blue);
        }
    }
}
