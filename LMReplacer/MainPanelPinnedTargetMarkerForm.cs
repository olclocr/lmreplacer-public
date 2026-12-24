using System;
using System.Drawing;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class MainPanelPinnedTargetMarkerForm : Form
    {
        private const int MarkerSize = 24;

        public MainPanelPinnedTargetMarkerForm()
        {
            InitializeUi();
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Magenta;
            ClientSize = new Size(MarkerSize, MarkerSize);
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Pinned Target Marker";
            TopMost = true;
            TransparencyKey = Color.Magenta;

        }

        public void SetPinPointOnScreen(Point pinPointOnScreen)
        {
            Location = new Point(
                pinPointOnScreen.X - (Width / 2),
                pinPointOnScreen.Y - (Height / 2));
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams createParams = base.CreateParams;
                createParams.ExStyle |=
                    WindowManager.WS_EX_TOOLWINDOW |
                    WindowManager.WS_EX_NOACTIVATE |
                    WindowManager.WS_EX_TRANSPARENT;
                return createParams;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            // Integer coordinates and no antialiasing keep the outline exactly one physical pixel.
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            using (var pen = new Pen(Color.DeepPink, 1f))
            {
                e.Graphics.DrawLines(pen, new[]
                {
                    new Point(9, 3), new Point(17, 3), new Point(15, 5), new Point(15, 9),
                    new Point(18, 12), new Point(6, 12), new Point(9, 9), new Point(9, 5), new Point(9, 3)
                });
                e.Graphics.DrawLine(pen, 12, 12, 12, 21);
            }
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == WindowManager.WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)WindowManager.MA_NOACTIVATE;
                return;
            }

            base.WndProc(ref m);
        }
    }
}
