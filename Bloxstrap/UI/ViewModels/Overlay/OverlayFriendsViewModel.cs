using System.Collections.ObjectModel;
using System.Windows.Input;

using CommunityToolkit.Mvvm.Input;

using Bloxstrap.Models.RobloxApi;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    public class OverlayFriend
    {
        public string DisplayName { get; init; } = string.Empty;

        public string Username { get; init; } = string.Empty;

        public string StatusText { get; init; } = string.Empty;

        /// <summary>
        /// One of the <see cref="UserPresence"/> type constants
        /// </summary>
        public int PresenceType { get; init; }

        public string? AvatarUrl { get; init; }

        public long? PlaceId { get; init; }

        public string? JobId { get; init; }

        public bool CanJoin => PresenceType == UserPresence.InGame && PlaceId is not null && !string.IsNullOrEmpty(JobId);
    }

    public class OverlayFriendsViewModel : NotifyPropertyChangedViewModel
    {
        private const int PresenceBatchSize = 50;
        private const int UsersBatchSize = 100;
        private const int ThumbnailBatchSize = 100;

        private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(20);

        private DateTime _lastRefresh;
        private bool _isLoading;
        private string _status = string.Empty;

        public ObservableCollection<OverlayFriend> Friends { get; } = new();

        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        /// <summary>
        /// Shown in place of the list when there is nothing to list
        /// </summary>
        public string Status
        {
            get => _status;
            private set => SetProperty(ref _status, value);
        }

        public ICommand RefreshCommand { get; }

        public ICommand JoinCommand { get; }

        /// <summary>
        /// Raised once a join has been started, at which point the hub is in the way
        /// </summary>
        public event EventHandler? JoinStarted;

        public OverlayFriendsViewModel()
        {
            RefreshCommand = new AsyncRelayCommand(() => Refresh(true));
            JoinCommand = new RelayCommand<OverlayFriend>(Join);
        }

        /// <summary>
        /// Must be called from the UI thread
        /// </summary>
        public async Task Refresh(bool force = false)
        {
            const string LOG_IDENT = "OverlayFriendsViewModel::Refresh";

            if (IsLoading || (!force && DateTime.UtcNow - _lastRefresh < RefreshInterval))
                return;

            IsLoading = true;

            try
            {
                if (!await OverlayAccount.EnsureSignedIn())
                {
                    Friends.Clear();

                    Status = App.Settings.Prop.AllowCookieAccess
                        ? "Couldn't sign in with your Roblox session. Make sure you're logged in to Roblox, then try again."
                        : $"To see your friends, turn on \"{Strings.Menu_Bootstrapper_AllowCookieAccess_Title}\" in the launcher settings.";

                    return;
                }

                long userId = (await App.Cookies.GetAuthenticated())?.Id ?? 0;

                if (userId == 0)
                {
                    Friends.Clear();
                    Status = "Couldn't sign in with your Roblox session. Make sure you're logged in to Roblox, then try again.";
                    return;
                }

                List<OverlayFriend> friends = await FetchOnlineFriends(userId);

                Friends.Clear();

                foreach (OverlayFriend friend in friends)
                    Friends.Add(friend);

                Status = friends.Count == 0 ? "None of your friends are online right now." : string.Empty;

                _lastRefresh = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to load friends");
                App.Logger.WriteException(LOG_IDENT, ex);

                Friends.Clear();
                Status = "Couldn't load your friends. Try again in a moment.";
            }
            finally
            {
                IsLoading = false;
            }
        }

        private static async Task<List<OverlayFriend>> FetchOnlineFriends(long userId)
        {
            var friendList = await Http.AuthGetJson<ApiArrayResponse<GetUserResponse>>(UrlBuilder.BuildApiUrl("friends", $"v1/users/{userId}/friends"));

            Dictionary<long, GetUserResponse> users = friendList.Data.ToDictionary(x => x.Id);

            var online = new List<UserPresence>();

            foreach (long[] batch in users.Keys.Chunk(PresenceBatchSize))
            {
                var response = await PostJson<UserPresenceResponse>(UrlBuilder.BuildApiUrl("presence", "v1/presence/users"), new { userIds = batch }, true);

                online.AddRange(response.UserPresences.Where(x => x.Type != UserPresence.Offline));
            }

            // the friends list no longer carries names, so they have to be looked up separately
            long[] unnamed = online.Select(x => x.UserId).Where(id => !users.TryGetValue(id, out var user) || string.IsNullOrEmpty(user.Name)).ToArray();

            foreach (long[] batch in unnamed.Chunk(UsersBatchSize))
            {
                var response = await PostJson<ApiArrayResponse<GetUserResponse>>(UrlBuilder.BuildApiUrl("users", "v1/users"), new { userIds = batch, excludeBannedUsers = false }, false);

                foreach (GetUserResponse user in response.Data)
                    users[user.Id] = user;
            }

            Dictionary<long, string?> avatars = await FetchAvatars(online.Select(x => x.UserId));

            return online
                .Select(presence =>
                {
                    users.TryGetValue(presence.UserId, out GetUserResponse? user);

                    string username = user?.Name ?? string.Empty;

                    return new OverlayFriend
                    {
                        Username = username,
                        DisplayName = string.IsNullOrEmpty(user?.DisplayName) ? username : user.DisplayName,
                        PresenceType = presence.Type,
                        StatusText = GetStatusText(presence),
                        AvatarUrl = avatars.GetValueOrDefault(presence.UserId),
                        PlaceId = presence.PlaceId,
                        JobId = presence.GameId
                    };
                })
                .OrderBy(x => x.PresenceType switch { UserPresence.InGame => 0, UserPresence.InStudio => 1, _ => 2 })
                .ThenBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static string GetStatusText(UserPresence presence) => presence.Type switch
        {
            UserPresence.InGame => string.IsNullOrEmpty(presence.LastLocation) ? "In an experience" : presence.LastLocation,
            UserPresence.InStudio => "In Studio",
            _ => "Online"
        };

        /// <summary>
        /// Avatars are a nicety, so failing to load them doesn't fail the whole refresh
        /// </summary>
        private static async Task<Dictionary<long, string?>> FetchAvatars(IEnumerable<long> userIds)
        {
            const string LOG_IDENT = "OverlayFriendsViewModel::FetchAvatars";

            var avatars = new Dictionary<long, string?>();

            try
            {
                foreach (long[] batch in userIds.Chunk(ThumbnailBatchSize))
                {
                    var requests = batch.Select(id => new ThumbnailRequest { TargetId = (ulong)id, Type = "AvatarHeadShot", Size = "150x150" }).ToList();

                    string?[] urls = await Thumbnails.GetThumbnailUrlsAsync(requests, CancellationToken.None);

                    for (int i = 0; i < batch.Length; i++)
                        avatars[batch[i]] = urls[i];
                }
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to load avatars");
                App.Logger.WriteException(LOG_IDENT, ex);
            }

            return avatars;
        }

        private static async Task<T> PostJson<T>(Uri url, object payload, bool authenticated)
        {
            string json = JsonSerializer.Serialize(payload);
            string? csrfToken = null;

            while (true)
            {
                var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };

                if (csrfToken is not null)
                    request.Headers.Add("x-csrf-token", csrfToken);

                using HttpResponseMessage response = authenticated ? await App.Cookies.AuthRequest(request) : await App.HttpClient.SendAsync(request);

                // Roblox may reject an authenticated POST once, handing out a token that has to be sent back
                if (response.StatusCode == HttpStatusCode.Forbidden && csrfToken is null && response.Headers.TryGetValues("x-csrf-token", out var tokens))
                {
                    csrfToken = tokens.First();
                    continue;
                }

                response.EnsureSuccessStatusCode();

                return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync())!;
            }
        }

        private void Join(OverlayFriend? friend)
        {
            const string LOG_IDENT = "OverlayFriendsViewModel::Join";

            if (friend is null || !friend.CanJoin)
                return;

            App.Logger.WriteLine(LOG_IDENT, $"Joining {friend.Username} in {friend.PlaceId}/{friend.JobId}");

            try
            {
                // goes through the launcher rather than straight to Roblox, so that the new session gets a watcher (and overlay) too
                Process.Start(Paths.Process, $"roblox://experiences/start?placeId={friend.PlaceId}&gameInstanceId={friend.JobId}");

                JoinStarted?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                App.Logger.WriteException(LOG_IDENT, ex);
                Status = "Couldn't start Roblox to join that server.";
            }
        }
    }
}
