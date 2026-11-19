using System.Globalization;
using System.Net;
using System.Text;
using DeskNest.Core;
using Xunit;

namespace DeskNest.Tests;

public sealed class WeatherServiceTests
{
    [Fact]
    public async Task ParsesCityResultsAndRequestsForecastForTheSelectedCoordinates()
    {
        using var handler = new WeatherHandler();
        using var client = new HttpClient(handler);
        var service = new WeatherService(client);
        var city = Assert.Single(await service.SearchAsync(" 香港 ", CancellationToken.None));
        Assert.Equal("香港", city.Label);
        Assert.Equal("geocoding-api.open-meteo.com", handler.Address!.Host);
        Assert.Contains("name=香港", Uri.UnescapeDataString(handler.Address.Query));

        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var current = await service.ReadAsync(city, CancellationToken.None);
            Assert.Equal("api.open-meteo.com", handler.Address!.Host);
            Assert.Contains("latitude=22.28&longitude=114.16", handler.Address.Query);
            Assert.Equal(new WeatherReading(24.2, 26.1, 2, 20, 27), current);
            Assert.Equal("多云", current.Summary);
        }
        finally { CultureInfo.CurrentCulture = previousCulture; }
    }

    [Fact]
    public async Task HandlesEmptySearchAndRejectsIncompleteCurrentWeather()
    {
        using var handler = new WeatherHandler { Empty = true };
        using var client = new HttpClient(handler);
        var service = new WeatherService(client);
        Assert.Empty(await service.SearchAsync("无结果", CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            service.ReadAsync(new WeatherLocation("香港", 22.28, 114.16), CancellationToken.None));
    }

    sealed class WeatherHandler : HttpMessageHandler
    {
        public Uri? Address { get; private set; }
        public bool Empty { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Address = request.RequestUri;
            var json = Empty ? "{}" : Address!.Host == "geocoding-api.open-meteo.com"
                ? """{"results":[{"name":"香港","latitude":22.28,"longitude":114.16,"country":"香港"},{"name":"缺少坐标"}]}"""
                : """{"current":{"temperature_2m":24.2,"apparent_temperature":26.1,"weather_code":2},"daily":{"temperature_2m_min":[20],"temperature_2m_max":[27]}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
