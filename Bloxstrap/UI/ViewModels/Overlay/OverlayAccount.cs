using Bloxstrap.Integrations;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    /// <summary>
    /// Works out which Roblox account the overlay is showing data for
    /// </summary>
    internal static class OverlayAccount
    {
        private static long _userId;

        /// <summary>
        /// Makes sure the Roblox session cookie is loaded, if the user has allowed access to it
        /// </summary>
        public static async Task<bool> EnsureSignedIn()
        {
            if (!App.Settings.Prop.AllowCookieAccess)
                return false;

            if (!App.Cookies.Loaded)
                await App.Cookies.LoadCookies();

            return App.Cookies.Loaded;
        }

        /// <summary>
        /// Gets the id of the account that is playing: taken from the Roblox log once a game has been joined,
        /// otherwise from the Roblox session if access to it is allowed.
        /// </summary>
        /// <returns>0 if the account could not be determined</returns>
        public static async Task<long> GetUserId(ActivityWatcher? activityWatcher)
        {
            long loggedUserId = activityWatcher?.Data.UserId ?? 0;

            if (loggedUserId != 0)
                _userId = loggedUserId;

            if (_userId == 0 && await EnsureSignedIn())
                _userId = (await App.Cookies.GetAuthenticated())?.Id ?? 0;

            return _userId;
        }
    }
}
