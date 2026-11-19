using System.Text.Json;

namespace DeskNest.Core;

public sealed class ConfigStore(string directory)
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public string DirectoryPath { get; } = directory;
    public string FilePath => Path.Combine(DirectoryPath, "layout.json");
    public string BackupPath => FilePath + ".bak";
    public string? Notice { get; private set; }
    bool primaryIsInvalid;

    public DeskState Load()
    {
        Notice = null;
        if (File.Exists(FilePath))
        {
            try { return Read(FilePath); }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                primaryIsInvalid = true;
            }
        }
        if (File.Exists(BackupPath))
        {
            try
            {
                var restored = Read(BackupPath);
                Notice = "已从布局备份恢复。";
                return restored;
            }
            catch (Exception error) when (error is JsonException or InvalidDataException) { }
        }
        if (primaryIsInvalid || File.Exists(BackupPath))
            Notice = "布局无法读取，已加载空布局。原配置将在下次保存时保留。";
        return new DeskState();
    }

    static DeskState Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var json = JsonDocument.Parse(stream);
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("布局根节点必须是对象。");
        int version = 0;
        if (json.RootElement.TryGetProperty("Version", out var property) &&
            (property.ValueKind != JsonValueKind.Number || !property.TryGetInt32(out version)))
            throw new InvalidDataException("无效的布局版本。");
        if (version > 2) throw new NotSupportedException($"布局版本 {version} 高于此版本支持的格式。");
        if (version < 0) throw new InvalidDataException("无效的布局版本。");
        var state = json.RootElement.Deserialize<DeskState>(Options)!;
        state.Version = 2;
        state.Groups = (state.Groups ?? []).OfType<Group>().ToList();
        var ids = new HashSet<Guid>();
        foreach (var group in state.Groups)
        {
            if (group.Id == Guid.Empty || !ids.Add(group.Id))
            {
                group.Id = Guid.NewGuid();
                ids.Add(group.Id);
            }
            group.Name = string.IsNullOrWhiteSpace(group.Name) ? "分组" : group.Name;
            group.Icon = string.IsNullOrWhiteSpace(group.Icon) ? "📁" : group.Icon;
            if (!Enum.IsDefined(group.Mode)) group.Mode = WidgetMode.Card;
            if (!Enum.IsDefined(group.Sort)) group.Sort = ResourceSort.Manual;
            group.Width = Math.Clamp(double.IsFinite(group.Width) ? group.Width : 340, 245, 1600);
            group.Height = Math.Clamp(double.IsFinite(group.Height) ? group.Height : 255, 150, 1100);
            group.Columns = Math.Clamp(group.Columns, 2, 12);
            group.IconSize = Math.Clamp(group.IconSize, 16, 64);
            group.Spacing = Math.Clamp(group.Spacing, 0, 16);
            if (version < 2)
            {
                if (group.Radius == 3) group.Radius = Group.DefaultRadius;
                if (group.Opacity == Group.MinOpacity) group.Opacity = Group.DefaultOpacity;
            }
            group.Radius = Math.Clamp(group.Radius, 0, 36);
            group.Opacity = Math.Clamp(group.Opacity, Group.MinOpacity, Group.MaxOpacity);
            group.Items = (group.Items ?? []).OfType<Resource>().Where(item =>
                !string.IsNullOrWhiteSpace(item.Path) && Path.IsPathFullyQualified(item.Path)).ToList();
        }
        state.Widgets = (state.Widgets ?? []).OfType<DesktopWidget>()
            .Where(widget => Enum.IsDefined(widget.Kind) && widget.Kind is not (WidgetKind.WorkStatus or WidgetKind.Hydration))
            .DistinctBy(widget => widget.Kind).ToList();
        foreach (var widget in state.Widgets)
        {
            widget.Scale = widget.Scale == 0 || !double.IsFinite(widget.Scale) ? 1 : Math.Clamp(widget.Scale, .75, 1.75);
            if (widget.Location is { IsValid: false }) widget.Location = null;
            widget.Plans = (widget.Plans ?? []).OfType<PlanEntry>()
                .Where(plan => !string.IsNullOrWhiteSpace(plan.Text)).ToList();
            if (widget.Focus is { } focus)
                widget.Focus = focus.Minutes is >= 1 and <= 120
                    ? focus with { RemainingSeconds = Math.Clamp(focus.RemainingSeconds, 0, focus.Minutes * 60) }
                    : null;
            if (widget.Stopwatch is { } stopwatch)
                widget.Stopwatch = stopwatch with { ElapsedSeconds = Math.Clamp(stopwatch.ElapsedSeconds, 0, 3155760000L) };
            if (widget.Hydration is { } water)
                widget.Hydration = water with
                {
                    GoalMl = Math.Clamp(water.GoalMl, 100, 10000),
                    ReminderMinutes = water.ReminderMinutes is 30 or 60 or 120 ? water.ReminderMinutes : 0,
                    TotalMl = Math.Clamp(water.TotalMl, 0, 100000),
                    LastDrinkMl = Math.Clamp(water.LastDrinkMl, 0, Math.Clamp(water.TotalMl, 0, 100000))
                };
            if (widget.Aquarium is { } fish)
                widget.Aquarium = fish with
                {
                    Name = string.IsNullOrWhiteSpace(fish.Name) ? "小泡" : fish.Name,
                    Meals = Math.Clamp(fish.Meals, 0, 100000)
                };
            widget.AdditionalFish = widget.AdditionalFish?.OfType<AquariumState>().Take(5)
                .Select(fish => fish with
                {
                    Name = string.IsNullOrWhiteSpace(fish.Name) ? "小鱼" : fish.Name,
                    Meals = Math.Clamp(fish.Meals, 0, 100000)
                }).ToList();
            widget.PhotoPaths = LocalPaths(widget.PhotoPaths);
            widget.MusicPaths = LocalPaths(widget.MusicPaths);
        }
        return state;
    }

    static List<string>? LocalPaths(List<string>? paths) => paths?
        .Where(path => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public void Save(DeskState state)
    {
        Directory.CreateDirectory(DirectoryPath);
        var temporary = Path.Combine(DirectoryPath, $"layout.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, state, Options);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(FilePath))
            {
                var previous = primaryIsInvalid ? FilePath + $".invalid-{Guid.NewGuid():N}" : BackupPath;
                File.Replace(temporary, FilePath, previous, ignoreMetadataErrors: true);
            }
            else File.Move(temporary, FilePath);
            primaryIsInvalid = false;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

