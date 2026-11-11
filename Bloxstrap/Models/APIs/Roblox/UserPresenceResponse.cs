namespace Bloxstrap.Models.APIs.Roblox
{
    /// <summary>
    /// Response of presence.roblox.com/v1/presence/users
    /// </summary>
    public class UserPresenceResponse
    {
        [JsonPropertyName("userPresences")]
        public List<UserPresence> UserPresences { get; set; } = new();
    }

    public class UserPresence
    {
        public const int Offline = 0;
        public const int Online = 1;
        public const int InGame = 2;
        public const int InStudio = 3;

        [JsonPropertyName("userId")]
        public long UserId { get; set; }

        [JsonPropertyName("userPresenceType")]
        public int Type { get; set; }

        /// <summary>
        /// Name of the experience the user is in. Empty when hidden by the user's privacy settings.
        /// </summary>
        [JsonPropertyName("lastLocation")]
        public string? LastLocation { get; set; }

        [JsonPropertyName("placeId")]
        public long? PlaceId { get; set; }

        /// <summary>
        /// The job id of the server the user is in
        /// </summary>
        [JsonPropertyName("gameId")]
        public string? GameId { get; set; }
    }
}
