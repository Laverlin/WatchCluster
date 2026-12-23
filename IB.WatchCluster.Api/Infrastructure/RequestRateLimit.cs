using System.Net;
using IB.WatchCluster.Abstract.Entity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Caching.Memory;


namespace IB.WatchCluster.Api.Infrastructure;

/// <summary>
/// Throttling attribute.
/// Prevent to request more that one request per "Second" from one "KeyField" client 
/// KeyField could be in a query string or action parameter.
/// Optionally refuses requests without the key and applies the daily quota
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class RequestRateLimit : ActionFilterAttribute
{
    private static readonly MemoryCache MemoryCache = new(new MemoryCacheOptions());
    private readonly ILogger<RequestRateLimit> _logger;
    private readonly OtelMetrics _otelMetrics;
    private readonly DailyQuota _dailyQuota;

    /// <summary>
    /// The number of seconds during that subsequent requests from the same source will be prevented
    /// </summary>
    public int Seconds { get; set; }

    /// <summary>
    /// The name of the field to unique identify the request source
    /// </summary>
    public string KeyField { get; set; } = default!;

    /// <summary>
    /// Refuse requests where the key field is missing or blank
    /// </summary>
    public bool IsKeyRequired { get; set; }

    /// <summary>
    /// Apply the daily quota to the key field
    /// </summary>
    public bool HasDailyLimit { get; set; }

    public RequestRateLimit(ILogger<RequestRateLimit> logger, OtelMetrics otelMetrics, DailyQuota dailyQuota)
    {
        _dailyQuota = dailyQuota;
        _logger = logger;
        _otelMetrics = otelMetrics;
    }

    /// <summary>
    /// Actual execution
    /// </summary>
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        base.OnActionExecuting(context);
            
        string keyValue = string.Empty;
        if (context.ActionArguments.ContainsKey(KeyField))
            keyValue = context.ActionArguments[KeyField]?.ToString() ?? string.Empty;
        else if (context.HttpContext.Request.Query.TryGetValue(KeyField, out var queryValues))
            keyValue = queryValues.FirstOrDefault() ?? string.Empty; // the same value the model binder takes
        if (string.IsNullOrWhiteSpace(keyValue))
        {
            if (IsKeyRequired)
            {
                Reject(context, HttpStatusCode.BadRequest, "missing-key", $"Query parameter '{KeyField}' is required");
                _logger.LogInformation("Request without {KeyField} refused", KeyField);
            }
            return;
        }

        string path = context.HttpContext.Request.Path;
        string memoryCacheKey = $"device-key:{keyValue}-{path}";
        _logger.LogDebug("@{memoryCacheKey}", memoryCacheKey);
        
        if (MemoryCache.TryGetValue(memoryCacheKey, out bool _))
        {
            RejectTooMany(context, "throttle", TimeSpan.FromSeconds(Seconds));
            _logger.LogWarning("Too many requests from @{KeyValue}", keyValue);
        }
        else
        {
            var cacheEntryOptions = new MemoryCacheEntryOptions()
                .SetAbsoluteExpiration(TimeSpan.FromSeconds(Seconds));
            MemoryCache.Set(memoryCacheKey, true, cacheEntryOptions);

            if (HasDailyLimit && !_dailyQuota.TryConsume(keyValue, out var retryAfter))
            {
                RejectTooMany(context, "daily-limit", retryAfter);
                _logger.LogWarning("Daily limit exceeded by @{KeyValue}", keyValue);
            }
        }

        _otelMetrics.SetMemoryCacheGauge(MemoryCache.Count);
    }

    private void RejectTooMany(ActionExecutingContext context, string reason, TimeSpan retryAfter)
    {
        var seconds = (int)Math.Ceiling(retryAfter.TotalSeconds);
        context.HttpContext.Response.Headers["Retry-After"] = seconds.ToString();
        Reject(context, HttpStatusCode.TooManyRequests, reason, $"Too many requests, retry after {seconds}");
    }

    private void Reject(ActionExecutingContext context, HttpStatusCode statusCode, string reason, string description)
    {
        context.Result = new ObjectResult(
            new ErrorResponse { StatusCode = (int)statusCode, Description = description })
        {
            StatusCode = (int)statusCode
        };
        _otelMetrics.IncrementRejectedCounter(reason, KeyField);
    }
}
