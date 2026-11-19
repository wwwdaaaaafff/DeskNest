using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace DeskNest.Core;

public sealed class WeatherService(HttpClient client)
{
    public async Task<IReadOnlyList<WeatherLocation>> SearchAsync(string query, CancellationToken cancellation)
    {
        var address = "https://geocoding-api.open-meteo.com/v1/search?language=zh&count=8&name=" +
            Uri.EscapeDataString(query.Trim());
        var response = await client.GetFromJsonAsync<SearchResponse>(address, cancellation).ConfigureAwait(false);
        return (response?.Results ?? [])
            .Where(place => place is { Name: not null, Latitude: not null, Longitude: not null })
            .Select(place => new WeatherLocation(place.Name!, place.Latitude!.Value, place.Longitude!.Value, place.Region, place.Country))
            .Where(place => place.IsValid).ToArray();
    }

    public async Task<WeatherReading> ReadAsync(WeatherLocation location, CancellationToken cancellation)
    {
        var address = string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={location.Latitude}&longitude={location.Longitude}&current=temperature_2m,apparent_temperature,weather_code&hourly=temperature_2m,weather_code&daily=temperature_2m_min,temperature_2m_max&timezone=auto&forecast_days=2");
        var response = await client.GetFromJsonAsync<ForecastResponse>(address, cancellation).ConfigureAwait(false);
        if (response?.Current is not { Temperature: double temperature, FeelsLike: double feelsLike, Code: int code })
            throw new InvalidDataException("天气服务未返回完整的当前天气。");
        var reading = new WeatherReading(temperature, feelsLike, code,
            response.Daily?.Low?.FirstOrDefault(), response.Daily?.High?.FirstOrDefault());
        if (response.Current.Time is not { } now ||
            response.Hourly is not { Times: { } times, Temperatures: { } temperatures, Codes: { } codes }) return reading;

        var hours = new List<WeatherHour>(6);
        int count = Math.Min(times.Length, Math.Min(temperatures.Length, codes.Length));
        for (int i = 0; i < count && hours.Count < 6; i++)
        {
            if (times[i] is { } time && time >= now && temperatures[i] is double value && codes[i] is int weatherCode)
                hours.Add(new WeatherHour(time, value, weatherCode));
        }
        return reading with { Hours = hours };
    }

    sealed record SearchResponse([property: JsonPropertyName("results")] LocationResult[]? Results);
    sealed record LocationResult(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("latitude")] double? Latitude,
        [property: JsonPropertyName("longitude")] double? Longitude,
        [property: JsonPropertyName("admin1")] string? Region,
        [property: JsonPropertyName("country")] string? Country);
    sealed record ForecastResponse(
        [property: JsonPropertyName("current")] CurrentConditions? Current,
        [property: JsonPropertyName("daily")] DailyConditions? Daily,
        [property: JsonPropertyName("hourly")] HourlyConditions? Hourly);
    sealed record CurrentConditions(
        [property: JsonPropertyName("temperature_2m")] double? Temperature,
        [property: JsonPropertyName("apparent_temperature")] double? FeelsLike,
        [property: JsonPropertyName("weather_code")] int? Code,
        [property: JsonPropertyName("time")] DateTime? Time);
    sealed record HourlyConditions(
        [property: JsonPropertyName("time")] DateTime?[]? Times,
        [property: JsonPropertyName("temperature_2m")] double?[]? Temperatures,
        [property: JsonPropertyName("weather_code")] int?[]? Codes);
    sealed record DailyConditions(
        [property: JsonPropertyName("temperature_2m_min")] double?[]? Low,
        [property: JsonPropertyName("temperature_2m_max")] double?[]? High);
}

public sealed record WeatherHour(DateTime Time, double Temperature, int Code);

public sealed record WeatherReading(double Temperature, double FeelsLike, int Code, double? Low, double? High)
{
    public IReadOnlyList<WeatherHour> Hours { get; init; } = [];

    public string Summary => Code switch
    {
        0 => "晴",
        1 => "晴间多云",
        2 => "多云",
        3 => "阴",
        45 or 48 => "雾",
        51 or 53 or 55 => "毛毛雨",
        56 or 57 or 66 or 67 => "冻雨",
        61 or 63 or 65 => "雨",
        71 or 73 or 75 or 77 => "雪",
        80 or 81 or 82 => "阵雨",
        85 or 86 => "阵雪",
        95 => "雷暴",
        96 or 99 => "雷暴伴冰雹",
        _ => "天气状况未知"
    };
}
