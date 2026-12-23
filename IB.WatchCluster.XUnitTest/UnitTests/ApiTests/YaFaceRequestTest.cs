using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Confluent.Kafka;
using IB.WatchCluster.Abstract.Entity.WatchFace;
using IB.WatchCluster.Abstract.Kafka;
using IB.WatchCluster.Api.Controllers;
using IB.WatchCluster.Api.Entity.Configuration;
using IB.WatchCluster.Api.Infrastructure;
using IB.WatchCluster.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace IB.WatchCluster.XUnitTest.UnitTests.ApiTests;

/// <summary>
/// Watch face requests through the MVC pipeline: routing, model binding and filters
/// </summary>
public class YaFaceRequestTest
{
    private const string Url = "/api/v2/YAFace";
    private readonly Mock<IKafkaBroker> _kafkaBroker = new();

    private HttpClient CreateClient(int dailyLimit = 300)
    {
        string requestId = "";
        _kafkaBroker
            .Setup(m => m.ProduceRequestAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<WatchRequest>()))
            .Callback<string, string, WatchRequest>((key, _, _) => requestId = key)
            .ReturnsAsync(new DeliveryResult<string, string> { Status = PersistenceStatus.Persisted });
        var collector = new Mock<CollectorHandler>();
        collector
            .Setup(m => m.GetCollectedMessages(It.IsAny<string>()))
            .ReturnsAsync(() => new WatchResponse { RequestId = requestId, LocationInfo = new LocationInfo() });

        var server = new TestServer(new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddControllers().AddApplicationPart(typeof(YaFaceController).Assembly);
                services.AddApiVersioning(options => options.DefaultApiVersion = new ApiVersion(1, 0));
                services.AddScoped<RequestRateLimit>();
                services.AddSingleton(new System.Diagnostics.ActivitySource("test"));
                services.AddSingleton(new DailyQuota(dailyLimit));
                services.AddSingleton(new OtelMetrics("test"));
                services.AddSingleton(new ApiConfiguration());
                services.AddSingleton(_kafkaBroker.Object);
                services.AddSingleton(collector.Object);
            })
            .Configure(app => app.UseRouting().UseEndpoints(e => e.MapControllers())));
        return server.CreateClient();
    }

    private static string NewDeviceId() => Guid.NewGuid().ToString("N");

    private void VerifyProduced(Times times) => _kafkaBroker.Verify(
        m => m.ProduceRequestAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<WatchRequest>()), times);

    [Theory]
    [InlineData("")]
    [InlineData("&apiToken=")]
    [InlineData("&apiToken=any-old-or-wrong-token")]
    public async Task ShouldIgnoreApiToken(string tokenParameter)
    {
        var response = await CreateClient().GetAsync($"{Url}?did={NewDeviceId()}{tokenParameter}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?apiToken=token&lat=1&lon=2")]
    [InlineData("?did=")]
    [InlineData("?did=%20%20")]
    [InlineData("?did=&did=second")]
    public async Task ShouldRefuseRequestWithoutDeviceId(string query)
    {
        var response = await CreateClient().GetAsync(Url + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(400, body.GetProperty("statusCode").GetInt32());
        Assert.Contains("did", body.GetProperty("description").GetString());
        VerifyProduced(Times.Never());
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("null")]
    public async Task ShouldAcceptPlaceholderDeviceId(string deviceId)
    {
        var response = await CreateClient().GetAsync($"{Url}?did={deviceId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ShouldThrottleSameDevice()
    {
        var client = CreateClient();
        var url = $"{Url}?did={NewDeviceId()}";

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode);
        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(5), response.Headers.RetryAfter!.Delta);
        VerifyProduced(Times.Once());
    }

    [Fact]
    public async Task ShouldRefuseDeviceOverDailyLimit()
    {
        // The zero limit reaches the quota on the first request, without waiting for the throttle
        //
        var response = await CreateClient(dailyLimit: 0).GetAsync($"{Url}?did={NewDeviceId()}");

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.InRange(response.Headers.RetryAfter!.Delta!.Value, TimeSpan.FromHours(23), TimeSpan.FromHours(24));
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(429, body.GetProperty("statusCode").GetInt32());
        VerifyProduced(Times.Never());
    }
}
