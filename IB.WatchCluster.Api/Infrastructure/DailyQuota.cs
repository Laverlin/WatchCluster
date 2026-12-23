using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;

namespace IB.WatchCluster.Api.Infrastructure;

/// <summary>
/// Counts requests per key within 24 hours from the first request of that key.
/// Counters live in memory: they reset on restart and are not shared between replicas
/// </summary>
public class DailyQuota
{
    // Callers can invent keys, so the number of tracked keys is capped.
    // When the cap is reached, new keys go uncounted until old ones are evicted
    //
    private const int MaxTrackedKeys = 100_000;
    private static readonly TimeSpan Window = TimeSpan.FromHours(24);

    private readonly int _limit;
    private readonly ISystemClock _clock;
    private readonly MemoryCache _counters;

    public DailyQuota(int limit, ISystemClock? clock = null)
    {
        _limit = limit;
        _clock = clock ?? new SystemClock();
        _counters = new MemoryCache(new MemoryCacheOptions { SizeLimit = MaxTrackedKeys, Clock = _clock });
    }

    /// <summary>
    /// Counts the request against the quota of the key
    /// </summary>
    /// <param name="key">request source</param>
    /// <param name="retryAfter">time until the quota is renewed, if it is exceeded</param>
    /// <returns>false if the quota is exceeded</returns>
    public bool TryConsume(string key, out TimeSpan retryAfter)
    {
        // Hashing keeps the size of an entry constant, whatever length the caller sends
        //
        var cacheKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var counter = _counters.GetOrCreate(cacheKey, entry =>
        {
            var resetAt = _clock.UtcNow + Window;
            entry.SetSize(1).SetAbsoluteExpiration(resetAt);
            return new Counter(resetAt);
        });

        if (counter.Increment() <= _limit)
        {
            retryAfter = TimeSpan.Zero;
            return true;
        }

        retryAfter = counter.ResetAt - _clock.UtcNow;
        return false;
    }

    private class Counter
    {
        private long _count;

        public Counter(DateTimeOffset resetAt) => ResetAt = resetAt;

        public DateTimeOffset ResetAt { get; }

        public long Increment() => Interlocked.Increment(ref _count);
    }
}
