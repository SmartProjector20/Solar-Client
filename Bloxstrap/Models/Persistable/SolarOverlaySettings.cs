namespace Bloxstrap.Models.Persistable
{
    /// <summary>
    /// Everything that is configured from within the Solar overlay itself.
    /// </summary>
    /// <remarks>
    /// This is kept apart from <see cref="Settings"/> because the overlay runs in the watcher process, which saves this
    /// while Roblox is running. If it saved Settings.json, it would write its stale copy over anything changed in the
    /// launcher's settings window in the meantime.
    /// </remarks>
    public class SolarOverlaySettings
    {
        public const double MinUiScale = 0.75;
        public const double MaxUiScale = 1.5;

        public const double MinGlassOpacity = 0.3;
        public const double MaxGlassOpacity = 1;

        public string ActiveProfile { get; set; } = "Default";

        public List<SolarOverlayProfile> Profiles { get; set; } = new()
        {
            new() { Name = "Default" },
            new()
            {
                Name = "PvP",
                Keystrokes = new() { ShowCps = true },
                ServerInfo = new() { Enabled = false, Y = 218 }
            },
            new()
            {
                Name = "Chill",
                Keystrokes = new() { Enabled = false },
                Ping = new() { Y = 5 },
                ServerInfo = new() { Y = 45, ShowUptimeAndJobId = true }
            }
        };

        /// <summary>
        /// Size of the menu (the floating windows and the dock) relative to normal, from 0.75 to 1.5
        /// </summary>
        public double UiScale { get; set; } = 1;

        public SolarGlassMode GlassMode { get; set; } = SolarGlassMode.Static;

        /// <summary>
        /// How much the glass hides what's behind it, from 0.3 to 1
        /// </summary>
        public double GlassOpacity { get; set; } = 0.72;

        public SolarDockState Dock { get; set; } = new();

        /// <summary>
        /// The floating windows, by their id
        /// </summary>
        public Dictionary<string, SolarPanelState> Panels { get; set; } = new();
    }

    public enum SolarGlassMode
    {
        /// <summary>
        /// A tinted, see-through backing drawn by the overlay itself
        /// </summary>
        Static,

        /// <summary>
        /// The game is blurred behind the glass, by Windows
        /// </summary>
        Acrylic
    }

    /// <summary>
    /// Where a floating window is and whether it's showing
    /// </summary>
    public class SolarPanelState
    {
        public bool IsOpen { get; set; }

        /// <summary>
        /// Whether the window stays on screen, faded, once the menu is closed
        /// </summary>
        public bool IsPinned { get; set; }

        /// <summary>
        /// Position within the menu, in its own (unscaled) units. Null until the window has been placed.
        /// </summary>
        public double? X { get; set; }

        public double? Y { get; set; }

        /// <summary>
        /// Zero until the window has been given a size
        /// </summary>
        public double Width { get; set; }

        public double Height { get; set; }
    }

    public class SolarDockState
    {
        /// <summary>
        /// Whether the dock can be moved and resized, rather than sitting along the bottom of the screen
        /// </summary>
        public bool IsFree { get; set; }

        public double? X { get; set; }

        public double? Y { get; set; }

        /// <summary>
        /// Zero for the default size
        /// </summary>
        public double Width { get; set; }

        public double Height { get; set; }
    }

    public class SolarOverlayProfile
    {
        public string Name { get; set; } = string.Empty;

        // by default the widgets are stacked in the top left corner

        public SolarKeystrokesWidget Keystrokes { get; set; } = new();

        public SolarPingWidget Ping { get; set; } = new() { Y = 178 };

        public SolarServerInfoWidget ServerInfo { get; set; } = new() { Y = 218 };
    }

    /// <summary>
    /// A widget on the HUD and where the user has put it
    /// </summary>
    public class SolarHudWidget
    {
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Distance from the left edge of the game, or from the right edge if <see cref="AnchorRight"/>, in device independent pixels
        /// </summary>
        public double X { get; set; } = 5;

        /// <summary>
        /// Distance from the top edge of the game, or from the bottom edge if <see cref="AnchorBottom"/>, in device independent pixels
        /// </summary>
        public double Y { get; set; } = 5;

        // a widget is tied to whichever edges it was dropped nearest to, so that it stays put when the game is resized

        public bool AnchorRight { get; set; }

        public bool AnchorBottom { get; set; }
    }

    public class SolarKeystrokesWidget : SolarHudWidget
    {
        /// <summary>
        /// Only the WASD keys, without the space bar and the mouse buttons
        /// </summary>
        public bool CompactMode { get; set; }

        /// <summary>
        /// Clicks per second of each mouse button
        /// </summary>
        public bool ShowCps { get; set; }

        /// <summary>
        /// Opacity of the keys' backing, from 0 to 1
        /// </summary>
        public double BackgroundOpacity { get; set; } = 0.65;

        /// <summary>
        /// Id of the colour a key lights up in while held, one of <see cref="Bloxstrap.UI.ViewModels.Overlay.KeystrokeHighlight"/>'s
        /// </summary>
        public string Highlight { get; set; } = "Solar";
    }

    public class SolarPingWidget : SolarHudWidget
    {
        /// <summary>
        /// Green, amber or red by latency
        /// </summary>
        public bool DynamicPingColor { get; set; } = true;
    }

    public class SolarServerInfoWidget : SolarHudWidget
    {
        public bool ShowCountryFlag { get; set; } = true;

        public bool ShowUptimeAndJobId { get; set; }
    }
}
