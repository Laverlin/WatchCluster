using System;
using IB.WatchCluster.Api.Infrastructure;
using Microsoft.Extensions.Internal;
using Xunit;

namespace IB.WatchCluster.XUnitTest.UnitTests.ApiTests;

public class DailyQuotaTest
{
    private class FakeClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
    }

    [Fact]
    public void ShouldRefuseOnlyTheKeyOverTheLimit()
    {
        var quota = new DailyQuota(2, new FakeClock());

        Assert.True(quota.TryConsume("a", out _));
        Assert.True(quota.TryConsume("a", out _));
        Assert.False(quota.TryConsume("a", out _));
        Assert.True(quota.TryConsume("b", out _));
    }

    [Fact]
    public void ShouldRenew24HoursAfterTheFirstRequest()
    {
        var clock = new FakeClock();
        var quota = new DailyQuota(1, clock);
        Assert.True(quota.TryConsume("a", out _));

        clock.UtcNow += TimeSpan.FromHours(23);
        Assert.False(quota.TryConsume("a", out var retryAfter));
        Assert.Equal(TimeSpan.FromHours(1), retryAfter);

        clock.UtcNow += TimeSpan.FromHours(1);
        Assert.True(quota.TryConsume("a", out _));
    }
}
