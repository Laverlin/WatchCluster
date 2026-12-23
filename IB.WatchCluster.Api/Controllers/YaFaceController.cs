using IB.WatchCluster.Abstract.Entity;
using IB.WatchCluster.Abstract.Entity.WatchFace;
using IB.WatchCluster.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Confluent.Kafka;
using IB.WatchCluster.Api.Services;
using System.Diagnostics;
using IB.WatchCluster.Abstract.Kafka;
using IB.WatchCluster.Api.Entity.Configuration;

namespace IB.WatchCluster.Api.Controllers;

/// <summary>
/// Controller for the watch face requests
/// </summary>
[ApiController]
[Produces("application/json")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiVersion("1.0", Deprecated = true), ApiVersion("2.0")]
public class YaFaceController : Controller
{
    private readonly ILogger<YaFaceController> _logger;
    private readonly CollectorHandler _collectorHandler;
    private readonly OtelMetrics _otelMetrics;
    private readonly IKafkaBroker _kafkaBroker;
    private readonly Stopwatch _processTimer = new ();
    private bool _isProduced = false;
    private bool _isCollected = false;
    private readonly ApiConfiguration _apiConfiguration;

    public YaFaceController(
        ILogger<YaFaceController> logger,
        OtelMetrics otelMetrics,
        IKafkaBroker kafkaBroker,
        CollectorHandler collectorHandler,
        ApiConfiguration apiConfiguration)
    {
        _apiConfiguration = apiConfiguration;
        _logger = logger;
        _collectorHandler = collectorHandler;
        _otelMetrics = otelMetrics;
        _kafkaBroker = kafkaBroker;
    }

    /// <summary>
    /// Process request from the watchface and returns all requested data.
    /// Open to anyone who sends a Device ID, see docs/adr/0001-open-watchface-api-keyed-by-device-id.md
    /// </summary>
    /// <param name="watchRequest">watchface data</param>
    /// <returns>weather, location and exchange rate info</returns>
    [HttpGet(Name = "WatchRequest"), MapToApiVersion("2.0")]
    [ProducesResponseType(typeof(WatchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status429TooManyRequests)]
    [RequestRateFactory(KeyField = "did", Seconds = 5, IsKeyRequired = true, HasDailyLimit = true)]
    [TelemetryActivity("WatchRequestProcessing")]
    public async Task<ActionResult<WatchResponse>> Get([FromQuery] WatchRequest watchRequest)
    {
        try
        {
            // Set the stage
            //
            var requestId = Request.HttpContext.TraceIdentifier;
            watchRequest.RequestId = requestId;
            
            // Produce a message to process
            //
            await ProduceMessage(requestId, Activity.Current?.Id ?? "", watchRequest);

            // Wait for the result of processing
            //
            var watchResponse = await CollectResult(requestId);
            
            _logger.LogDebug(
                new EventId(105, "WatchRequest"), "{@WatchRequest}, {@WatchResponse}, {@DeviceId}, {@CityName}",
                watchRequest, watchResponse, watchRequest.DeviceId, watchResponse.LocationInfo.CityName);
            return watchResponse;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Request processing error, {@WatchFaceRequest}", watchRequest);
            throw;
        }
        finally
        {
            CleanupCounters();
        }
    }

    /// <summary>
    /// Produce a message to process request
    /// </summary>
    /// <exception cref="ApiException"></exception>
    private async Task ProduceMessage(string key, string activityId, WatchRequest watchRequest)
    {
        _otelMetrics.IncrementActiveMessages();
        _processTimer.Start();

        var result = await _kafkaBroker.ProduceRequestAsync(key, activityId, watchRequest);
        if (result.Status == PersistenceStatus.Persisted)
            _isProduced = true;
        else
            throw new ApiException(503, "Server Error: Unable deliver message to the queue");
    }

    private async Task<WatchResponse> CollectResult(string requestId)
    {
        var watchResponse = await _collectorHandler.GetCollectedMessages(requestId);
        if (watchResponse.RequestId != requestId)
        {
            _logger
                .LogError("Request {@requestId} is lost, got {@messageRequestId}", requestId, watchResponse.RequestId);
            throw new ApiException(503, "Server Error: temporarily unable to process request");
        }
        _isCollected = true;
        watchResponse.RefInterval = _apiConfiguration.RefreshInterval;
        
        return watchResponse;
    }

    private void CleanupCounters()
    {
        if (_processTimer.IsRunning)
        {
            _processTimer.Stop();
            _otelMetrics.SetMessageDuration(_processTimer.ElapsedMilliseconds);
        }
        _otelMetrics.DecrementActiveMessages();
        if (_isProduced)
            _otelMetrics.IncrementMessageCounter(new[]
            {
                new KeyValuePair<string, object?>("is-received", _isCollected),
            });
    }
}