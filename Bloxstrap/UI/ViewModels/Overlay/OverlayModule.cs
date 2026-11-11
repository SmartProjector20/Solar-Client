using Wpf.Ui.Common;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    public enum OverlayModuleKind
    {
        Keystrokes,
        Ping,
        ServerInfo,
        Badges,
        Friends
    }

    /// <summary>
    /// A feature of the overlay that can be switched on and off, shown as a card in the menu
    /// </summary>
    public class OverlayModule : NotifyPropertyChangedViewModel
    {
        private bool _isEnabled;
        private bool _isVisible = true;

        public OverlayModuleKind Kind { get; init; }

        public string Name { get; init; } = string.Empty;

        public SymbolRegular Icon { get; init; }

        /// <summary>
        /// Whether this puts a widget on the HUD
        /// </summary>
        public bool IsHudWidget { get; init; }

        /// <summary>
        /// Whether this is about the server being played on
        /// </summary>
        public bool IsServerRelated { get; init; }

        public bool IsEnabled
        {
            get => _isEnabled;
            set => SetProperty(ref _isEnabled, value);
        }

        /// <summary>
        /// Whether the card passes the category filter
        /// </summary>
        public bool IsVisible
        {
            get => _isVisible;
            set => SetProperty(ref _isVisible, value);
        }
    }
}
