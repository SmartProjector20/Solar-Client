using System.Collections.ObjectModel;
using System.Windows.Input;

using CommunityToolkit.Mvvm.Input;

using Bloxstrap.Integrations;

namespace Bloxstrap.UI.ViewModels.Overlay
{
    public class OverlayBadge
    {
        public string Name { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public string? IconUrl { get; init; }

        public bool IsEarned { get; init; }

        /// <summary>
        /// e.g. "12.5% of players earn this"
        /// </summary>
        public string RarityText { get; init; } = string.Empty;
    }

    public class OverlayBadgesViewModel : NotifyPropertyChangedViewModel
    {
        private const int PageSize = 100;
        private const int MaxPages = 3;
        private const int BatchSize = 100; // most ids the awarded dates and thumbnail APIs take per request

        private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(60);

        private readonly ActivityWatcher? _activityWatcher;

        private long _loadedUniverseId;
        private DateTime _lastRefresh;
        private bool _isLoading;
        private string _status = string.Empty;
        private bool _hasProgress;
        private double _progressPercent;
        private string _progressText = string.Empty;

        public ObservableCollection<OverlayBadge> Badges { get; } = new();

        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        public string Status
        {
            get => _status;
            private set => SetProperty(ref _status, value);
        }

        /// <summary>
        /// Whether it's known which of the badges the player has earned
        /// </summary>
        public bool HasProgress
        {
            get => _hasProgress;
            private set => SetProperty(ref _hasProgress, value);
        }

        /// <summary>
        /// 0 to 100
        /// </summary>
        public double ProgressPercent
        {
            get => _progressPercent;
            private set => SetProperty(ref _progressPercent, value);
        }

        public string ProgressText
        {
            get => _progressText;
            private set => SetProperty(ref _progressText, value);
        }

        public ICommand RefreshCommand { get; }

        public OverlayBadgesViewModel(ActivityWatcher? activityWatcher)
        {
            _activityWatcher = activityWatcher;

            RefreshCommand = new AsyncRelayCommand(() => Refresh(true));
        }

        /// <summary>
        /// Must be called from the UI thread
        /// </summary>
        public async Task Refresh(bool force = false)
        {
            const string LOG_IDENT = "OverlayBadgesViewModel::Refresh";

            if (IsLoading)
                return;

            if (_activityWatcher is null)
            {
                Status = "Badges need activity tracking, which is turned off in the launcher settings.";
                return;
            }

            long universeId = _activityWatcher.InGame ? _activityWatcher.Data.UniverseId : 0;

            if (universeId == 0)
            {
                Clear();
                Status = "Join an experience to see its badges.";
                return;
            }

            if (!force && universeId == _loadedUniverseId && DateTime.UtcNow - _lastRefresh < RefreshInterval)
                return;

            IsLoading = true;

            try
            {
                List<BadgeResponse> badges = await FetchBadges(universeId);
                List<long> badgeIds = badges.Select(x => x.Id).ToList();

                HashSet<long>? earned = await FetchEarned(badgeIds);
                Dictionary<long, string?> icons = await FetchIcons(badgeIds);

                Badges.Clear();

                foreach (BadgeResponse badge in badges)
                {
                    Badges.Add(new OverlayBadge
                    {
                        Name = badge.DisplayName ?? string.Empty,
                        Description = badge.DisplayDescription ?? string.Empty,
                        IconUrl = icons.GetValueOrDefault(badge.Id),
                        IsEarned = earned?.Contains(badge.Id) ?? false,
                        RarityText = badge.Statistics is null ? string.Empty : $"{badge.Statistics.WinRatePercentage:P1} of players earn this"
                    });
                }

                int earnedCount = Badges.Count(x => x.IsEarned);

                HasProgress = earned is not null && badges.Count > 0;
                ProgressPercent = badges.Count == 0 ? 0 : 100.0 * earnedCount / badges.Count;
                ProgressText = $"{earnedCount} of {badges.Count} earned ({ProgressPercent:F0}%)";

                if (badges.Count == 0)
                    Status = "This experience has no badges.";
                else if (earned is null)
                    Status = $"Couldn't check which badges you've earned. Turning on \"{Strings.Menu_Bootstrapper_AllowCookieAccess_Title}\" in the launcher settings may help.";
                else
                    Status = string.Empty;

                _loadedUniverseId = universeId;
                _lastRefresh = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, $"Failed to load badges for universe {universeId}");
                App.Logger.WriteException(LOG_IDENT, ex);

                Clear();
                Status = "Couldn't load this experience's badges. Try again in a moment.";
            }
            finally
            {
                IsLoading = false;
            }
        }

        private void Clear()
        {
            Badges.Clear();
            HasProgress = false;
            _loadedUniverseId = 0;
        }

        private static async Task<List<BadgeResponse>> FetchBadges(long universeId)
        {
            var badges = new List<BadgeResponse>();
            string? cursor = null;

            for (int page = 0; page < MaxPages; page++)
            {
                string path = $"v1/universes/{universeId}/badges?limit={PageSize}&sortOrder=Asc";

                if (cursor is not null)
                    path += $"&cursor={Uri.EscapeDataString(cursor)}";

                var response = await Http.GetJson<BadgePageResponse>(UrlBuilder.BuildApiUrl("badges", path));

                badges.AddRange(response.Data);
                cursor = response.NextPageCursor;

                if (string.IsNullOrEmpty(cursor))
                    break;
            }

            return badges;
        }

        /// <returns>null if it could not be determined which badges have been earned</returns>
        private async Task<HashSet<long>?> FetchEarned(List<long> badgeIds)
        {
            const string LOG_IDENT = "OverlayBadgesViewModel::FetchEarned";

            long userId = await OverlayAccount.GetUserId(_activityWatcher);

            if (userId == 0)
                return null;

            var earned = new HashSet<long>();

            try
            {
                foreach (long[] batch in badgeIds.Chunk(BatchSize))
                {
                    Uri url = UrlBuilder.BuildApiUrl("badges", $"v1/users/{userId}/badges/awarded-dates?badgeIds={string.Join(',', batch)}");

                    var response = App.Cookies.Loaded
                        ? await Http.AuthGetJson<ApiArrayResponse<BadgeAwardedDate>>(url)
                        : await Http.GetJson<ApiArrayResponse<BadgeAwardedDate>>(url);

                    foreach (BadgeAwardedDate awarded in response.Data)
                        earned.Add(awarded.BadgeId);
                }
            }
            catch (HttpRequestException ex)
            {
                // typically 403: the player's inventory isn't visible without being signed in
                App.Logger.WriteLine(LOG_IDENT, $"Failed to get awarded badges for user {userId}");
                App.Logger.WriteException(LOG_IDENT, ex);

                return null;
            }

            return earned;
        }

        /// <summary>
        /// Icons are a nicety, so failing to load them doesn't fail the whole refresh
        /// </summary>
        private static async Task<Dictionary<long, string?>> FetchIcons(List<long> badgeIds)
        {
            const string LOG_IDENT = "OverlayBadgesViewModel::FetchIcons";

            var icons = new Dictionary<long, string?>();

            try
            {
                foreach (long[] batch in badgeIds.Chunk(BatchSize))
                {
                    var requests = batch.Select(id => new ThumbnailRequest { TargetId = (ulong)id, Type = "BadgeIcon", Size = "150x150", IsCircular = false }).ToList();

                    string?[] urls = await Thumbnails.GetThumbnailUrlsAsync(requests, CancellationToken.None);

                    for (int i = 0; i < batch.Length; i++)
                        icons[batch[i]] = urls[i];
                }
            }
            catch (Exception ex)
            {
                App.Logger.WriteLine(LOG_IDENT, "Failed to load badge icons");
                App.Logger.WriteException(LOG_IDENT, ex);
            }

            return icons;
        }
    }
}
