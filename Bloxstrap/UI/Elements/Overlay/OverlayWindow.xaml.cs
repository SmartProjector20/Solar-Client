using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

using Bloxstrap.Integrations;
using Bloxstrap.UI.ViewModels.Overlay;

using Size = System.Windows.Size;

namespace Bloxstrap.UI.Elements.Overlay
{
    /// <summary>
    /// The Solar overlay: a topmost window that covers the Roblox window and follows it around.
    /// </summary>
    /// <remarks>
    /// While playing it only shows the HUD widgets and any pinned windows; it's click-through and can never take focus.
    /// Shift+Tab opens the menu: a dock along the bottom, and the floating windows it opens, all of which take mouse and
    /// keyboard input. From the HUD Mods window, the HUD layout can be edited by dragging the widgets around.
    ///
    /// Nothing here touches the Roblox process. The overlay is an ordinary window placed on top of it.
    /// </remarks>
    public partial class OverlayWindow
    {
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const int WM_HOTKEY = 0x0312;
        private const int HotkeyId = 1;

        // how far the dock sits from the bottom of the screen, and the corner radii of the glass, in menu units
        private const double DockMargin = 16;
        private const double PanelCornerRadius = 16;
        private const double DockCornerRadius = 22;

        // room around a window for its shadow, which a clip mustn't cut off
        private const double ShadowRoom = 64;

        // the tint Windows lays over its blur; the overlay's own glass fill does the rest
        private static readonly System.Windows.Media.Color AcrylicTint = System.Windows.Media.Color.FromArgb(0x30, 0x14, 0x14, 0x18);

        private readonly OverlayViewModel _viewModel;

        private readonly int _robloxProcessId;
        private HWND _robloxWindow;
        private HWND _hWnd;

        // following the game window does not need to be instant, but keystrokes should feel like it
        private readonly DispatcherTimer _trackTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly DispatcherTimer _inputTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };

        // the blur follows the glass around as it's dragged, so it's kept up to date every frame or so
        private readonly DispatcherTimer _glassTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly Dictionary<FrameworkElement, GlassBackdrop> _backdrops = new();
        private int _glassTicks;
        private bool _isOcclusionPending;

        private Rectangle _bounds;
        private bool _isShown;
        private bool _isHotkeyRegistered;
        private bool _hotkeyFailureLogged;
        private bool _isCountingClicks;

        // the widget being dragged, and where inside it the mouse grabbed it
        private FrameworkElement? _draggedWidget;
        private System.Windows.Point _dragOffset;

        public OverlayWindow(long robloxWindowHandle, int robloxProcessId, ActivityWatcher? activityWatcher)
        {
            _robloxWindow = (HWND)(IntPtr)robloxWindowHandle;
            _robloxProcessId = robloxProcessId;

            _viewModel = new OverlayViewModel(activityWatcher);
            _viewModel.CloseMenuRequested += CloseMenu;
            _viewModel.LayoutChanged += (_, _) => LayoutWidgets();
            _viewModel.PanelOpened += (_, panel) => PlacePanel(panel);
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            _viewModel.BrowserPanel.PropertyChanged += BrowserPanel_PropertyChanged;
            _viewModel.Dock.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(OverlayDockViewModel.IsFree) or nameof(OverlayDockViewModel.Width) or nameof(OverlayDockViewModel.Height))
                    PlaceDock();

                RequestOcclusionUpdate();
            };

            foreach (OverlayPanelViewModel panel in _viewModel.Panels)
                panel.PropertyChanged += (_, _) => RequestOcclusionUpdate();

            DataContext = _viewModel;

            InitializeComponent();

            Resources["SolarGlassFill"] = _viewModel.GlassFill;

            _trackTimer.Tick += (_, _) => Track();
            _inputTimer.Tick += (_, _) => PollInput();
            _glassTimer.Tick += (_, _) => UpdateGlass();
        }

        /// <summary>
        /// Starts following the Roblox window. The overlay shows itself whenever Roblox is in the foreground.
        /// </summary>
        public void Start()
        {
            const string LOG_IDENT = "OverlayWindow::Start";

            // the window is only shown once it's known where it belongs, so the handle has to be made by hand
            var interop = new WindowInteropHelper(this);
            _hWnd = (HWND)interop.EnsureHandle();

            HwndSource.FromHwnd(_hWnd).AddHook(WndProc);

            // tool windows are left out of alt+tab
            SetExtendedStyle(WS_EX_TOOLWINDOW, true);
            SetClickThrough(true);

            _trackTimer.Start();

            App.Logger.WriteLine(LOG_IDENT, $"Overlay attached to window {(IntPtr)_robloxWindow}");
        }

        #region Following the Roblox window
        private void Track()
        {
            if (!PInvoke.IsWindow(_robloxWindow) && !FindRobloxWindow())
            {
                SetActive(false);
                return;
            }

            HWND foreground = PInvoke.GetForegroundWindow();
            bool active = (foreground == _robloxWindow || foreground == _hWnd) && !PInvoke.IsIconic(_robloxWindow);

            SetActive(active);

            if (!active)
                return;

            PInvoke.GetClientRect(_robloxWindow, out RECT client);

            var origin = new System.Drawing.Point(0, 0);
            PInvoke.ClientToScreen(_robloxWindow, ref origin);

            var bounds = new Rectangle(origin.X, origin.Y, client.right - client.left, client.bottom - client.top);

            if (bounds != _bounds && bounds.Width > 0 && bounds.Height > 0)
            {
                _bounds = bounds;

                PInvoke.SetWindowPos(_hWnd, default, bounds.X, bounds.Y, bounds.Width, bounds.Height, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
            }
        }

        /// <summary>
        /// Roblox can recreate its window, in which case the handle the overlay was given goes stale
        /// </summary>
        private bool FindRobloxWindow()
        {
            try
            {
                using var process = Process.GetProcessById(_robloxProcessId);

                if (process.MainWindowHandle == IntPtr.Zero)
                    return false;

                _robloxWindow = (HWND)process.MainWindowHandle;

                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // the process is gone
                return false;
            }
        }

        /// <summary>
        /// The overlay is only around while Roblox (or the overlay's own menu) is what the user is looking at
        /// </summary>
        private void SetActive(bool active)
        {
            SetHotkeyRegistered(active);

            if (active == _isShown)
                return;

            _isShown = active;

            if (active)
            {
                Show();

                _inputTimer.Start();
            }
            else
            {
                // the user went elsewhere, so the menu must not be waiting for them on top of the game when they return
                CloseMenu(false);

                _inputTimer.Stop();

                Hide();
            }

            UpdateClickCounting();
            UpdateGlassTimer();
        }
        #endregion

        #region Menu
        /// <summary>
        /// Shift+Tab is only claimed while Roblox is in the foreground, as a registered hotkey is taken away from every other program
        /// </summary>
        private void SetHotkeyRegistered(bool registered)
        {
            const string LOG_IDENT = "OverlayWindow::SetHotkeyRegistered";

            if (registered == _isHotkeyRegistered)
                return;

            if (!registered)
            {
                PInvoke.UnregisterHotKey(_hWnd, HotkeyId);
                _isHotkeyRegistered = false;
                return;
            }

            _isHotkeyRegistered = PInvoke.RegisterHotKey(_hWnd, HotkeyId, HOT_KEY_MODIFIERS.MOD_SHIFT | HOT_KEY_MODIFIERS.MOD_NOREPEAT, (uint)VIRTUAL_KEY.VK_TAB);

            if (!_isHotkeyRegistered && !_hotkeyFailureLogged)
            {
                // most likely another program has already claimed it
                App.Logger.WriteLine(LOG_IDENT, "Failed to register Shift+Tab, the menu cannot be opened");
                _hotkeyFailureLogged = true;
            }
        }

        private IntPtr WndProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                if (_viewModel.Mode == OverlayMode.Hud)
                    _viewModel.Mode = OverlayMode.Menu;
                else
                    CloseMenu(true);

                handled = true;
            }
            else if (msg == ClickCounter.WM_INPUT)
            {
                // not handled, so that Windows gets to clean up after it
                if (ClickCounter.ReadButtonDown(lParam) is bool left)
                    _viewModel.RegisterClick(left);
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Goes back to just the HUD, from either the menu or the layout editor
        /// </summary>
        private void CloseMenu(bool returnToGame)
        {
            if (_viewModel.Mode == OverlayMode.Hud)
                return;

            _viewModel.Mode = OverlayMode.Hud;

            if (returnToGame && PInvoke.IsWindow(_robloxWindow))
                PInvoke.SetForegroundWindow(_robloxWindow);
        }

        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(OverlayViewModel.Mode):
                    OnModeChanged();
                    break;

                case nameof(OverlayViewModel.GlassFill):
                    Resources["SolarGlassFill"] = _viewModel.GlassFill;
                    break;

                case nameof(OverlayViewModel.IsAcrylic):
                    UpdateGlassTimer();
                    break;

                case nameof(OverlayViewModel.NeedsClickCounting):
                    UpdateClickCounting();
                    break;
            }
        }

        private void OnModeChanged()
        {
            StopDragging();
            RequestOcclusionUpdate();

            bool wasClickThrough = (PInvoke.GetWindowLong(_hWnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & WS_EX_TRANSPARENT) != 0;

            SetClickThrough(!_viewModel.IsInteractive);

            // only when coming from the HUD, as the window already has focus when going between the menu and the editor
            if (wasClickThrough && _viewModel.IsInteractive)
                Activate();

            UpdateGlassTimer();
        }

        /// <summary>
        /// When click-through, mouse input falls through to the game and the window can never take focus away from it
        /// </summary>
        private void SetClickThrough(bool clickThrough) => SetExtendedStyle(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE, clickThrough);

        private void SetExtendedStyle(int style, bool enabled)
        {
            int exStyle = PInvoke.GetWindowLong(_hWnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

            if (enabled)
                exStyle |= style;
            else
                exStyle &= ~style;

            PInvoke.SetWindowLong(_hWnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, exStyle);
        }

        /// <summary>
        /// Esc leaves the layout editor, and otherwise goes back to the game
        /// </summary>
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || e.Handled)
                return;

            if (_viewModel.IsEditing)
                _viewModel.Mode = OverlayMode.Menu;
            else
                CloseMenu(true);

            e.Handled = true;
        }
        #endregion

        #region Floating windows and the dock
        private void Panel_Pressed(object? sender, EventArgs e)
        {
            if ((sender as OverlayPanel)?.Frame is OverlayPanelViewModel panel)
                _viewModel.BringToFront(panel);
        }

        /// <summary>
        /// A window opened for the first time is centred, each one a little further along so they don't stack exactly
        /// </summary>
        private void PlacePanel(OverlayPanelViewModel panel)
        {
            Size bounds = new(PanelCanvas.ActualWidth, PanelCanvas.ActualHeight);

            // until the overlay is over the game, it's at a made-up size that windows mustn't be fitted to.
            // They're placed once it's there, as its size changes then.
            if (_bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                return;

            if (!panel.IsPlaced)
            {
                double offset = (_viewModel.Panels.ToList().IndexOf(panel) - 2) * 28;

                panel.X = Math.Round((bounds.Width - panel.Width) / 2 + offset);
                panel.Y = Math.Round((bounds.Height - panel.Height - OverlayDockViewModel.DefaultHeight) / 2 + offset);
            }

            OverlayPanel.KeepWithin(panel, bounds);
        }

        /// <summary>
        /// Unless it has been freed, the dock sits along the bottom of the screen, in the middle
        /// </summary>
        private void PlaceDock()
        {
            Size bounds = new(PanelCanvas.ActualWidth, PanelCanvas.ActualHeight);

            if (_bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                return;

            OverlayDockViewModel dock = _viewModel.Dock;

            if (dock.IsFree)
            {
                OverlayPanel.KeepWithin(dock, bounds);
                return;
            }

            dock.X = Math.Round(Math.Max((bounds.Width - dock.Width) / 2, 0));
            dock.Y = Math.Round(Math.Max(bounds.Height - dock.Height - DockMargin, 0));
        }

        // the game was resized, or the menu was scaled
        private void PanelCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            foreach (OverlayPanelViewModel panel in _viewModel.Panels)
                PlacePanel(panel);

            PlaceDock();
            RequestOcclusionUpdate();
        }

        private void RequestOcclusionUpdate()
        {
            // a drag changes a window's position and size many times over, so this is done once per frame at most
            if (_isOcclusionPending)
                return;

            _isOcclusionPending = true;

            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                _isOcclusionPending = false;
                UpdateOcclusion();
            }));
        }

        /// <summary>
        /// Leaves out of each window the parts that windows in front of it cover.
        /// </summary>
        /// <remarks>
        /// All the windows are drawn in the one overlay window, so unlike separate windows, one in front doesn't hide
        /// the ones behind it: through its glass, they'd show. With them clipped away, what shows through is the game.
        /// </remarks>
        private void UpdateOcclusion()
        {
            var panels = PanelCanvas.Children.OfType<OverlayPanel>().Where(x => x.IsVisible && x.Frame is not null).ToList();

            foreach (OverlayPanel panel in panels)
            {
                IOverlayFrame frame = panel.Frame!;
                int zIndex = Panel.GetZIndex(panel);

                // the window itself and the room around it for its shadow, in its own coordinates
                var whole = new Rect(-ShadowRoom, -ShadowRoom, frame.Width + ShadowRoom * 2, frame.Height + ShadowRoom * 2);

                Geometry? covered = null;

                foreach (OverlayPanel other in panels)
                {
                    if (other == panel || Panel.GetZIndex(other) <= zIndex)
                        continue;

                    IOverlayFrame front = other.Frame!;
                    var area = new Rect(front.X - frame.X, front.Y - frame.Y, front.Width, front.Height);

                    if (!area.IntersectsWith(whole))
                        continue;

                    double radius = other == DockWindow ? DockCornerRadius : PanelCornerRadius;
                    var shape = new RectangleGeometry(area, radius, radius);

                    covered = covered is null ? shape : Geometry.Combine(covered, shape, GeometryCombineMode.Union, null);
                }

                if (covered is null)
                {
                    panel.Clip = null;
                    continue;
                }

                Geometry clip = Geometry.Combine(new RectangleGeometry(whole), covered, GeometryCombineMode.Exclude, null);
                clip.Freeze();

                panel.Clip = clip;
            }
        }

        private void BrowserPanel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // nothing is started until someone wants to look at it
            if (e.PropertyName == nameof(OverlayPanelViewModel.IsShown) && _viewModel.BrowserPanel.IsShown)
                Browser.EnsureStarted();
        }
        #endregion

        #region Acrylic
        private void UpdateGlassTimer()
        {
            bool wanted = _isShown && _viewModel.IsAcrylic && _viewModel.IsMenuOpen;

            if (wanted)
            {
                UpdateGlass();
                _glassTimer.Start();
                return;
            }

            _glassTimer.Stop();

            foreach (GlassBackdrop backdrop in _backdrops.Values)
                backdrop.Hide();
        }

        /// <summary>
        /// Puts a blur under every glass surface on screen, and takes it away from those that aren't
        /// </summary>
        private void UpdateGlass()
        {
            var surfaces = new List<(FrameworkElement Element, double CornerRadius)> { (DockWindow, DockCornerRadius) };

            foreach (OverlayPanel panel in PanelCanvas.Children.OfType<OverlayPanel>().Where(x => x != DockWindow))
                surfaces.Add((panel, PanelCornerRadius));

            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            _glassTicks++;

            foreach ((FrameworkElement element, double cornerRadius) in surfaces)
            {
                _backdrops.TryGetValue(element, out GlassBackdrop? backdrop);

                if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
                {
                    backdrop?.Hide();
                    continue;
                }

                // on screen, in pixels, which takes in the menu's scale as well as the display's
                System.Windows.Point topLeft = element.PointToScreen(new System.Windows.Point(0, 0));
                System.Windows.Point bottomRight = element.PointToScreen(new System.Windows.Point(element.ActualWidth, element.ActualHeight));

                var bounds = new Int32Rect(
                    (int)Math.Round(topLeft.X),
                    (int)Math.Round(topLeft.Y),
                    (int)Math.Round(bottomRight.X - topLeft.X),
                    (int)Math.Round(bottomRight.Y - topLeft.Y));

                double radius = cornerRadius * _viewModel.UiScale * dpi.DpiScaleX;

                if (backdrop is null)
                {
                    backdrop = new GlassBackdrop(AcrylicTint);
                    _backdrops[element] = backdrop;
                }

                // nothing to do unless it has moved; it's put back under the overlay every half a second regardless,
                // in case something has come between the two since
                if (!backdrop.IsVisible || !backdrop.Bounds.Equals(bounds) || _glassTicks % 30 == 0)
                    backdrop.Place(bounds, radius, dpi.DpiScaleX, _hWnd);
            }
        }
        #endregion

        #region HUD
        private void PollInput()
        {
            _viewModel.KeyW = IsDown(VIRTUAL_KEY.VK_W);
            _viewModel.KeyA = IsDown(VIRTUAL_KEY.VK_A);
            _viewModel.KeyS = IsDown(VIRTUAL_KEY.VK_S);
            _viewModel.KeyD = IsDown(VIRTUAL_KEY.VK_D);
            _viewModel.KeySpace = IsDown(VIRTUAL_KEY.VK_SPACE);
            _viewModel.MouseLeft = IsDown(VIRTUAL_KEY.VK_LBUTTON);
            _viewModel.MouseRight = IsDown(VIRTUAL_KEY.VK_RBUTTON);

            if (_isCountingClicks)
                _viewModel.UpdateCps();
        }

        private static bool IsDown(VIRTUAL_KEY key) => (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0;

        /// <summary>
        /// Clicks are counted from the mouse's raw input, which arrives even while the game has focus. Polling the
        /// buttons, as is done for showing them held, would miss quick clicks.
        /// </summary>
        private void UpdateClickCounting()
        {
            bool wanted = _isShown && _viewModel.NeedsClickCounting;

            if (wanted == _isCountingClicks)
                return;

            _isCountingClicks = wanted && ClickCounter.Register(_hWnd);

            if (!wanted)
                ClickCounter.Unregister();
        }

        private SolarHudWidget GetWidgetSettings(FrameworkElement widget)
        {
            SolarOverlayProfile profile = _viewModel.Profile;

            if (widget == KeystrokesWidget)
                return profile.Keystrokes;

            return widget == PingWidget ? profile.Ping : profile.ServerInfo;
        }

        /// <summary>
        /// Puts every widget where the profile in use says it goes
        /// </summary>
        private void LayoutWidgets()
        {
            // called while the view model is being made, before there are any widgets
            if (HudCanvas is null)
                return;

            PlaceWidget(KeystrokesWidget);
            PlaceWidget(PingWidget);
            PlaceWidget(ServerInfoWidget);
        }

        private void PlaceWidget(FrameworkElement widget)
        {
            // its position is in the mouse's hands for now
            if (widget == _draggedWidget)
                return;

            SolarHudWidget settings = GetWidgetSettings(widget);

            double maxLeft = Math.Max(HudCanvas.ActualWidth - widget.ActualWidth, 0);
            double maxTop = Math.Max(HudCanvas.ActualHeight - widget.ActualHeight, 0);

            double left = settings.AnchorRight ? maxLeft - settings.X : settings.X;
            double top = settings.AnchorBottom ? maxTop - settings.Y : settings.Y;

            // a widget placed with a bigger game window must not end up outside of a smaller one
            Canvas.SetLeft(widget, Math.Clamp(left, 0, maxLeft));
            Canvas.SetTop(widget, Math.Clamp(top, 0, maxTop));
        }

        private void HudCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutWidgets();

        // a widget anchored to the right or bottom has to move when its contents grow or shrink
        private void Widget_SizeChanged(object sender, SizeChangedEventArgs e) => PlaceWidget((FrameworkElement)sender);

        private void Widget_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_viewModel.IsEditing)
                return;

            var widget = (FrameworkElement)sender;

            _draggedWidget = widget;
            _dragOffset = e.GetPosition(widget);

            widget.CaptureMouse();
            e.Handled = true;
        }

        private void Widget_MouseMove(object sender, MouseEventArgs e)
        {
            if (sender != _draggedWidget)
                return;

            System.Windows.Point position = e.GetPosition(HudCanvas);

            Canvas.SetLeft(_draggedWidget, Math.Clamp(position.X - _dragOffset.X, 0, Math.Max(HudCanvas.ActualWidth - _draggedWidget.ActualWidth, 0)));
            Canvas.SetTop(_draggedWidget, Math.Clamp(position.Y - _dragOffset.Y, 0, Math.Max(HudCanvas.ActualHeight - _draggedWidget.ActualHeight, 0)));
        }

        private void Widget_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender != _draggedWidget)
                return;

            StopDragging();
            e.Handled = true;
        }

        /// <summary>
        /// Drops the widget being dragged, if any, and remembers where it was put
        /// </summary>
        private void StopDragging()
        {
            if (_draggedWidget is null)
                return;

            FrameworkElement widget = _draggedWidget;
            _draggedWidget = null;

            widget.ReleaseMouseCapture();

            SolarHudWidget settings = GetWidgetSettings(widget);

            double left = Canvas.GetLeft(widget);
            double top = Canvas.GetTop(widget);

            // tie it to whichever edges it ended up nearest to
            settings.AnchorRight = left + widget.ActualWidth / 2 > HudCanvas.ActualWidth / 2;
            settings.AnchorBottom = top + widget.ActualHeight / 2 > HudCanvas.ActualHeight / 2;

            settings.X = Math.Round(settings.AnchorRight ? HudCanvas.ActualWidth - widget.ActualWidth - left : left);
            settings.Y = Math.Round(settings.AnchorBottom ? HudCanvas.ActualHeight - widget.ActualHeight - top : top);

            _viewModel.Save();
        }
        #endregion

        protected override void OnClosed(EventArgs e)
        {
            _trackTimer.Stop();
            _inputTimer.Stop();
            _glassTimer.Stop();

            SetHotkeyRegistered(false);

            if (_isCountingClicks)
                ClickCounter.Unregister();

            foreach (GlassBackdrop backdrop in _backdrops.Values)
                backdrop.Dispose();

            Browser.Dispose();
            _viewModel.Dispose();

            base.OnClosed(e);
        }

        /// <summary>
        /// Raw input from the mouse, which is how clicks are counted
        /// </summary>
        private static class ClickCounter
        {
            public const int WM_INPUT = 0x00FF;

            private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
            private const ushort HID_USAGE_GENERIC_MOUSE = 0x02;

            private const uint RIDEV_REMOVE = 0x00000001;
            private const uint RIDEV_INPUTSINK = 0x00000100;
            private const uint RID_INPUT = 0x10000003;
            private const uint RIM_TYPEMOUSE = 0;

            private const ushort RI_MOUSE_LEFT_BUTTON_DOWN = 0x0001;
            private const ushort RI_MOUSE_RIGHT_BUTTON_DOWN = 0x0004;

            // RAWINPUTHEADER is two DWORDs and two handles, and a RAWMOUSE is under 32 bytes
            private static readonly int HeaderSize = 8 + 2 * IntPtr.Size;
            private static readonly IntPtr Buffer = Marshal.AllocHGlobal(64);

            [StructLayout(LayoutKind.Sequential)]
            private struct RAWINPUTDEVICE
            {
                public ushort UsagePage;
                public ushort Usage;
                public uint Flags;
                public IntPtr Target;
            }

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

            [DllImport("user32.dll")]
            private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

            /// <summary>
            /// Has the mouse's input sent to a window, including while another window has focus
            /// </summary>
            public static bool Register(IntPtr hWnd) => Change(RIDEV_INPUTSINK, hWnd);

            public static void Unregister() => Change(RIDEV_REMOVE, IntPtr.Zero);

            private static bool Change(uint flags, IntPtr target)
            {
                var device = new RAWINPUTDEVICE
                {
                    UsagePage = HID_USAGE_PAGE_GENERIC,
                    Usage = HID_USAGE_GENERIC_MOUSE,
                    Flags = flags,
                    Target = target
                };

                bool success = RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());

                if (!success)
                    App.Logger.WriteLine("OverlayWindow::ClickCounter", $"Failed to change raw mouse input (flags={flags}, error={Marshal.GetLastWin32Error()})");

                return success;
            }

            /// <summary>
            /// Reads a WM_INPUT message for a mouse button going down
            /// </summary>
            /// <returns>True for the left button, false for the right, and null for anything else</returns>
            public static bool? ReadButtonDown(IntPtr rawInput)
            {
                uint size = 64;

                if (GetRawInputData(rawInput, RID_INPUT, Buffer, ref size, (uint)HeaderSize) == uint.MaxValue)
                    return null;

                if ((uint)Marshal.ReadInt32(Buffer) != RIM_TYPEMOUSE)
                    return null;

                // RAWMOUSE starts with a USHORT of flags, and the button flags are the low word of the ULONG after it
                ushort buttonFlags = (ushort)Marshal.ReadInt16(Buffer, HeaderSize + 4);

                if ((buttonFlags & RI_MOUSE_LEFT_BUTTON_DOWN) != 0)
                    return true;

                if ((buttonFlags & RI_MOUSE_RIGHT_BUTTON_DOWN) != 0)
                    return false;

                return null;
            }
        }
    }
}
