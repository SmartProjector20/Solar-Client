namespace Bloxstrap.Models.Entities
{
    /// <summary>
    /// Where a Roblox game server is hosted
    /// </summary>
    public class ServerRegion
    {
        public string City { get; init; } = string.Empty;

        public string Country { get; init; } = string.Empty;

        /// <summary>
        /// ISO 3166-1 alpha-2 code, e.g. "DE". Empty if unknown.
        /// </summary>
        public string CountryCode { get; init; } = string.Empty;

        /// <summary>
        /// e.g. "Frankfurt am Main, Germany"
        /// </summary>
        public string DisplayName
        {
            get
            {
                if (string.IsNullOrEmpty(City) || City == Country)
                    return Country;

                if (string.IsNullOrEmpty(Country))
                    return City;

                return $"{City}, {Country}";
            }
        }

        /// <summary>
        /// Windows fonts have no glyphs for flag emoji, so the flag is shown as an image instead
        /// </summary>
        public string? FlagImageUrl => CountryCode.Length == 2 ? $"https://flagcdn.com/w40/{CountryCode.ToLowerInvariant()}.png" : null;
    }
}
