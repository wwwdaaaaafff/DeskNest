using System.Text.Json.Serialization;

namespace DeskNest.Core;

[JsonConverter(typeof(JsonStringEnumConverter<WidgetKind>))]
public enum WidgetKind { Clock, Weather, Planner, Notes, Focus, Hydration, Aquarium, Translation, Photos, Music, GptQuota, WorkStatus, Quote, Countdown }

public sealed class DesktopWidget
{
    public WidgetKind Kind { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool Locked { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double Scale { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, DisplayPlacement>? DisplayPlacements { get; set; }
    public CountdownItem? Countdown { get; set; }
    public List<AquariumState>? AdditionalFish { get; set; }
    public WeatherLocation? Location { get; set; }
    public List<PlanEntry> Plans { get; set; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FocusSession? Focus { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StopwatchSession? Stopwatch { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowStopwatch { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HydrationState? Hydration { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AquariumState? Aquarium { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? PhotoPaths { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhotoCaption { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PhotoSlideshow { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? MusicPaths { get; set; }

}

public sealed record PlanEntry(DateOnly Date, string Text, bool Done = false);

public sealed record FocusSession(int Minutes, int RemainingSeconds, DateTimeOffset? EndsAt = null, bool Paused = false)
{
    public int SecondsAt(DateTimeOffset now) => EndsAt is { } end
        ? (int)Math.Ceiling(Math.Clamp((end - now).TotalSeconds, 0, Minutes * 60))
        : RemainingSeconds;
}

public sealed record StopwatchSession(long ElapsedSeconds = 0, DateTimeOffset? StartedAt = null)
{
    public long SecondsAt(DateTimeOffset now) => ElapsedSeconds +
        (StartedAt is { } start ? (long)Math.Max(0, (now - start).TotalSeconds) : 0);
}

public sealed record HydrationState(int GoalMl = 1500, int ReminderMinutes = 0, DateOnly Date = default,
    int TotalMl = 0, int LastDrinkMl = 0, DateTimeOffset? NextReminder = null)
{
    public HydrationState ForDate(DateOnly date) => Date == date
        ? this : this with { Date = date, TotalMl = 0, LastDrinkMl = 0 };
}

public sealed record AquariumState(string Name = "小泡", int Meals = 0, DateTimeOffset? LastFed = null, string Appearance = "金鱼")
{
    public int Stage => Math.Min(Meals / 3, 2);
    public bool CanFeed(DateTimeOffset now) => LastFed is not { } last || now - last >= TimeSpan.FromMinutes(5);
}

public sealed record WeatherLocation(string Name, double Latitude, double Longitude, string? Region = null, string? Country = null)
{
    [JsonIgnore]
    public string Label => string.Join(" · ", new[] { Name, Region, Country }
        .Where(part => !string.IsNullOrWhiteSpace(part)).Distinct(StringComparer.OrdinalIgnoreCase));

    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) &&
        Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180;
}

public sealed record CountdownItem(string Name, DateOnly Date);
