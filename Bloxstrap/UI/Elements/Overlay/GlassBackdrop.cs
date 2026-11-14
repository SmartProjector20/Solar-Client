using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Bloxstrap.UI.Elements.Overlay
{
    /// <summary>
    /// A window that does nothing but have Windows blur whatever is behind it ("acrylic"), placed under one of the
    /// overlay's glass surfaces.
    /// </summary>
    /// <remarks>
    /// Windows can only blur behind a whole window. The overlay covers the whole game, so blurring behind it would blur
    /// all of the game; instead, each glass surface gets one of these, sized to it and kept just below the overlay.
    ///
    /// This goes through <c>SetWindowCompositionAttribute</c>, which Windows doesn't document but has kept working
    /// since Windows 10 1803. When Windows won't blur (transparency effects turned off, energy saver, some drivers),
    /// it draws the tint solid instead, so the glass comes out opaque rather than broken.
    ///
    /// Windows ignores a window region for this effect, so the blur can't be cut to the surface's rounded corners.
    /// Instead it's rounded as far as Windows 11 rounds windows, and pulled in from the surface's edges just enough
    /// for its corners to stay hidden under the surface's own.
    /// </remarks>
    internal sealed class GlassBackdrop : IDisposable
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_HIDEWINDOW = 0x0080;

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWCP_ROUND = 2;
        private const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

        // the radius Windows 11 rounds windows to, at 100%
        private const double SystemCornerRadius = 8;

        private const int WCA_ACCENT_POLICY = 19;
        private const int ACCENT_DISABLED = 0;
        private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;

            /// <summary>
            /// The tint laid over the blur, as 0xAABBGGRR
            /// </summary>
            public uint GradientColor;

            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hWnd, ref WindowCompositionAttributeData data);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr hWnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

        private readonly Window _window;
        private readonly IntPtr _hWnd;

        private Int32Rect _bounds;
        private bool _isVisible;

        /// <summary>
        /// Whether Windows rounds the window's corners, which it does from Windows 11
        /// </summary>
        private readonly bool _isRounded;

        public IntPtr Handle => _hWnd;

        public bool IsVisible => _isVisible;

        public Int32Rect Bounds => _bounds;

        public GlassBackdrop(Color tint)
        {
            _window = new Window
            {
                Title = "Solar Overlay Glass",
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                // not quite transparent: a window with nothing at all in it may not be composited, and then there's no blur
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Focusable = false,
                Topmost = true,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
                Width = 1,
                Height = 1
            };

            _hWnd = new WindowInteropHelper(_window).EnsureHandle();

            // never in the way: not in alt+tab, never focused, and clicks go straight through
            SetWindowLong(_hWnd, GWL_EXSTYLE, GetWindowLong(_hWnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);

            int corner = DWMWCP_ROUND;
            _isRounded = DwmSetWindowAttribute(_hWnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int)) == 0;

            // no outline of its own: it would show through the glass
            int border = DWMWA_COLOR_NONE;
            DwmSetWindowAttribute(_hWnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));

            SetTint(tint);

            // a layered window has nothing to show until WPF has drawn it once, so it's shown off screen and then hidden
            _window.Show();
            SetWindowPos(_hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW);
        }

        /// <summary>
        /// Sets the colour laid over the blur
        /// </summary>
        /// <returns>Whether Windows accepted it</returns>
        public bool SetTint(Color tint) => SetAccent(ACCENT_ENABLE_ACRYLICBLURBEHIND, tint);

        private bool SetAccent(int state, Color tint)
        {
            var policy = new AccentPolicy
            {
                AccentState = state,
                GradientColor = (uint)(tint.A << 24 | tint.B << 16 | tint.G << 8 | tint.R)
            };

            int size = Marshal.SizeOf(policy);
            IntPtr pointer = Marshal.AllocHGlobal(size);

            try
            {
                Marshal.StructureToPtr(policy, pointer, false);

                var data = new WindowCompositionAttributeData
                {
                    Attribute = WCA_ACCENT_POLICY,
                    Data = pointer,
                    SizeOfData = size
                };

                return SetWindowCompositionAttribute(_hWnd, ref data) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        /// <summary>
        /// Puts the blur under a surface and shows it
        /// </summary>
        /// <param name="bounds">Where the surface is on screen, in pixels</param>
        /// <param name="cornerRadius">The surface's corner radius, in pixels</param>
        /// <param name="dpiScale">The display's scale, which Windows' own corner radius goes by</param>
        /// <param name="insertAfter">The window to go just below, which is the overlay</param>
        public void Place(Int32Rect bounds, double cornerRadius, double dpiScale, IntPtr insertAfter)
        {
            // A corner of radius r, pulled in by d, stays inside a corner of radius R when d >= (R - r)(1 - 1/sqrt 2).
            // Plus a pixel, for rounding.
            double systemRadius = _isRounded ? SystemCornerRadius * dpiScale : 0;
            int inset = (int)Math.Ceiling(Math.Max(cornerRadius - systemRadius, 0) * (1 - 1 / Math.Sqrt(2))) + 1;

            int width = Math.Max(bounds.Width - inset * 2, 1);
            int height = Math.Max(bounds.Height - inset * 2, 1);

            // done every time, as the overlay can have been brought back to the top since
            SetWindowPos(_hWnd, insertAfter, bounds.X + inset, bounds.Y + inset, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);

            _bounds = bounds;
            _isVisible = true;
        }

        public void Hide()
        {
            if (!_isVisible)
                return;

            SetWindowPos(_hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW);
            _isVisible = false;
        }

        public void Dispose()
        {
            SetAccent(ACCENT_DISABLED, default);
            _window.Close();
        }
    }
}
