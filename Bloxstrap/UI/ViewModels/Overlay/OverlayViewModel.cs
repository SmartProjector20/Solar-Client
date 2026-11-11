using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Windows.Input;
using System.Windows.Threading;

using CommunityToolkit.Mvvm.Input;

using Bloxstrap.Integrations;

using SymbolRegular = Wpf.Ui.Common.SymbolRegular;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    public enum OverlayMode
    {
        /// <summary>
        /// Playing: only the HUD widgets are shown, and input falls through to the game
        /// </summary>
        Hud,

        /// <summary>
        /// The menu is open on top of the game
        /// </summary>
        Menu,

        /// <summary>
        /// The HUD widgets are being dragged around
        /// </summary>
        Editing
    }

    public enum OverlayCategory
    {
        All,
        Hud,
        Server,
        Settings
    }

    /// <summary>
    /// The parts of the menu that the dock at the bottom of the screen jumps to
    /// </summary>
    public enum OverlayDockItem
    {
        Mods,
        Friends,
        Server,
        Settings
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

        private const string NeedsActivityTracking = "This needs activity tracking, which is turned off in the launcher settings.";

        private readonly ActivityWatcher? _activityWatcher;
        private readonly RoValraService? _serverService;

        private readonly DispatcherTimer _serverTimer = new() { Interval = TimeSpan.FromSeconds(2) };
        private bool _isPinging;

        private SolarOverlayProfile _profile = null!;
        private bool _isLoadingProfile;

        private OverlayMode _mode = OverlayMode.Hud;
        private OverlayCategory _selectedCategory = OverlayCategory.All;
        private OverlayModule? _activeModule;

        private bool _keyW;
        private bool _keyA;
        private bool _keyS;
        private bool _keyD;
        private bool _mouseLeft;
        private bool _mouseRight;

        private bool _isInServer;
        private long? _ping;
        private string _regionText = string.Empty;
        private string? _regionFlagUrl;
        private string _serverAddress = string.Empty;
        private string _uptimeText = NoData;
        private string _jobId = string.Empty;

        private static SolarOverlaySettings Config => App.OverlaySettings.Prop;

        public OverlayFriendsViewModel Friends { get; } = new();

        public OverlayBadgesViewModel Badges { get; }

        public IReadOnlyList<OverlayModule> Modules { get; }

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

        public ICommand CloseMenuCommand { get; }

        public ICommand SelectCategoryCommand { get; }

        public ICommand OpenOptionsCommand { get; }

        public ICommand CloseOptionsCommand { get; }

        public ICommand EditLayoutCommand { get; }

        public ICommand DoneEditingCommand { get; }

        public ICommand ResetLayoutCommand { get; }

        public ICommand OpenFastFlagsCommand { get; }

        public ICommand OpenDockItemCommand { get; }

        public ICommand OpenBrowserCommand { get; }

        public OverlayViewModel(ActivityWatcher? activityWatcher)
        {
            _activityWatcher = activityWatcher;

            Badges = new(activityWatcher);

            Modules = new List<OverlayModule>
            {
                new() { Kind = OverlayModuleKind.Keystrokes, Name = "Keystrokes", Icon = SymbolRegular.Keyboard24, IsHudWidget = true },
                new() { Kind = OverlayModuleKind.Ping, Name = "Ping", Icon = SymbolRegular.Wifi124, IsHudWidget = true, IsServerRelated = true },
                new() { Kind = OverlayModuleKind.ServerInfo, Name = "Server Region", Icon = SymbolRegular.Globe24, IsHudWidget = true, IsServerRelated = true },
                new() { Kind = OverlayModuleKind.Badges, Name = "Badges", Icon = SymbolRegular.Trophy24, IsServerRelated = true },
                new() { Kind = OverlayModuleKind.Friends, Name = "Friends", Icon = SymbolRegular.People24 }
            };

            foreach (OverlayModule module in Modules)
                module.PropertyChanged += Module_PropertyChanged;

            // a config file emptied by hand shouldn't take the overlay down with it
            if (Config.Profiles.Count == 0)
                Config.Profiles = new SolarOverlaySettings().Profiles;

            LoadProfile();

            Friends.JoinStarted += (_, _) => CloseMenuRequested?.Invoke(false);

            CloseMenuCommand = new RelayCommand(() => CloseMenuRequested?.Invoke(true));
            SelectCategoryCommand = new RelayCommand<OverlayCategory>(category => SelectedCategory = category);
            OpenOptionsCommand = new RelayCommand<OverlayModule>(module => ActiveModule = module);
            CloseOptionsCommand = new RelayCommand(() => ActiveModule = null);
            EditLayoutCommand = new RelayCommand(() => Mode = OverlayMode.Editing);
            DoneEditingCommand = new RelayCommand(() => Mode = OverlayMode.Menu);
            ResetLayoutCommand = new RelayCommand(ResetLayout);
            OpenFastFlagsCommand = new RelayCommand(OpenFastFlags);
            OpenDockItemCommand = new RelayCommand<OverlayDockItem>(OpenDockItem);
            OpenBrowserCommand = new RelayCommand(OpenBrowser);

            RegionEnabled = activityWatcher is not null && App.Settings.Prop.EnableSolarServerRegion;

            if (activityWatcher is not null)
            {
                _serverService = new(activityWatcher, RegionEnabled);
                _serverService.Changed += (_, _) => UpdateServer();
            }

            UpdateServer();

            _serverTimer.Tick += async (_, _) =>
            {
                UpdateServerStats();
                await UpdatePing();
            };

            _serverTimer.Start();
        }

        #region Mode and navigation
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

                RefreshActiveModule();
            }
        }

        public bool IsMenuOpen => Mode == OverlayMode.Menu;

        public bool IsEditing => Mode == OverlayMode.Editing;

        /// <summary>
        /// Whether the overlay is taking input, as opposed to letting it through to the game
        /// </summary>
        public bool IsInteractive => Mode != OverlayMode.Hud;

        public OverlayCategory SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (!SetProperty(ref _selectedCategory, value))
                    return;

                foreach (OverlayModule module in Modules)
                {
                    module.IsVisible = value switch
                    {
                        OverlayCategory.Hud => module.IsHudWidget,
                        OverlayCategory.Server => module.IsServerRelated,
                        _ => true
                    };
                }

                // picking a category always leads back to its cards
                _activeModule = null;
                OnActiveModuleChanged();
            }
        }

        /// <summary>
        /// The module whose options are open, if any
        /// </summary>
        public OverlayModule? ActiveModule
        {
            get => _activeModule;
            set
            {
                if (_activeModule == value)
                    return;

                _activeModule = value;
                OnActiveModuleChanged();
            }
        }

        public bool ShowModules => SelectedCategory != OverlayCategory.Settings && ActiveModule is null;

        public bool ShowSettings => SelectedCategory == OverlayCategory.Settings;

        public bool ShowOptions => ActiveModule is not null;

        /// <summary>
        /// Explains why the module whose options are open has nothing to show, if that is the case
        /// </summary>
        public string ActiveModuleNote
        {
            get
            {
                if (ActiveModule is null || !ActiveModule.IsServerRelated)
                    return string.Empty;

                if (_activityWatcher is null)
                    return NeedsActivityTracking;

                if (ActiveModule.Kind == OverlayModuleKind.ServerInfo && !RegionEnabled)
                    return "Looking up the server's region is turned off in the launcher settings, so only the details below can be shown.";

                return string.Empty;
            }
        }

        /// <summary>
        /// Which of the dock's items the menu is currently showing
        /// </summary>
        public OverlayDockItem ActiveDockItem
        {
            get
            {
                if (SelectedCategory == OverlayCategory.Settings)
                    return OverlayDockItem.Settings;

                return ActiveModule?.Kind switch
                {
                    OverlayModuleKind.Friends => OverlayDockItem.Friends,
                    OverlayModuleKind.ServerInfo => OverlayDockItem.Server,
                    _ => OverlayDockItem.Mods
                };
            }
        }

        private void OpenDockItem(OverlayDockItem item)
        {
            if (item == OverlayDockItem.Settings)
            {
                SelectedCategory = OverlayCategory.Settings;
                return;
            }

            // modules live under the cards, so that going back from one ends up there
            SelectedCategory = OverlayCategory.All;

            ActiveModule = item switch
            {
                OverlayDockItem.Friends => Modules.First(x => x.Kind == OverlayModuleKind.Friends),
                OverlayDockItem.Server => Modules.First(x => x.Kind == OverlayModuleKind.ServerInfo),
                _ => null
            };
        }

        private void OnActiveModuleChanged()
        {
            OnPropertyChanged(nameof(ActiveModule));
            OnPropertyChanged(nameof(ActiveDockItem));
            OnPropertyChanged(nameof(ActiveModuleNote));
            OnPropertyChanged(nameof(ShowModules));
            OnPropertyChanged(nameof(ShowSettings));
            OnPropertyChanged(nameof(ShowOptions));

            RefreshActiveModule();
        }

        /// <summary>
        /// The lists are only fetched once someone is looking at them
        /// </summary>
        private void RefreshActiveModule()
        {
            if (!IsMenuOpen || ActiveModule is null || !ActiveModule.IsEnabled)
                return;

            // each of these reports its own failures
            _ = ActiveModule.Kind switch
            {
                OverlayModuleKind.Badges => Badges.Refresh(),
                OverlayModuleKind.Friends => Friends.Refresh(),
                _ => Task.CompletedTask
            };
        }
        #endregion

        #region Profiles
        public IReadOnlyList<string> ProfileNames => Config.Profiles.Select(x => x.Name).ToList();

        public string SelectedProfile
        {
            get => Config.ActiveProfile;
            set
            {
                // a list box pushes null while its items are being swapped out
                if (value is null || value == Config.ActiveProfile)
                    return;

                Config.ActiveProfile = value;

                LoadProfile();
                Save();
            }
        }

        /// <summary>
        /// The profile in use, which holds where each HUD widget goes
        /// </summary>
        public SolarOverlayProfile Profile => _profile;

        private void LoadProfile()
        {
            _profile = Config.Profiles.FirstOrDefault(x => x.Name == Config.ActiveProfile) ?? Config.Profiles[0];
            Config.ActiveProfile = _profile.Name;

            _isLoadingProfile = true;

            foreach (OverlayModule module in Modules)
            {
                module.IsEnabled = module.Kind switch
                {
                    OverlayModuleKind.Keystrokes => _profile.Keystrokes.Enabled,
                    OverlayModuleKind.Ping => _profile.Ping.Enabled,
                    OverlayModuleKind.ServerInfo => _profile.ServerInfo.Enabled,
                    OverlayModuleKind.Badges => _profile.BadgesEnabled,
                    _ => _profile.FriendsEnabled
                };
            }

            _isLoadingProfile = false;

            OnPropertyChanged(nameof(SelectedProfile));
            OnPropertyChanged(nameof(ShowKeystrokes));
            OnPropertyChanged(nameof(ShowPing));
            OnPropertyChanged(nameof(ShowServerInfo));
            OnPropertyChanged(nameof(ShowMouseButtons));
            OnPropertyChanged(nameof(ColorPingByLatency));
            OnPropertyChanged(nameof(PingQuality));
            OnPropertyChanged(nameof(ShowServerUptime));
            OnPropertyChanged(nameof(ShowJobId));
            OnPropertyChanged(nameof(ShowServerAddress));

            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        private void Module_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_isLoadingProfile || e.PropertyName != nameof(OverlayModule.IsEnabled) || sender is not OverlayModule module)
                return;

            switch (module.Kind)
            {
                case OverlayModuleKind.Keystrokes:
                    _profile.Keystrokes.Enabled = module.IsEnabled;
                    OnPropertyChanged(nameof(ShowKeystrokes));
                    break;

                case OverlayModuleKind.Ping:
                    _profile.Ping.Enabled = module.IsEnabled;
                    OnPropertyChanged(nameof(ShowPing));
                    break;

                case OverlayModuleKind.ServerInfo:
                    _profile.ServerInfo.Enabled = module.IsEnabled;
                    OnPropertyChanged(nameof(ShowServerInfo));
                    break;

                case OverlayModuleKind.Badges:
                    _profile.BadgesEnabled = module.IsEnabled;
                    break;

                case OverlayModuleKind.Friends:
                    _profile.FriendsEnabled = module.IsEnabled;
                    break;
            }

            Save();

            if (module == ActiveModule)
                RefreshActiveModule();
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
        /// Writes the overlay's configuration, including where the HUD widgets are, to disk
        /// </summary>
        public void Save() => App.OverlaySettings.Save();
        #endregion

        #region HUD widgets
        public bool ShowKeystrokes => _profile.Keystrokes.Enabled;

        // these two have nothing to say outside of a server, but still have to be there to be dragged around

        public bool ShowPing => _profile.Ping.Enabled && (IsInServer || IsEditing);

        public bool ShowServerInfo => _profile.ServerInfo.Enabled && (IsInServer || IsEditing);

        public bool ShowMouseButtons
        {
            get => _profile.ShowMouseButtons;
            set
            {
                _profile.ShowMouseButtons = value;
                OnPropertyChanged(nameof(ShowMouseButtons));
                Save();
            }
        }

        public bool ColorPingByLatency
        {
            get => _profile.ColorPingByLatency;
            set
            {
                _profile.ColorPingByLatency = value;
                OnPropertyChanged(nameof(ColorPingByLatency));
                OnPropertyChanged(nameof(PingQuality));
                Save();
            }
        }

        public bool ShowServerUptime
        {
            get => _profile.ShowServerUptime;
            set
            {
                _profile.ShowServerUptime = value;
                OnPropertyChanged(nameof(ShowServerUptime));
                Save();
            }
        }

        public bool ShowJobId
        {
            get => _profile.ShowJobId;
            set
            {
                _profile.ShowJobId = value;
                OnPropertyChanged(nameof(ShowJobId));
                Save();
            }
        }

        public bool ShowServerAddress
        {
            get => _profile.ShowServerAddress;
            set
            {
                _profile.ShowServerAddress = value;
                OnPropertyChanged(nameof(ShowServerAddress));
                Save();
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
            }
        }

        public string PingText => _ping is null ? NoData : $"{_ping} ms";

        public PingQuality PingQuality
        {
            get
            {
                if (_ping is null || !ColorPingByLatency)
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

        /// <summary>
        /// Opens the Roblox website in the user's own browser. The overlay has no browser of its own.
        /// </summary>
        private void OpenBrowser()
        {
            const string LOG_IDENT = "OverlayViewModel::OpenBrowser";

            try
            {
                Utilities.ShellExecute($"https://www.{RobloxInterfaces.Deployment.RobloxDomain}/home");

                CloseMenuRequested?.Invoke(false);
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to open the browser");
                App.Logger.WriteException(LOG_IDENT, ex);
            }
        }

        public void Dispose()
        {
            _serverTimer.Stop();
            _serverService?.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
