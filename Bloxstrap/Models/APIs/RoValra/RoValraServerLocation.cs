using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Bloxstrap.Models.APIs.RoValra
{
    public class RoValraServerLocation
    {
        [JsonPropertyName("city")]
        public string City { get; set; } = null!;

        [JsonPropertyName("country_name")]
        public string Country { get; set; } = null!;

        /// <summary>
        /// ISO 3166-1 alpha-2 code, e.g. "DE"
        /// </summary>
        [JsonPropertyName("country_code")]
        public string? CountryCode { get; set; }

        [JsonPropertyName("region")]
        public string Region { get; set; } = null!;
    }
}
