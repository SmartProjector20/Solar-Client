using System.Windows.Input;
using System.Windows.Media;

using CommunityToolkit.Mvvm.Input;

using SymbolRegular = Wpf.Ui.Common.SymbolRegular;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    /// <summary>
    /// Something in the menu that can be dragged around and resized: a floating window, or the dock
    /// </summary>
    public interface IOverlayFrame
    {
        double X { get; set; }

        double Y { get; set; }

        double Width { get; set; }

        double Height { get; set; }

        double MinWidth { get; }

        double MinHeight { get; }

        /// <summary>
        /// Called once a drag or resize is over, to keep where the frame ended up
        /// </summary>
        void Commit();
    }

    /// <summary>
    /// One of the floating windows the dock opens
    /// </summary>
    public class OverlayPanelViewModel : NotifyPropertyChangedViewModel, IOverlayFrame
    {
        private readonly SolarPanelState _state;
        private readonly Action _save;

        private bool _isShown;
        private bool _isGhost;
        private int _zIndex;

        public string Id { get; }

        public string Title { get; }

        public SymbolRegular Icon { get; }

        public double DefaultWidth { get; }

        public double DefaultHeight { get; }

        public double MinWidth { get; init; } = 300;

        public double MinHeight { get; init; } = 220;

        /// <summary>
        /// Raised when the window is opened, so that it can be placed and its contents loaded
        /// </summary>
        public event EventHandler? Opened;

        public ICommand CloseCommand { get; }

        public ICommand TogglePinCommand { get; }

        public OverlayPanelViewModel(string id, string title, SymbolRegular icon, double defaultWidth, double defaultHeight, SolarOverlaySettings config, Action save)
        {
            Id = id;
            Title = title;
            Icon = icon;
            DefaultWidth = defaultWidth;
            DefaultHeight = defaultHeight;

            if (!config.Panels.TryGetValue(id, out SolarPanelState? state))
            {
                state = new SolarPanelState();
                config.Panels[id] = state;
            }

            _state = state;
            _save = save;

            if (_state.Width <= 0 || _state.Height <= 0)
            {
                _state.Width = defaultWidth;
                _state.Height = defaultHeight;
            }

            CloseCommand = new RelayCommand(() => IsOpen = false);
            TogglePinCommand = new RelayCommand(() => IsPinned = !IsPinned);
        }

        public bool IsOpen
        {
            get => _state.IsOpen;
            set
            {
                if (_state.IsOpen == value)
                    return;

                _state.IsOpen = value;
                OnPropertyChanged(nameof(IsOpen));
                _save();

                if (value)
                    Opened?.Invoke(this, EventArgs.Empty);
            }
        }

        public bool IsPinned
        {
            get => _state.IsPinned;
            set
            {
                if (_state.IsPinned == value)
                    return;

                _state.IsPinned = value;
                OnPropertyChanged(nameof(IsPinned));
                _save();
            }
        }

        /// <summary>
        /// Whether the window has ever been given a position. Until it is, it's centred when opened.
        /// </summary>
        public bool IsPlaced => _state.X is not null && _state.Y is not null;

        public double X
        {
            get => _state.X ?? 0;
            set
            {
                _state.X = value;
                OnPropertyChanged(nameof(X));
            }
        }

        public double Y
        {
            get => _state.Y ?? 0;
            set
            {
                _state.Y = value;
                OnPropertyChanged(nameof(Y));
            }
        }

        public double Width
        {
            get => _state.Width;
            set
            {
                _state.Width = value;
                OnPropertyChanged(nameof(Width));
            }
        }

        public double Height
        {
            get => _state.Height;
            set
            {
                _state.Height = value;
                OnPropertyChanged(nameof(Height));
            }
        }

        /// <summary>
        /// Whether the window is on screen right now, which depends on the overlay's mode as well as on <see cref="IsOpen"/>
        /// </summary>
        public bool IsShown
        {
            get => _isShown;
            set => SetProperty(ref _isShown, value);
        }

        /// <summary>
        /// Shown faded and out of the way, as a pinned window is while playing
        /// </summary>
        public bool IsGhost
        {
            get => _isGhost;
            set => SetProperty(ref _isGhost, value);
        }

        public int ZIndex
        {
            get => _zIndex;
            set => SetProperty(ref _zIndex, value);
        }

        public void Commit() => _save();
    }

    /// <summary>
    /// The bar of buttons that opens the floating windows
    /// </summary>
    /// <remarks>
    /// Normally it sits centred along the bottom of the screen at its default size. Once freed, it goes wherever it
    /// was dragged and is as big as it was made; that is remembered separately, so docking it again loses nothing.
    /// </remarks>
    public class OverlayDockViewModel : NotifyPropertyChangedViewModel, IOverlayFrame
    {
        // fits the six buttons in a row
        public const double DefaultWidth = 404;
        public const double DefaultHeight = 72;

        private readonly SolarDockState _state;
        private readonly Action _save;

        // where the dock goes while it isn't free, worked out from the size of the screen
        private double _dockedX;
        private double _dockedY;

        public OverlayDockViewModel(SolarDockState state, Action save)
        {
            _state = state;
            _save = save;
        }

        public double MinWidth => 72;

        public double MinHeight => 64;

        /// <summary>
        /// Whether the dock can be moved and resized, rather than sitting along the bottom of the screen
        /// </summary>
        public bool IsFree
        {
            get => _state.IsFree;
            set
            {
                if (_state.IsFree == value)
                    return;

                // freed for the first time, it starts out from where it was
                if (value && (_state.X is null || _state.Y is null))
                {
                    _state.X = _dockedX;
                    _state.Y = _dockedY;
                }

                _state.IsFree = value;

                OnPropertyChanged(nameof(IsFree));
                OnPropertyChanged(nameof(X));
                OnPropertyChanged(nameof(Y));
                OnPropertyChanged(nameof(Width));
                OnPropertyChanged(nameof(Height));
                OnPropertyChanged(nameof(IsVertical));

                _save();
            }
        }

        public double X
        {
            get => IsFree ? _state.X ?? _dockedX : _dockedX;
            set
            {
                if (IsFree)
                    _state.X = value;
                else
                    _dockedX = value;

                OnPropertyChanged(nameof(X));
            }
        }

        public double Y
        {
            get => IsFree ? _state.Y ?? _dockedY : _dockedY;
            set
            {
                if (IsFree)
                    _state.Y = value;
                else
                    _dockedY = value;

                OnPropertyChanged(nameof(Y));
            }
        }

        public double Width
        {
            get => IsFree && _state.Width > 0 ? _state.Width : DefaultWidth;
            set
            {
                if (!IsFree)
                    return;

                _state.Width = value;
                OnPropertyChanged(nameof(Width));
                OnPropertyChanged(nameof(IsVertical));
            }
        }

        public double Height
        {
            get => IsFree && _state.Height > 0 ? _state.Height : DefaultHeight;
            set
            {
                if (!IsFree)
                    return;

                _state.Height = value;
                OnPropertyChanged(nameof(Height));
                OnPropertyChanged(nameof(IsVertical));
            }
        }

        /// <summary>
        /// A dock stretched taller than it is wide lays its buttons out in a column
        /// </summary>
        public bool IsVertical => Height > Width;

        /// <summary>
        /// Puts the dock back along the bottom of the screen, at its normal size, and forgets where it was moved to
        /// </summary>
        public void Reset()
        {
            _state.X = null;
            _state.Y = null;
            _state.Width = 0;
            _state.Height = 0;

            if (IsFree)
            {
                IsFree = false;
                return;
            }

            OnPropertyChanged(nameof(Width));
            OnPropertyChanged(nameof(Height));
            OnPropertyChanged(nameof(IsVertical));

            _save();
        }

        public void Commit() => _save();
    }

    /// <summary>
    /// A colour the keystrokes widget can light a held key up in
    /// </summary>
    public class KeystrokeHighlight
    {
        public string Id { get; }

        public string Name { get; }

        public Brush Fill { get; }

        /// <summary>
        /// The letter on a lit key, chosen to stand out against <see cref="Fill"/>
        /// </summary>
        public Brush Text { get; }

        private KeystrokeHighlight(string id, string name, string from, string to, string text)
        {
            Id = id;
            Name = name;

            var fill = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), 90);
            fill.Freeze();
            Fill = fill;

            var textBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(text));
            textBrush.Freeze();
            Text = textBrush;
        }

        public static IReadOnlyList<KeystrokeHighlight> All { get; } = new List<KeystrokeHighlight>
        {
            new("Solar", "Solar", "#FFFFD700", "#FFFF6B00", "#FF1F1500"),
            new("Ice", "Ice", "#FF8FDBFF", "#FF2F7BFF", "#FF04122B"),
            new("Mint", "Mint", "#FF9BFFC6", "#FF1DB954", "#FF032312"),
            new("Violet", "Violet", "#FFE2B8FF", "#FF8E44FF", "#FF1A0533"),
            new("Rose", "Rose", "#FFFFB3BA", "#FFFF3366", "#FF2E0610"),
            new("White", "White", "#FFFFFFFF", "#FFC9CED6", "#FF111318")
        };

        public static KeystrokeHighlight Get(string? id) => All.FirstOrDefault(x => x.Id == id) ?? All[0];
    }
}
