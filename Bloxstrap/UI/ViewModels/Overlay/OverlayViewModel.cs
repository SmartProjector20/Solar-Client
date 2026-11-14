using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.Input;

using Bloxstrap.Integrations;

using SymbolRegular = Wpf.Ui.Common.SymbolRegular;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    public enum OverlayMode
    {
        /// <summary>
        /// Playing: only the HUD widgets (and any pinned windows) are shown, and input falls through to the game
        /// </summary>
        Hud,

        /// <summary>
        /// The menu is open on top of the game: the dock and the floating windows
        /// </summary>
        Menu,

        /// <summary>
        /// The HUD widgets are being dragged around
        /// </summary>
        Editing
    }

    public enum PingQuality
    {
        Unknown,
        Good,
        Fair,
        Poor
    }

    public class OverlayViewModel : NotifyPropertyChangedViewModel, IDisposable
    {
        private const string NoData = "—";

        // round trip times, in milliseconds, up to which a connection counts as good or fair
        private const long GoodPing = 80;
        private const long FairPing = 150;

        private static readonly TimeSpan CpsWindow = TimeSpan.FromSeconds(1);

        private readonly ActivityWatcher? _activityWatcher;
        private readonly RoValraService? _serverService;

        private readonly DispatcherTimer _serverTimer = new() { Interval = TimeSpan.FromSeconds(2) };
        private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
        private bool _isPinging;

        private SolarOverlayProfile _profile = null!;
        private bool _isLoadingProfile;

        private OverlayMode _mode = OverlayMode.Hud;
        private int _topZIndex;

        private bool _keyW;
        private bool _keyA;
        private bool _keyS;
        private bool _keyD;
        private bool _keySpace;
        private bool _mouseLeft;
        private bool _mouseRight;

        private readonly Queue<DateTime> _leftClicks = new();
        private readonly Queue<DateTime> _rightClicks = new();
        private int _leftCps;
        private int _rightCps;

        private bool _isInServer;
        private long? _ping;
        private string _regionText = string.Empty;
        private string? _regionFlagUrl;
        private string _serverAddress = NoData;
        private string _uptimeText = NoData;
        private string _jobId = NoData;

        private static SolarOverlaySettings Config => App.OverlaySettings.Prop;

        public OverlayFriendsViewModel Friends { get; } = new();

        public OverlayBadgesViewModel Badges { get; }

        public OverlayDockViewModel Dock { get; }

        public OverlayPanelViewModel HudModsPanel { get; }

        public OverlayPanelViewModel AchievementsPanel { get; }

        public OverlayPanelViewModel FriendsPanel { get; }

        public OverlayPanelViewModel BrowserPanel { get; }

        public OverlayPanelViewModel ServerPanel { get; }

        public OverlayPanelViewModel SettingsPanel { get; }

        public IReadOnlyList<OverlayPanelViewModel> Panels { get; }

        public IReadOnlyList<OverlayModule> Mods { get; }

        /// <summary>
        /// The colours a held key can light up in, one of which is selected
        /// </summary>
        public IReadOnlyList<KeystrokeHighlightOption> HighlightOptions { get; }

        /// <summary>
        /// Whether the server's region may be looked up
        /// </summary>
        public bool RegionEnabled { get; }

        /// <summary>
        /// Raised when the menu should get out of the way. The argument is whether focus should go back to the game.
        /// </summary>
        public event Action<bool>? CloseMenuRequested;

        /// <summary>
        /// Raised when the HUD widgets have to be put back where the profile says they belong
        /// </summary>
        public event EventHandler? LayoutChanged;

        /// <summary>
        /// Raised when a floating window opens, so that it can be given a place if it doesn't have one yet
        /// </summary>
        public event EventHandler<OverlayPanelViewModel>? PanelOpened;

        public ICommand CloseMenuCommand { get; }

        public ICommand ToggleDockItemCommand { get; }

        public ICommand ToggleModSettingsCommand { get; }

        public ICommand EditLayoutCommand { get; }

        public ICommand DoneEditingCommand { get; }

        public ICommand ResetLayoutCommand { get; }

        public ICommand ResetDockCommand { get; }

        public ICommand OpenFastFlagsCommand { get; }

        public OverlayViewModel(ActivityWatcher? activityWatcher)
        {
            _activityWatcher = activityWatcher;

            Badges = new(activityWatcher);

            // a config file emptied by hand shouldn't take the overlay down with it
            if (Config.Profiles.Count == 0)
                Config.Profiles = new SolarOverlaySettings().Profiles;

            bool isFirstRun = Config.Panels.Count == 0;

            Dock = new(Config.Dock, RequestSave);

            HudModsPanel = new("hudmods", "HUD Mods", SymbolRegular.Apps24, 500, 520, Config, RequestSave) { MinWidth = 360, MinHeight = 300 };
            AchievementsPanel = new("achievements", "Achievements", SymbolRegular.Trophy24, 460, 520, Config, RequestSave) { MinWidth = 340, MinHeight = 260 };
            FriendsPanel = new("friends", "Friends", SymbolRegular.People24, 420, 520, Config, RequestSave) { MinWidth = 320, MinHeight = 260 };
            BrowserPanel = new("browser", "Browser", SymbolRegular.GlobeSearch24, 980, 640, Config, RequestSave) { MinWidth = 480, MinHeight = 320 };
            ServerPanel = new("server", "Server", SymbolRegular.GlobeLocation24, 400, 400, Config, RequestSave) { MinWidth = 320, MinHeight = 300 };
            SettingsPanel = new("settings", "Overlay Settings", SymbolRegular.Settings24, 420, 560, Config, RequestSave) { MinWidth = 340, MinHeight = 300 };

            Panels = new[] { HudModsPanel, AchievementsPanel, FriendsPanel, BrowserPanel, ServerPanel, SettingsPanel };

            foreach (OverlayPanelViewModel panel in Panels)
            {
                panel.ZIndex = ++_topZIndex;
                panel.PropertyChanged += Panel_PropertyChanged;
                panel.Opened += Panel_Opened;
            }

            // something to look at the first time the menu is opened
            if (isFirstRun)
                HudModsPanel.IsOpen = true;

            Mods = new List<OverlayModule>
            {
                new() { Kind = OverlayModuleKind.Keystrokes, Name = "Keystrokes", Description = "WASD, space and mouse buttons as you press them", Icon = SymbolRegular.Keyboard24 },
                new() { Kind = OverlayModuleKind.Ping, Name = "Ping", Description = "Round trip to the server you're on", Icon = SymbolRegular.Wifi124 },
                new() { Kind = OverlayModuleKind.ServerInfo, Name = "Server Info", Description = "Where the server is, and for how long it's been up", Icon = SymbolRegular.Globe24 }
            };

            foreach (OverlayModule mod in Mods)
                mod.PropertyChanged += Mod_PropertyChanged;

            HighlightOptions = KeystrokeHighlight.All.Select(x => new KeystrokeHighlightOption(x, id => HighlightId = id)).ToList();

            LoadProfile();

            Friends.JoinStarted += (_, _) => CloseMenuRequested?.Invoke(false);

            CloseMenuCommand = new RelayCommand(() => CloseMenuRequested?.Invoke(true));
            ToggleDockItemCommand = new RelayCommand<OverlayPanelViewModel>(ToggleDockItem);
            ToggleModSettingsCommand = new RelayCommand<OverlayModule>(ToggleModSettings);
            EditLayoutCommand = new RelayCommand(() => Mode = OverlayMode.Editing);
            DoneEditingCommand = new RelayCommand(() => Mode = OverlayMode.Menu);
            ResetLayoutCommand = new RelayCommand(ResetLayout);
            ResetDockCommand = new RelayCommand(ResetDock);
            OpenFastFlagsCommand = new RelayCommand(OpenFastFlags);

            RegionEnabled = activityWatcher is not null && App.Settings.Prop.EnableSolarServerRegion;

            if (activityWatcher is not null)
            {
                _serverService = new(activityWatcher, RegionEnabled);
                _serverService.Changed += (_, _) => UpdateServer();
            }

            UpdateServer();
            UpdatePanels();

            _serverTimer.Tick += async (_, _) =>
            {
                UpdateServerStats();
                await UpdatePing();
            };

            _serverTimer.Start();

            _saveTimer.Tick += (_, _) => Save();
        }

        #region Mode
        public OverlayMode Mode
        {
            get => _mode;
            set
            {
                if (!SetProperty(ref _mode, value))
                    return;

                OnPropertyChanged(nameof(IsMenuOpen));
                OnPropertyChanged(nameof(IsEditing));
                OnPropertyChanged(nameof(IsInteractive));
                OnPropertyChanged(nameof(ShowPing));
                OnPropertyChanged(nameof(ShowServerInfo));

                UpdatePanels();

                if (IsMenuOpen)
                {
                    foreach (OverlayPanelViewModel panel in Panels.Where(x => x.IsOpen))
                        RefreshPanel(panel);
                }
            }
        }

        public bool IsMenuOpen => Mode == OverlayMode.Menu;

        public bool IsEditing => Mode == OverlayMode.Editing;

        /// <summary>
        /// Whether the overlay is taking input, as opposed to letting it through to the game
        /// </summary>
        public bool IsInteractive => Mode != OverlayMode.Hud;
        #endregion

        #region Floating windows
        /// <summary>
        /// The window in front of all the others
        /// </summary>
        public OverlayPanelViewModel? FrontPanel => Panels.Where(x => x.IsShown).OrderByDescending(x => x.ZIndex).FirstOrDefault();

        public void BringToFront(OverlayPanelViewModel panel)
        {
            if (panel.ZIndex == _topZIndex)
                return;

            panel.ZIndex = ++_topZIndex;
            OnPropertyChanged(nameof(FrontPanel));
        }

        /// <summary>
        /// Like the buttons on a taskbar: opens a closed window, brings an open one to the front, and closes it if it already is
        /// </summary>
        private void ToggleDockItem(OverlayPanelViewModel? panel)
        {
            if (panel is null)
                return;

            if (!panel.IsOpen)
                panel.IsOpen = true;
            else if (panel != FrontPanel)
                BringToFront(panel);
            else
                panel.IsOpen = false;
        }

        private void Panel_Opened(object? sender, EventArgs e)
        {
            var panel = (OverlayPanelViewModel)sender!;

            BringToFront(panel);
            PanelOpened?.Invoke(this, panel);

            if (IsMenuOpen)
                RefreshPanel(panel);
        }

        private void Panel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(OverlayPanelViewModel.IsOpen) or nameof(OverlayPanelViewModel.IsPinned))
                UpdatePanel((OverlayPanelViewModel)sender!);
        }

        private void UpdatePanels()
        {
            foreach (OverlayPanelViewModel panel in Panels)
                UpdatePanel(panel);
        }

        private void UpdatePanel(OverlayPanelViewModel panel)
        {
            panel.IsShown = Mode switch
            {
                OverlayMode.Menu => panel.IsOpen,

                // a pinned window stays up while playing, but the editor needs the screen to itself
                OverlayMode.Hud => panel.IsOpen && panel.IsPinned,
                _ => false
            };

            panel.IsGhost = Mode == OverlayMode.Hud;

            OnPropertyChanged(nameof(FrontPanel));
        }

        /// <summary>
        /// The lists are only fetched once someone is looking at them
        /// </summary>
        private void RefreshPanel(OverlayPanelViewModel panel)
        {
            // each of these reports its own failures
            if (panel == AchievementsPanel)
                _ = Badges.Refresh();
            else if (panel == FriendsPanel)
                _ = Friends.Refresh();
        }

        private void ResetDock()
        {
            Dock.Reset();
            OnPropertyChanged(nameof(IsDockFree));
            OnPropertyChanged(nameof(Dock));
        }
        #endregion

        #region Overlay settings
        public double UiScale
        {
            get => Config.UiScale;
            set
            {
                // in steps of 5%, which is plenty and keeps text from landing between pixels
                double scale = Math.Round(Math.Clamp(value, SolarOverlaySettings.MinUiScale, SolarOverlaySettings.MaxUiScale) * 20) / 20;

                if (scale == Config.UiScale)
                    return;

                Config.UiScale = scale;
                OnPropertyChanged(nameof(UiScale));
                OnPropertyChanged(nameof(UiScaleText));
                RequestSave();
            }
        }

        public string UiScaleText => $"{UiScale * 100:F0}%";

        public bool IsAcrylic
        {
            get => Config.GlassMode == SolarGlassMode.Acrylic;
            set
            {
                SolarGlassMode mode = value ? SolarGlassMode.Acrylic : SolarGlassMode.Static;

                if (mode == Config.GlassMode)
                    return;

                Config.GlassMode = mode;
                OnPropertyChanged(nameof(IsAcrylic));
                OnPropertyChanged(nameof(IsStaticGlass));
                OnPropertyChanged(nameof(GlassFill));
                RequestSave();
            }
        }

        // the two halves of the glass mode switch

        public bool IsStaticGlass
        {
            get => !IsAcrylic;
            set
            {
                if (value)
                    IsAcrylic = false;
            }
        }

        public double GlassOpacity
        {
            get => Config.GlassOpacity;
            set
            {
                double opacity = Math.Round(Math.Clamp(value, SolarOverlaySettings.MinGlassOpacity, SolarOverlaySettings.MaxGlassOpacity), 2);

                if (opacity == Config.GlassOpacity)
                    return;

                Config.GlassOpacity = opacity;
                OnPropertyChanged(nameof(GlassOpacity));
                OnPropertyChanged(nameof(GlassOpacityText));
                OnPropertyChanged(nameof(GlassFill));
                RequestSave();
            }
        }

        public string GlassOpacityText => $"{GlassOpacity * 100:F0}%";

        /// <summary>
        /// The tint the glass is filled with. Over acrylic it's lighter, as the blur already hides the game.
        /// </summary>
        public Brush GlassFill
        {
            get
            {
                double alpha = IsAcrylic ? GlassOpacity * 0.6 : GlassOpacity;

                var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), 0x14, 0x14, 0x18));
                brush.Freeze();

                return brush;
            }
        }

        public bool IsDockFree
        {
            get => Dock.IsFree;
            set
            {
                Dock.IsFree = value;
                OnPropertyChanged(nameof(IsDockFree));
            }
        }
        #endregion

        #region Profiles
        public IReadOnlyList<string> ProfileNames => Config.Profiles.Select(x => x.Name).ToList();

        public string SelectedProfile
        {
            get => Config.ActiveProfile;
            set
            {
                // a list pushes null while its items are being swapped out
                if (value is null || value == Config.ActiveProfile)
                    return;

                Config.ActiveProfile = value;

                LoadProfile();
                Save();
            }
        }

        /// <summary>
        /// The profile in use, which holds where each HUD widget goes and how it looks
        /// </summary>
        public SolarOverlayProfile Profile => _profile;

        private static readonly string[] ProfileProperties =
        {
            nameof(SelectedProfile), nameof(ShowKeystrokes), nameof(ShowPing), nameof(ShowServerInfo),
            nameof(CompactMode), nameof(ShowCps), nameof(ShowSpaceAndMouse), nameof(ShowMouseCps), nameof(ShowCompactCps),
            nameof(KeyBackgroundOpacity), nameof(KeyBackgroundOpacityText), nameof(KeyBackground),
            nameof(HighlightId), nameof(HighlightFill), nameof(HighlightText),
            nameof(DynamicPingColor), nameof(PingQuality), nameof(ShowCountryFlag), nameof(ShowUptimeAndJobId), nameof(NeedsClickCounting)
        };

        private void LoadProfile()
        {
            _profile = Config.Profiles.FirstOrDefault(x => x.Name == Config.ActiveProfile) ?? Config.Profiles[0];
            Config.ActiveProfile = _profile.Name;

            _isLoadingProfile = true;

            foreach (OverlayModule mod in Mods)
                mod.IsEnabled = GetWidget(mod.Kind).Enabled;

            _isLoadingProfile = false;

            foreach (string property in ProfileProperties)
                OnPropertyChanged(property);

            UpdateHighlightOptions();

            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        private SolarHudWidget GetWidget(OverlayModuleKind kind) => kind switch
        {
            OverlayModuleKind.Keystrokes => _profile.Keystrokes,
            OverlayModuleKind.Ping => _profile.Ping,
            _ => _profile.ServerInfo
        };

        private void Mod_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_isLoadingProfile || e.PropertyName != nameof(OverlayModule.IsEnabled) || sender is not OverlayModule mod)
                return;

            GetWidget(mod.Kind).Enabled = mod.IsEnabled;

            OnPropertyChanged(mod.Kind switch
            {
                OverlayModuleKind.Keystrokes => nameof(ShowKeystrokes),
                OverlayModuleKind.Ping => nameof(ShowPing),
                _ => nameof(ShowServerInfo)
            });

            if (mod.Kind == OverlayModuleKind.Keystrokes)
                OnPropertyChanged(nameof(NeedsClickCounting));

            Save();
        }

        /// <summary>
        /// Shows a mod's settings, and hides those of any other
        /// </summary>
        private void ToggleModSettings(OverlayModule? mod)
        {
            if (mod is null)
                return;

            bool expand = !mod.IsExpanded;

            foreach (OverlayModule other in Mods)
                other.IsExpanded = false;

            mod.IsExpanded = expand;
        }

        /// <summary>
        /// Puts the HUD widgets of the profile in use back where they are by default
        /// </summary>
        private void ResetLayout()
        {
            var defaults = new SolarOverlayProfile();

            ResetPosition(_profile.Keystrokes, defaults.Keystrokes);
            ResetPosition(_profile.Ping, defaults.Ping);
            ResetPosition(_profile.ServerInfo, defaults.ServerInfo);

            Save();

            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        private static void ResetPosition(SolarHudWidget widget, SolarHudWidget defaults)
        {
            widget.X = defaults.X;
            widget.Y = defaults.Y;
            widget.AnchorRight = defaults.AnchorRight;
            widget.AnchorBottom = defaults.AnchorBottom;
        }

        /// <summary>
        /// Writes the overlay's configuration to disk a moment from now, so that a slider being dragged doesn't write on every step
        /// </summary>
        public void RequestSave()
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        /// <summary>
        /// Writes the overlay's configuration, including where everything is, to disk
        /// </summary>
        public void Save()
        {
            _saveTimer.Stop();
            App.OverlaySettings.Save();
        }
        #endregion

        #region HUD widgets
        public bool ShowKeystrokes => _profile.Keystrokes.Enabled;

        // these two have nothing to say outside of a server, but still have to be there to be dragged around

        public bool ShowPing => _profile.Ping.Enabled && (IsInServer || IsEditing);

        public bool ShowServerInfo => _profile.ServerInfo.Enabled && (IsInServer || IsEditing);

        public bool CompactMode
        {
            get => _profile.Keystrokes.CompactMode;
            set
            {
                _profile.Keystrokes.CompactMode = value;
                OnPropertyChanged(nameof(CompactMode));
                OnPropertyChanged(nameof(ShowSpaceAndMouse));
                OnPropertyChanged(nameof(ShowMouseCps));
                OnPropertyChanged(nameof(ShowCompactCps));
                RequestSave();
            }
        }

        public bool ShowCps
        {
            get => _profile.Keystrokes.ShowCps;
            set
            {
                _profile.Keystrokes.ShowCps = value;
                OnPropertyChanged(nameof(ShowCps));
                OnPropertyChanged(nameof(ShowMouseCps));
                OnPropertyChanged(nameof(ShowCompactCps));
                OnPropertyChanged(nameof(NeedsClickCounting));
                RequestSave();
            }
        }

        public bool ShowSpaceAndMouse => !CompactMode;

        /// <summary>
        /// Clicks per second go on the mouse buttons, unless those are hidden
        /// </summary>
        public bool ShowMouseCps => ShowCps && !CompactMode;

        public bool ShowCompactCps => ShowCps && CompactMode;

        /// <summary>
        /// Whether every click has to be counted, which takes listening to the mouse
        /// </summary>
        public bool NeedsClickCounting => ShowKeystrokes && ShowCps;

        public double KeyBackgroundOpacity
        {
            get => _profile.Keystrokes.BackgroundOpacity;
            set
            {
                _profile.Keystrokes.BackgroundOpacity = Math.Round(Math.Clamp(value, 0, 1), 2);
                OnPropertyChanged(nameof(KeyBackgroundOpacity));
                OnPropertyChanged(nameof(KeyBackgroundOpacityText));
                OnPropertyChanged(nameof(KeyBackground));
                RequestSave();
            }
        }

        public string KeyBackgroundOpacityText => $"{KeyBackgroundOpacity * 100:F0}%";

        public Brush KeyBackground
        {
            get
            {
                var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(KeyBackgroundOpacity * 255), 0x08, 0x0B, 0x12));
                brush.Freeze();

                return brush;
            }
        }

        public string HighlightId
        {
            get => KeystrokeHighlight.Get(_profile.Keystrokes.Highlight).Id;
            set
            {
                _profile.Keystrokes.Highlight = KeystrokeHighlight.Get(value).Id;
                OnPropertyChanged(nameof(HighlightId));
                OnPropertyChanged(nameof(HighlightFill));
                OnPropertyChanged(nameof(HighlightText));
                UpdateHighlightOptions();
                RequestSave();
            }
        }

        private void UpdateHighlightOptions()
        {
            // called while loading the first profile, before the options exist
            if (HighlightOptions is null)
                return;

            foreach (KeystrokeHighlightOption option in HighlightOptions)
                option.SetSelected(option.Highlight.Id == HighlightId);
        }

        public Brush HighlightFill => KeystrokeHighlight.Get(HighlightId).Fill;

        public Brush HighlightText => KeystrokeHighlight.Get(HighlightId).Text;

        public bool DynamicPingColor
        {
            get => _profile.Ping.DynamicPingColor;
            set
            {
                _profile.Ping.DynamicPingColor = value;
                OnPropertyChanged(nameof(DynamicPingColor));
                OnPropertyChanged(nameof(PingQuality));
                RequestSave();
            }
        }

        public bool ShowCountryFlag
        {
            get => _profile.ServerInfo.ShowCountryFlag;
            set
            {
                _profile.ServerInfo.ShowCountryFlag = value;
                OnPropertyChanged(nameof(ShowCountryFlag));
                RequestSave();
            }
        }

        public bool ShowUptimeAndJobId
        {
            get => _profile.ServerInfo.ShowUptimeAndJobId;
            set
            {
                _profile.ServerInfo.ShowUptimeAndJobId = value;
                OnPropertyChanged(nameof(ShowUptimeAndJobId));
                RequestSave();
            }
        }

        public bool KeyW
        {
            get => _keyW;
            set => SetProperty(ref _keyW, value);
        }

        public bool KeyA
        {
            get => _keyA;
            set => SetProperty(ref _keyA, value);
        }

        public bool KeyS
        {
            get => _keyS;
            set => SetProperty(ref _keyS, value);
        }

        public bool KeyD
        {
            get => _keyD;
            set => SetProperty(ref _keyD, value);
        }

        public bool KeySpace
        {
            get => _keySpace;
            set => SetProperty(ref _keySpace, value);
        }

        public bool MouseLeft
        {
            get => _mouseLeft;
            set => SetProperty(ref _mouseLeft, value);
        }

        public bool MouseRight
        {
            get => _mouseRight;
            set => SetProperty(ref _mouseRight, value);
        }

        public int LeftCps
        {
            get => _leftCps;
            private set
            {
                if (SetProperty(ref _leftCps, value))
                    OnPropertyChanged(nameof(CompactCpsText));
            }
        }

        public int RightCps
        {
            get => _rightCps;
            private set
            {
                if (SetProperty(ref _rightCps, value))
                    OnPropertyChanged(nameof(CompactCpsText));
            }
        }

        public string CompactCpsText => $"{LeftCps} | {RightCps} CPS";

        /// <summary>
        /// Counts a press of a mouse button towards its clicks per second
        /// </summary>
        public void RegisterClick(bool left) => (left ? _leftClicks : _rightClicks).Enqueue(DateTime.UtcNow);

        /// <summary>
        /// Drops the clicks that are more than a second old
        /// </summary>
        public void UpdateCps()
        {
            DateTime cutoff = DateTime.UtcNow - CpsWindow;

            while (_leftClicks.Count > 0 && _leftClicks.Peek() < cutoff)
                _leftClicks.Dequeue();

            while (_rightClicks.Count > 0 && _rightClicks.Peek() < cutoff)
                _rightClicks.Dequeue();

            LeftCps = _leftClicks.Count;
            RightCps = _rightClicks.Count;
        }
        #endregion

        #region Server
        public bool IsInServer
        {
            get => _isInServer;
            private set
            {
                if (!SetProperty(ref _isInServer, value))
                    return;

                OnPropertyChanged(nameof(ShowPing));
                OnPropertyChanged(nameof(ShowServerInfo));
                OnPropertyChanged(nameof(ServerNote));
            }
        }

        /// <summary>
        /// Explains why the server window has nothing to show, if that is the case
        /// </summary>
        public string ServerNote
        {
            get
            {
                if (_activityWatcher is null)
                    return "Server details need activity tracking, which is turned off in the launcher settings.";

                if (!IsInServer)
                    return "Join an experience to see the server you're on.";

                if (!RegionEnabled)
                    return "Looking up the server's region is turned off in the launcher settings.";

                return string.Empty;
            }
        }

        public string PingText => _ping is null ? NoData : $"{_ping} ms";

        public PingQuality PingQuality
        {
            get
            {
                if (_ping is null || !DynamicPingColor)
                    return PingQuality.Unknown;

                if (_ping <= GoodPing)
                    return PingQuality.Good;

                return _ping <= FairPing ? PingQuality.Fair : PingQuality.Poor;
            }
        }

        public string RegionText
        {
            get => _regionText;
            private set => SetProperty(ref _regionText, value);
        }

        public string? RegionFlagUrl
        {
            get => _regionFlagUrl;
            private set => SetProperty(ref _regionFlagUrl, value);
        }

        public string ServerAddress
        {
            get => _serverAddress;
            private set => SetProperty(ref _serverAddress, value);
        }

        /// <summary>
        /// How long the server has been running, e.g. "2h 14m"
        /// </summary>
        public string UptimeText
        {
            get => _uptimeText;
            private set => SetProperty(ref _uptimeText, value);
        }

        public string JobId
        {
            get => _jobId;
            private set => SetProperty(ref _jobId, value);
        }

        private void SetPing(long? ping)
        {
            if (_ping == ping)
                return;

            _ping = ping;

            OnPropertyChanged(nameof(PingText));
            OnPropertyChanged(nameof(PingQuality));
        }

        // can be called from the activity watcher's thread, which is fine as these are all plain properties
        private void UpdateServer()
        {
            ServerRegion? region = _serverService?.Region;

            IsInServer = _activityWatcher?.InGame ?? false;
            ServerAddress = _serverService?.ServerAddress ?? NoData;
            RegionFlagUrl = region?.FlagImageUrl;

            if (region is not null)
                RegionText = region.DisplayName;
            else if (!IsInServer)
                RegionText = "Not in a server";
            else if (!RegionEnabled)
                RegionText = "Region lookup is off";
            else if (_serverService?.IsResolving == true)
                RegionText = "Locating server…";
            else
                RegionText = "Unknown location";

            UpdateServerStats();
        }

        private void UpdateServerStats()
        {
            ActivityData? data = IsInServer ? _activityWatcher?.Data : null;

            string? jobId = data?.JobId;

            JobId = string.IsNullOrEmpty(jobId) ? NoData : jobId;

            // the server's start time shows up in the log a little after joining
            if (data?.StartTime is null)
            {
                UptimeText = NoData;
                return;
            }

            TimeSpan uptime = DateTime.UtcNow - data.StartTime.Value;

            UptimeText = uptime.TotalHours >= 1 ? $"{(int)uptime.TotalHours}h {uptime.Minutes}m" : $"{Math.Max(uptime.Minutes, 0)}m";
        }

        /// <summary>
        /// Measures the round trip to the game server with an ICMP echo
        /// </summary>
        private async Task UpdatePing()
        {
            string? address = _serverService?.ServerAddress;

            if (address is null)
            {
                SetPing(null);
                return;
            }

            if (_isPinging)
                return;

            _isPinging = true;

            try
            {
                using var ping = new Ping();
                PingReply reply = await ping.SendPingAsync(address, 1500);

                SetPing(reply.Status == IPStatus.Success ? reply.RoundtripTime : null);
            }
            catch (Exception ex) when (ex is PingException or InvalidOperationException)
            {
                SetPing(null);
            }
            finally
            {
                _isPinging = false;
            }
        }
        #endregion

        private void OpenFastFlags()
        {
            const string LOG_IDENT = "OverlayViewModel::OpenFastFlags";

            try
            {
                Process.Start(Paths.Process, "-menu fastflags");

                CloseMenuRequested?.Invoke(false);
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to open the FastFlag settings");
                App.Logger.WriteException(LOG_IDENT, ex);
            }
        }

        public void Dispose()
        {
            _serverTimer.Stop();
            _serverService?.Dispose();

            // anything still waiting to be written
            if (_saveTimer.IsEnabled)
                Save();

            GC.SuppressFinalize(this);
        }
    }

    /// <summary>
    /// One of the colours on offer for the keystrokes widget, and whether it's the one in use
    /// </summary>
    public class KeystrokeHighlightOption : NotifyPropertyChangedViewModel
    {
        private readonly Action<string> _select;
        private bool _isSelected;

        public KeystrokeHighlight Highlight { get; }

        public KeystrokeHighlightOption(KeystrokeHighlight highlight, Action<string> select)
        {
            Highlight = highlight;
            _select = select;
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (SetProperty(ref _isSelected, value) && value)
                    _select(Highlight.Id);
            }
        }

        /// <summary>
        /// Updates the selection without picking this colour
        /// </summary>
        public void SetSelected(bool selected) => SetProperty(ref _isSelected, selected, nameof(IsSelected));
    }
}
