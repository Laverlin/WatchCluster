using System.Diagnostics;
using System.Globalization;
using IB.WatchCluster.Abstract.Entity.WatchFace;
using IB.WatchCluster.ServiceHost.Entity;
using IB.WatchCluster.ServiceHost.Infrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text.Json;
using IB.WatchCluster.Abstract.Entity;

namespace IB.WatchCluster.ServiceHost.Services;

public class AzureMapService : IRequestHandler<LocationInfo>
{
    private readonly ILogger<AzureMapService> _logger;
    private readonly HttpClient _httpClient;
    private readonly AzureMapConfiguration _azureMapConfig;
    private readonly OtelMetrics _metrics;
    private static readonly MemoryCache MemoryCache = new (new MemoryCacheOptions());

    /// <summary>
    /// Need to store lat/lon in cache
    /// </summary>
    private class LocationCache
    {
        public LocationInfo LocationInfo { get; init; } = default!;
        public decimal Latitude { get; init; }
        public decimal Longitude { get; init; }
    }

    /// <summary>
    /// Need to store the source of data internally for statistics and monitoring
    /// </summary>
    private class LocationInfoInternal
    {
        public LocationInfo LocationInfo { get; init; } = null!;

        public bool IsFromCache { get; init; }
    }

    /// <summary>
    /// Service class to get location data
    /// </summary>
    /// <param name="logger"></param>
    /// <param name="virtualEarthConfig"></param>
    /// <param name="httpClient"></param>
    /// <param name="metrics"></param>
    public AzureMapService(
        ILogger<AzureMapService> logger,
        AzureMapConfiguration azureMapConfiguration,
        HttpClient httpClient,
        OtelMetrics metrics)
    {
        _logger = logger;
        _httpClient = httpClient;
        _azureMapConfig = azureMapConfiguration;
        _metrics = metrics;
    }

    /// <summary>
    /// Get location data
    /// </summary>
    /// <param name="watchRequest">incoming parameters</param>
    public async Task<LocationInfo> ProcessAsync(WatchRequest? watchRequest)
    {
        var sourceKind = DataSourceKind.Empty;
        var locationInfo = new LocationInfo();
        Stopwatch processTimer = new ();
        try
        {
            processTimer.Start();
            if (watchRequest is not { Lat: { }, Lon: { } })
                return locationInfo;

            var locationInfoInternal = await RequestLocationNameCached(
                watchRequest.DeviceId, watchRequest.Lat.Value, watchRequest.Lon.Value);
            locationInfo = locationInfoInternal.LocationInfo;
            sourceKind = locationInfoInternal.IsFromCache ? DataSourceKind.Cache : DataSourceKind.Remote;
            return locationInfo;
        }
        finally
        {
            processTimer.Stop();
            _metrics.SetProcessingDuration(
                processTimer.ElapsedMilliseconds, sourceKind, locationInfo.RequestStatus.StatusCode, "AzureMap");
            _metrics.IncreaseProcessedCounter(sourceKind, locationInfo.RequestStatus.StatusCode, "AzureMap");
        }
    }

    /// <summary>
    /// Trying to get data from cache and request the real code if not
    /// </summary>
    /// <param name="deviceId"></param>
    /// <param name="lat"></param>
    /// <param name="lon"></param>
    /// <returns></returns>
    private async Task<LocationInfoInternal> RequestLocationNameCached(string deviceId, decimal lat, decimal lon)
    {
        var cacheKey = $"loc-{deviceId}";
        if (MemoryCache.TryGetValue(cacheKey, out LocationCache locationCache))
        {
            if (locationCache.Latitude == lat && locationCache.Longitude == lon)
                return new LocationInfoInternal
                {
                    LocationInfo = new LocationInfo(
                        locationCache.LocationInfo.CityName,
                        locationCache.LocationInfo.LocalityName,
                        locationCache.LocationInfo.CountryName,
                        locationCache.LocationInfo.CountryCode), 
                    IsFromCache = true
                };
            MemoryCache.Remove(cacheKey);
        }

        var locationInfo = await RequestLocationName(lat, lon);
        if (locationInfo.RequestStatus.StatusCode == RequestStatusCode.Ok)
            MemoryCache.Set(
                cacheKey,
                new LocationCache { LocationInfo = locationInfo, Latitude = lat, Longitude = lon },
                TimeSpan.FromHours(24));

        _metrics.SetMemoryCacheGauge(MemoryCache.Count);
        return new LocationInfoInternal { LocationInfo = locationInfo, IsFromCache = false };
    }

    /// <summary>
    /// Request LocationName on VirtualEarth
    /// </summary>
    /// <param name="lat">Latitude</param>
    /// <param name="lon">Longitude</param>
    /// <returns>Location Name info <see cref="LocationInfo"/></returns>
    public async Task<LocationInfo> RequestLocationName(decimal lat, decimal lon)
    {
        var requestUrl = string.Format(
            _azureMapConfig.UrlTemplate, 
            lon.ToString("G", CultureInfo.InvariantCulture), 
            lat.ToString("G", CultureInfo.InvariantCulture), 
            _azureMapConfig.AuthKey);
        using var response = await _httpClient.GetAsync(requestUrl);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(response.StatusCode == HttpStatusCode.Unauthorized
                ? $"Unauthorized access to AzureMap"
                : $"Error virtualearth request, status: {response.StatusCode}");
            return new LocationInfo { RequestStatus = new RequestStatus(response.StatusCode) };
        }

        await using var content = await response.Content.ReadAsStreamAsync();
        using var document = await JsonDocument.ParseAsync(content);
        var features = document.RootElement.GetProperty("features");

        if (features.GetArrayLength() == 0)
            return new LocationInfo { RequestStatus = new RequestStatus(RequestStatusCode.Ok) };
        
        var resource = features[0].GetProperty("properties");

        string locality;
        var localityName = "";
        var region = "";
        var countryCode = "";
        var address = resource.GetProperty("address");
        if (address.TryGetProperty("locality", out var localityElement))
        {
            localityName = localityElement.GetString() ?? "";
            locality = $"{localityName}, ";
        }
        else if (address.TryGetProperty("adminDistricts", out var districtElement))
        {
            localityName = districtElement[0].GetString() ?? "";
            locality = $"{localityName}, ";
        }
        else
            locality = "";
        if (address.TryGetProperty("countryRegion", out var regionElement))
        {
            if (regionElement.TryGetProperty("name", out var regionNameElement))
                region = regionNameElement.GetString();
            if (regionElement.TryGetProperty("ISO", out var regionIsoElement))
                countryCode = CountryCodeConverter.ToAlpha3(regionIsoElement.GetString());
        }

        _logger.LogDebug($"AzureMap location: {locality}{region} ({countryCode})");
        return new LocationInfo($"{locality}{region}", localityName, region ?? "", countryCode);
    }
}