using IB.WatchCluster.Abstract.Entity.WatchFace;
using IB.WatchCluster.ServiceHost.Entity;
using IB.WatchCluster.ServiceHost.Infrastructure;
using IB.WatchCluster.ServiceHost.Services;
using Microsoft.Extensions.Logging;
using Moq;
using Moq.Contrib.HttpClient;
using System;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace IB.WatchCluster.XUnitTest.UnitTests.HostTest;

public class AppleWeatherKitTest
{
    private const decimal Lat = 48.20849M;
    private const decimal Lon = 16.37208M;

    private const string UrlTemplate =
        "https://weatherkit.apple.com/api/v1/weather/en-UK/{0}/{1}?dataSets=currentWeather,forecastHourly,forecastDaily&timezone={2}";

    private const string CurrentWeather =
        "\"currentWeather\":{\"asOf\":\"2026-12-20T13:00:00Z\",\"conditionCode\":\"Cloudy\",\"daylight\":true," +
        "\"humidity\":0.81,\"pressure\":1021.5,\"temperature\":3.4,\"windSpeed\":18.0}";

    private const string ForecastHourly =
        "\"forecastHourly\":{\"hours\":[{\"forecastStart\":\"2026-12-20T13:00:00Z\",\"precipitationChance\":0.3}]}";

    private const string ForecastDaily =
        "\"forecastDaily\":{\"days\":[" +
        "{\"forecastStart\":\"2026-12-19T23:00:00Z\",\"forecastEnd\":\"2026-12-20T23:00:00Z\",\"temperatureMax\":5.2,\"temperatureMin\":-1.7}," +
        "{\"forecastStart\":\"2026-12-20T23:00:00Z\",\"forecastEnd\":\"2026-12-21T23:00:00Z\",\"temperatureMax\":7.9,\"temperatureMin\":0.4}]}";

    private static (WeatherService service, Mock<HttpMessageHandler> handler) CreateService(string response)
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.SetupAnyRequest().ReturnsResponse(response, "application/json");

        var service = new WeatherService(
            new Mock<ILogger<WeatherService>>().Object,
            handler.CreateClient(),
            new WeatherConfiguration { AppleDarkSkyUrlTemplate = UrlTemplate, AppleDarkSkyKey = "test-key" },
            new Mock<OtelMetrics>("", "", "").Object);

        return (service, handler);
    }

    [Fact]
    public async Task OnSuccessShouldReturnCurrentWeatherAndDailyHighLow()
    {
        var (service, _) = CreateService($"{{{CurrentWeather},{ForecastHourly},{ForecastDaily}}}");

        var result = await service.RequestAppleDarkSky(Lat, Lon);

        Assert.Equal(RequestStatusCode.Ok, result.RequestStatus.StatusCode);
        Assert.Equal("cloudy", result.Icon);
        Assert.Equal(3.4M, result.Temperature);
        Assert.Equal(0.3M, result.PrecipProbability);
        Assert.Equal(5.2M, result.TemperatureHigh);
        Assert.Equal(-1.7M, result.TemperatureLow);
    }

    [Fact]
    public async Task ShouldRequestDailyForecastInTimezoneOfCoordinates()
    {
        var (service, handler) = CreateService($"{{{CurrentWeather},{ForecastHourly},{ForecastDaily}}}");

        await service.RequestAppleDarkSky(Lat, Lon);

        handler.VerifyRequest(
            r => Uri.UnescapeDataString(r.RequestUri!.Query).Contains("timezone=Europe/Vienna"),
            Times.Once());
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"forecastDaily\":{\"days\":[]}")]
    [InlineData(",\"forecastDaily\":{\"days\":[{\"forecastStart\":\"2026-12-19T23:00:00Z\"}]}")]
    public async Task WhenDailyForecastMissingShouldReturnCurrentWeatherWithNullHighLow(string forecastDaily)
    {
        var (service, _) = CreateService($"{{{CurrentWeather},{ForecastHourly}{forecastDaily}}}");

        var result = await service.RequestAppleDarkSky(Lat, Lon);

        Assert.Equal(RequestStatusCode.Ok, result.RequestStatus.StatusCode);
        Assert.Equal(3.4M, result.Temperature);
        Assert.Null(result.TemperatureHigh);
        Assert.Null(result.TemperatureLow);
    }
}
