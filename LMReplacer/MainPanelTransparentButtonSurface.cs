using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LMReplacer
{
    // Per-pixel alpha keeps text opaque and the full button rectangle interactive.
    // Color-key transparency would send background clicks to the external app.
    internal sealed class MainPanelTransparentButtonSurface : IDisposable
    {
        private readonly Form _window;
        private readonly Action<Exception> _reportError;
        private readonly Func<IntPtr, uint, bool> _setDisplayAffinity;
        private readonly List<Control> _controls = new List<Control>();
        private readonly Timer _hoverRefreshTimer = new Timer { Interval = 100 };
        private bool _rendering, _queued, _disposed, _failed, _enabled;
        private bool _useSolidBorder, _exclusionFailureLogged;
        public bool Enabled
        {
            get { return _enabled; }
            set
            {
                _enabled = value;
                _failed = false;
                _useSolidBorder = false;
                if (!value) _hoverRefreshTimer.Stop();
            }
        }

        public MainPanelTransparentButtonSurface(Form window, Action<Exception> reportError,
            Func<IntPtr, uint, bool> setDisplayAffinity = null)
        {
            _window = window;
            _reportError = reportError;
            _setDisplayAffinity = setDisplayAffinity ?? SetWindowDisplayAffinity;
            _hoverRefreshTimer.Tick += (s, e) => QueueRefresh();
            Track(window);
        }

        private void Track(Control control)
        {
            _controls.Add(control);
            control.Invalidated += Invalidated;
            control.HandleCreated += Changed;
            control.SizeChanged += Changed;
            control.LocationChanged += Changed;
            control.VisibleChanged += Changed;
            control.ControlAdded += Added;
            foreach (Control child in control.Controls) Track(child);
        }

        private void Added(object sender, ControlEventArgs e) { Track(e.Control); QueueRefresh(); }
        private void Invalidated(object sender, InvalidateEventArgs e) { QueueRefresh(); }
        private void Changed(object sender, EventArgs e)
        {
            // Hiding a layered host does not always send VisibleChanged to nested controls.
            if (!_window.Visible)
            {
                _useSolidBorder = false;
                foreach (var button in _controls.OfType<FixedBorderButton>()) button.ResetMouseState();
            }
            QueueRefresh();
        }

        private void QueueRefresh()
        {
            if (_disposed) return;
            if (!_window.Visible) { _hoverRefreshTimer.Stop(); return; }
            if (_disposed || !Enabled || _failed || _rendering || _queued || !_window.IsHandleCreated) return;
            _queued = true;
            _window.BeginInvoke(new Action(() =>
            {
                _queued = false;
                if (_disposed || !Enabled || _failed || !_window.Visible) return;
                try { Refresh(); }
                catch (Exception ex) { _failed = true; _hoverRefreshTimer.Stop(); _reportError(ex); }
            }));
        }

        public void Refresh()
        {
            if (_disposed || !Enabled || _rendering || !_window.IsHandleCreated || !_window.Visible
                || _window.Width <= 0 || _window.Height <= 0) { _hoverRefreshTimer.Stop(); return; }
            _failed = false;
            _rendering = true;
            try
            {
                var hovered = _controls.OfType<FixedBorderButton>()
                    .Where(button => !button.IsDisposed && button.Visible && button.IsHoverBorderVisible)
                    .ToArray();
                if (hovered.Length == 0) _useSolidBorder = false;
                using (Bitmap black = RenderAgainst(Color.Black))
                using (Bitmap white = RenderAgainst(Color.White))
                using (Bitmap surface = ComposeAlpha(black, white))
                {
                    if (hovered.Length > 0 && !_useSolidBorder)
                        _useSolidBorder = !TryInvertBackdropBorders(surface, hovered);
                    if (_useSolidBorder)
                    {
                        using (Graphics graphics = Graphics.FromImage(surface))
                            foreach (var button in hovered)
                                button.DrawHoverBorder(graphics, GetBorderBounds(button));
                    }
                    Present(surface);
                }
                _hoverRefreshTimer.Enabled = hovered.Length > 0 && !_useSolidBorder;
            }
            catch { _hoverRefreshTimer.Stop(); throw; }
            finally { _rendering = false; }
        }

        private Rectangle GetBorderBounds(FixedBorderButton button)
        {
            return new Rectangle(_window.PointToClient(button.PointToScreen(Point.Empty)), button.ClientSize);
        }

        private bool TryInvertBackdropBorders(Bitmap surface, FixedBorderButton[] hovered)
        {
            // Environment.OSVersion may be compatibility-shimmed by the process manifest.
            var version = new WindowsVersionInfo { Size = Marshal.SizeOf(typeof(WindowsVersionInfo)) };
            if (RtlGetVersion(ref version) != 0)
                throw new InvalidOperationException("투명 반전 테두리에 필요한 Windows 버전을 확인하지 못했습니다.");
            if (version.Major < 10 || (version.Major == 10 && version.Build < 19041))
                throw new PlatformNotSupportedException("투명 버튼의 반전 테두리는 Windows 10 버전 2004 이상이 필요합니다.");
            if (!GetWindowDisplayAffinity(_window.Handle, out uint previousAffinity))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "투명 버튼의 화면 캡처 상태를 읽지 못했습니다.");
            if (!_setDisplayAffinity(_window.Handle, 0x11)) // WDA_EXCLUDEFROMCAPTURE (Windows 10 2004+)
            {
                // Sampling now would invert our own previous frame. Retry on the next hover.
                int error = Marshal.GetLastWin32Error();
                if (!_exclusionFailureLogged)
                {
                    LoggingService.AppendToLog("Main Panel Hover Border",
                        $"SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE) failed (Win32 {error}). Using solid border.");
                    _exclusionFailureLogged = true;
                }
                return false;
            }
            _exclusionFailureLogged = false;
            try
            {
                Marshal.ThrowExceptionForHR(DwmFlush());
                foreach (var button in hovered)
                {
                    Rectangle border = GetBorderBounds(button);
                    InvertBackdropStrip(surface, new Rectangle(border.Left, border.Top, border.Width, 1));
                    InvertBackdropStrip(surface, new Rectangle(border.Left, border.Bottom - 1, border.Width, 1));
                    InvertBackdropStrip(surface, new Rectangle(border.Left, border.Top + 1, 1, border.Height - 2));
                    InvertBackdropStrip(surface, new Rectangle(border.Right - 1, border.Top + 1, 1, border.Height - 2));
                }
            }
            finally
            {
                if (!_setDisplayAffinity(_window.Handle, previousAffinity))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "투명 버튼의 화면 캡처 상태를 복원하지 못했습니다.");
            }
            return true;
        }

        private void InvertBackdropStrip(Bitmap surface, Rectangle strip)
        {
            strip.Intersect(new Rectangle(Point.Empty, surface.Size));
            Rectangle screen = strip;
            screen.Offset(_window.Location);
            screen.Intersect(SystemInformation.VirtualScreen);
            if (screen.Width <= 0 || screen.Height <= 0) return;
            Point target = new Point(screen.Left - _window.Left, screen.Top - _window.Top);
            using (var pixels = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics graphics = Graphics.FromImage(pixels))
                    graphics.CopyFromScreen(screen.Location, Point.Empty, screen.Size, CopyPixelOperation.SourceCopy);
                for (int y = 0; y < pixels.Height; y++)
                for (int x = 0; x < pixels.Width; x++)
                {
                    Color color = pixels.GetPixel(x, y);
                    surface.SetPixel(target.X + x, target.Y + y, Color.FromArgb(255 - color.R, 255 - color.G, 255 - color.B));
                }
            }
        }

        private Bitmap RenderAgainst(Color background)
        {
            var live = _controls.Where(control => !control.IsDisposed).ToArray();
            var colors = live.Select(control => control.BackColor).ToArray();
            var backgrounds = live.Select(control => (control as FixedBorderButton)?.RenderBackgroundOverride).ToArray();
            Bitmap bitmap = new Bitmap(_window.Width, _window.Height, PixelFormat.Format32bppArgb);
            try
            {
                for (int i = 0; i < live.Length; i++)
                {
                    if (live[i] is FixedBorderButton button) button.RenderBackgroundOverride = background;
                    else live[i].BackColor = background;
                }
                _window.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
            finally
            {
                for (int i = 0; i < live.Length; i++)
                {
                    if (live[i] is FixedBorderButton button) button.RenderBackgroundOverride = backgrounds[i];
                    else live[i].BackColor = colors[i];
                }
            }
        }

        private static Bitmap ComposeAlpha(Bitmap black, Bitmap white)
        {
            Rectangle bounds = new Rectangle(Point.Empty, black.Size);
            Bitmap result = new Bitmap(black.Width, black.Height, PixelFormat.Format32bppPArgb);
            try
            {
                BitmapData dark = black.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    BitmapData light = white.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        BitmapData target = result.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                        try
                        {
                            byte[] a = new byte[black.Width * 4], b = new byte[a.Length];
                            for (int y = 0; y < black.Height; y++)
                            {
                                Marshal.Copy(IntPtr.Add(dark.Scan0, y * dark.Stride), a, 0, a.Length);
                                Marshal.Copy(IntPtr.Add(light.Scan0, y * light.Stride), b, 0, b.Length);
                                for (int x = 0; x < a.Length; x += 4)
                                {
                                    // Alpha 1/255 is visually transparent but preserves native hit testing.
                                    int alpha = Math.Max(1, 255 - Math.Min(b[x] - a[x], Math.Min(b[x + 1] - a[x + 1], b[x + 2] - a[x + 2])));
                                    a[x + 3] = (byte)Math.Min(255, alpha);
                                }
                                Marshal.Copy(a, 0, IntPtr.Add(target.Scan0, y * target.Stride), a.Length);
                            }
                        }
                        finally { result.UnlockBits(target); }
                    }
                    finally { white.UnlockBits(light); }
                }
                finally { black.UnlockBits(dark); }
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        private void Present(Bitmap bitmap)
        {
            IntPtr memory = CreateCompatibleDC(IntPtr.Zero);
            if (memory == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            IntPtr image = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                image = bitmap.GetHbitmap(Color.FromArgb(0));
                previous = SelectObject(memory, image);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
                Point origin = Point.Empty, location = _window.Location;
                Size size = bitmap.Size;
                var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 };
                if (!UpdateLayeredWindow(_window.Handle, IntPtr.Zero, ref location, ref size, memory, ref origin, 0, ref blend, 2))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "투명 버튼을 표시하지 못했습니다.");
            }
            finally
            {
                if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(memory, previous);
                if (image != IntPtr.Zero) DeleteObject(image);
                DeleteDC(memory);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _hoverRefreshTimer.Dispose();
            foreach (Control control in _controls)
            {
                control.Invalidated -= Invalidated;
                control.HandleCreated -= Changed;
                control.SizeChanged -= Changed;
                control.LocationChanged -= Changed;
                control.VisibleChanged -= Changed;
                control.ControlAdded -= Added;
            }
            _controls.Clear();
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowsVersionInfo
        {
            public int Size, Major, Minor, Build, Platform;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string ServicePack;
        }
        [DllImport("ntdll.dll", CharSet = CharSet.Unicode)] private static extern int RtlGetVersion(ref WindowsVersionInfo version);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("dwmapi.dll")] private static extern int DwmFlush();
        [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point location, ref Size size,
            IntPtr source, ref Point origin, int key, ref BlendFunction blend, int flags);
    }
}
