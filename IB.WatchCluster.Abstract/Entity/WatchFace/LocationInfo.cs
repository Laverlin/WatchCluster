using LinqToDB.Mapping;
using System.Text.Json.Serialization;

namespace IB.WatchCluster.Abstract.Entity.WatchFace
{
    /// <summary>
    /// Name of the location based on given coordinates
    /// </summary>
    [Table("CityInfo")]
    public class LocationInfo: IHandlerResult
    {
        public LocationInfo() { }

        /// <summary>
        /// Once we have a city, the request was successful
        /// </summary>
        /// <param name="cityName">City name in given location</param>
        public LocationInfo(string cityName)
        {
            CityName = cityName;
            RequestStatus = new RequestStatus(RequestStatusCode.Ok);
        }

        /// <summary>
        /// Successful request with the location split into its parts
        /// </summary>
        /// <param name="cityName">Display name, "locality, country"</param>
        /// <param name="localityName">Locality only</param>
        /// <param name="countryName">Country name only</param>
        /// <param name="countryCode">ISO 3166-1 alpha-3 country code</param>
        public LocationInfo(string cityName, string localityName, string countryName, string countryCode)
            : this(cityName)
        {
            LocalityName = localityName;
            CountryName = countryName;
            CountryCode = countryCode;
        }

        /// <summary>
        /// Unique requestId
        /// </summary>
        [PrimaryKey]
        [Column("requestid")]
        public string RequestId { get; set; }

        /// <summary>
        /// Legacy display name of the location: "locality, country" (e.g. "Berlin, Germany").
        /// Kept unchanged for existing clients; new clients should use
        /// <see cref="LocalityName"/>, <see cref="CountryName"/> and <see cref="CountryCode"/>.
        /// </summary>
        [JsonPropertyName("cityName")]
        [Column("CityName")]
        public string CityName { get; set; }

        /// <summary>
        /// Most specific named place below country level: city, or town, village, suburb, county, state
        /// (e.g. "Berlin"). Empty if unknown.
        /// </summary>
        [JsonPropertyName("localityName")]
        public string LocalityName { get; set; } = string.Empty;

        /// <summary>
        /// Full name of the country (e.g. "Germany"). Empty if unknown.
        /// </summary>
        [JsonPropertyName("countryName")]
        public string CountryName { get; set; } = string.Empty;

        /// <summary>
        /// ISO 3166-1 alpha-3 country code, uppercase (e.g. "DEU").
        /// Empty if unknown or the place has no officially assigned code.
        /// </summary>
        [JsonPropertyName("countryCode")]
        public string CountryCode { get; set; } = string.Empty;

        /// <summary>
        /// Status of request to the remote server
        /// </summary>
        [JsonPropertyName("status")]
        public RequestStatus RequestStatus { get; set; } = new();
    }
}
