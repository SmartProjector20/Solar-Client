using SymbolRegular = Wpf.Ui.Common.SymbolRegular;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    public enum OverlayModuleKind
    {
        Keystrokes,
        Ping,
        ServerInfo
    }

    /// <summary>
    /// A HUD mod: a widget that can be switched on and off and has settings of its own
    /// </summary>
    public class OverlayModule : NotifyPropertyChangedViewModel
    {
        private bool _isEnabled;
        private bool _isExpanded;

        public OverlayModuleKind Kind { get; init; }

        public string Name { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public SymbolRegular Icon { get; init; }

        public bool IsEnabled
        {
            get => _isEnabled;
            set => SetProperty(ref _isEnabled, value);
        }

        /// <summary>
        /// Whether its settings are showing
        /// </summary>
        public bool IsExpanded
        {
            get => _isExpanded;
            set => SetProperty(ref _isExpanded, value);
        }
    }
}
