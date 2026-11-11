using System.ComponentModel;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

using Bloxstrap.Integrations;
using Bloxstrap.UI.ViewModels.Overlay;

namespace Bloxstrap.UI.Elements.Overlay
{
    /// <summary>
    /// The Solar overlay: a topmost window that covers the Roblox window and follows it around.
    /// </summary>
    /// <remarks>
    /// While playing it only shows the HUD widgets, is click-through and can never take focus.
    /// Shift+Tab opens the menu, at which point it takes mouse and keyboard input. From the menu, the HUD layout
    /// can be edited by dragging the widgets around.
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

        private readonly OverlayViewModel _viewModel;

        private readonly int _robloxProcessId;
        private HWND _robloxWindow;
        private HWND _hWnd;

        // following the game window does not need to be instant, but keystrokes should feel like it
        private readonly DispatcherTimer _trackTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly DispatcherTimer _inputTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };

        private Rectangle _bounds;
        private bool _isShown;
        private bool _isHotkeyRegistered;
        private bool _hotkeyFailureLogged;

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
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;

            DataContext = _viewModel;

            InitializeComponent();

            _trackTimer.Tick += (_, _) => Track();
            _inputTimer.Tick += (_, _) => PollInput();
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
            if (e.PropertyName != nameof(OverlayViewModel.Mode))
                return;

            var glow = (Storyboard)FindResource("LogoGlowStoryboard");

            if (_viewModel.IsMenuOpen)
                glow.Begin(LogoImage, true);
            else
                glow.Stop(LogoImage);

            StopDragging();

            bool wasClickThrough = (PInvoke.GetWindowLong(_hWnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & WS_EX_TRANSPARENT) != 0;

            SetClickThrough(!_viewModel.IsInteractive);

            // only when coming from the HUD, as the window already has focus when going between the menu and the editor
            if (wasClickThrough && _viewModel.IsInteractive)
                Activate();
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
        /// Esc goes back one step at a time: editor -> menu, options -> cards, menu -> game
        /// </summary>
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;

            if (_viewModel.IsEditing)
                _viewModel.Mode = OverlayMode.Menu;
            else if (_viewModel.ActiveModule is not null)
                _viewModel.ActiveModule = null;
            else
                CloseMenu(true);

            e.Handled = true;
        }

        private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // while editing, a click that misses a widget shouldn't throw the user out
            if (_viewModel.IsMenuOpen)
                CloseMenu(true);
        }
        #endregion

        #region HUD
        private void PollInput()
        {
            _viewModel.KeyW = IsDown(VIRTUAL_KEY.VK_W);
            _viewModel.KeyA = IsDown(VIRTUAL_KEY.VK_A);
            _viewModel.KeyS = IsDown(VIRTUAL_KEY.VK_S);
            _viewModel.KeyD = IsDown(VIRTUAL_KEY.VK_D);
            _viewModel.MouseLeft = IsDown(VIRTUAL_KEY.VK_LBUTTON);
            _viewModel.MouseRight = IsDown(VIRTUAL_KEY.VK_RBUTTON);
        }

        private static bool IsDown(VIRTUAL_KEY key) => (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0;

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

            SetHotkeyRegistered(false);

            _viewModel.Dispose();

            base.OnClosed(e);
        }
    }
}
