using System.ComponentModel.DataAnnotations;

namespace IB.WatchCluster.Api.Entity.Configuration
{
    /// <summary>
    /// Watch API configuration setting
    /// </summary>
    public class ApiConfiguration
    {
        /// <summary>
        /// Location service url template
        /// </summary>
        [Required]
        public string OpenTelemetryCollectorUrl { get; set; } = default!;

        /// <summary>
        /// How many requests one Device ID may make in 24 hours.
        /// Garmin wakes a watch face at most every 5 minutes, so a real watch can't send more than 288.
        /// </summary>
        [Range(1, int.MaxValue)]
        public int DeviceDailyLimit { get; set; } = 300;

        /// <summary>
        /// Base URL of the YAS data api
        /// </summary>
        public string YasStorageApiUrl { get; set; } = default!;

        public int RefreshInterval { get; set; } = 40;

    }
}
