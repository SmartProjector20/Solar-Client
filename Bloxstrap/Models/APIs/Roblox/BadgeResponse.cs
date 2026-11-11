namespace Bloxstrap.Models.APIs.Roblox
{
    /// <summary>
    /// A page of badges.roblox.com/v1/universes/{universeId}/badges
    /// </summary>
    public class BadgePageResponse
    {
        [JsonPropertyName("nextPageCursor")]
        public string? NextPageCursor { get; set; }

        [JsonPropertyName("data")]
        public List<BadgeResponse> Data { get; set; } = new();
    }

    public class BadgeResponse
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("displayName")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("displayDescription")]
        public string? DisplayDescription { get; set; }

        [JsonPropertyName("statistics")]
        public BadgeStatistics? Statistics { get; set; }
    }

    public class BadgeStatistics
    {
        /// <summary>
        /// Fraction (0 to 1) of recent visitors who earned the badge
        /// </summary>
        [JsonPropertyName("winRatePercentage")]
        public double WinRatePercentage { get; set; }
    }

    /// <summary>
    /// An entry of badges.roblox.com/v1/users/{userId}/badges/awarded-dates
    /// </summary>
    public class BadgeAwardedDate
    {
        [JsonPropertyName("badgeId")]
        public long BadgeId { get; set; }
    }
}
