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
        public string ActiveProfile { get; set; } = "Default";

        public List<SolarOverlayProfile> Profiles { get; set; } = new()
        {
            new() { Name = "Default" },
            new()
            {
                Name = "PvP",
                ServerInfo = new() { Enabled = false, Y = 177 },
                BadgesEnabled = false,
                FriendsEnabled = false
            },
            new()
            {
                Name = "Chill",
                Keystrokes = new() { Enabled = false },
                Ping = new() { Y = 5 },
                ServerInfo = new() { Y = 45 },
                ShowServerUptime = true
            }
        };
    }

    public class SolarOverlayProfile
    {
        public string Name { get; set; } = string.Empty;

        // by default the widgets are stacked in the top left corner

        public SolarHudWidget Keystrokes { get; set; } = new();

        public SolarHudWidget Ping { get; set; } = new() { Y = 137 };

        public SolarHudWidget ServerInfo { get; set; } = new() { Y = 177 };

        public bool BadgesEnabled { get; set; } = true;

        public bool FriendsEnabled { get; set; } = true;

        public bool ShowMouseButtons { get; set; } = true;

        public bool ColorPingByLatency { get; set; } = true;

        public bool ShowServerUptime { get; set; } = false;

        public bool ShowJobId { get; set; } = false;

        public bool ShowServerAddress { get; set; } = false;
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
}
