using Bloxstrap.Models.APIs;
using Bloxstrap.Models.APIs.RoValra;

namespace Bloxstrap.Integrations
{
    /// <summary>
    /// Tracks which game server the client is connected to and resolves where it is hosted.
    /// </summary>
    /// <remarks>
    /// The server's IP address comes from the activity watcher, which tails the newest Roblox log file
    /// in %localappdata%\Roblox\logs and already accounts for UDMUX-proxied servers.
    /// </remarks>
    public class RoValraService : IDisposable
    {
        private static readonly Dictionary<string, ServerRegion> _regionCache = new();

        private readonly ActivityWatcher _activityWatcher;

        private readonly bool _resolveRegion;

        /// <summary>
        /// IP address of the current game server, or null when not in a game
        /// </summary>
        public string? ServerAddress { get; private set; }

        /// <summary>
        /// Location of the current game server, or null when not in a game or not resolved (yet)
        /// </summary>
        public ServerRegion? Region { get; private set; }

        /// <summary>
        /// Whether a lookup of the current server's location is in flight
        /// </summary>
        public bool IsResolving { get; private set; }

        /// <summary>
        /// Raised when <see cref="ServerAddress"/> or <see cref="Region"/> change. May be raised from any thread.
        /// </summary>
        public event EventHandler? Changed;

        /// <param name="resolveRegion">Whether the server's address may be sent to a geolocation service</param>
        public RoValraService(ActivityWatcher activityWatcher, bool resolveRegion)
        {
            _activityWatcher = activityWatcher;
            _resolveRegion = resolveRegion;

            _activityWatcher.OnGameJoin += OnGameJoin;
            _activityWatcher.OnGameLeave += OnGameLeave;

            if (_activityWatcher.InGame)
                OnGameJoin(this, EventArgs.Empty);
        }

        private async void OnGameJoin(object? sender, EventArgs e)
        {
            ActivityData data = _activityWatcher.Data;
            string? address = data.MachineAddressValid ? data.MachineAddress : null;

            bool resolve = address is not null && _resolveRegion;

            ServerAddress = address;
            Region = null;
            IsResolving = resolve;
            Changed?.Invoke(this, EventArgs.Empty);

            if (!resolve)
                return;

            ServerRegion? region = await QueryRegion(address!);

            // the player may have moved on while the query was in flight
            if (ServerAddress != address)
                return;

            Region = region;
            IsResolving = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void OnGameLeave(object? sender, EventArgs e)
        {
            ServerAddress = null;
            Region = null;
            IsResolving = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Looks up where a server is hosted, via RoValra with ipinfo.io as a fallback
        /// </summary>
        /// <returns>null if the location could not be determined</returns>
        public static async Task<ServerRegion?> QueryRegion(string address)
        {
            const string LOG_IDENT = "RoValraService::QueryRegion";

            lock (_regionCache)
            {
                if (_regionCache.TryGetValue(address, out ServerRegion? cached))
                    return cached;
            }

            ServerRegion? region = null;

            try
            {
                var response = await Http.GetJson<RoValraGeolocation>(new Uri($"https://apis.rovalra.com/v1/geolocation?ip={address}"));

                if (response.Location is not null)
                {
                    region = new ServerRegion
                    {
                        City = response.Location.City ?? string.Empty,
                        Country = response.Location.Country ?? string.Empty,
                        CountryCode = response.Location.CountryCode ?? string.Empty
                    };
                }
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, $"RoValra lookup failed for {address}, falling back to ipinfo.io");
                App.Logger.WriteException(LOG_IDENT, ex);
            }

            if (region is null)
            {
                try
                {
                    var response = await Http.GetJson<IPInfoResponse>(new Uri($"https://ipinfo.io/{address}/json"));

                    if (!string.IsNullOrEmpty(response.Country))
                    {
                        region = new ServerRegion
                        {
                            City = response.City ?? string.Empty,
                            Country = GetCountryName(response.Country),
                            CountryCode = response.Country
                        };
                    }
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine(LOG_IDENT, $"ipinfo.io lookup failed for {address}");
                    App.Logger.WriteException(LOG_IDENT, ex);
                }
            }

            if (region is not null)
            {
                lock (_regionCache)
                    _regionCache[address] = region;
            }

            return region;
        }

        private static string GetCountryName(string countryCode)
        {
            try
            {
                return new RegionInfo(countryCode).EnglishName;
            }
            catch (ArgumentException)
            {
                return countryCode;
            }
        }

        public void Dispose()
        {
            _activityWatcher.OnGameJoin -= OnGameJoin;
            _activityWatcher.OnGameLeave -= OnGameLeave;

            GC.SuppressFinalize(this);
        }
    }
}
