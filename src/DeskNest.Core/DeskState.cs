using System.Text.Json.Serialization;

namespace DeskNest.Core;

[JsonConverter(typeof(JsonStringEnumConverter<WidgetMode>))]
public enum WidgetMode { Mini, Card, Panel }
[JsonConverter(typeof(JsonStringEnumConverter<ResourceSort>))]
public enum ResourceSort { Manual, Name, Type }

public sealed class DeskState
{
    public int Version { get; set; } = 2;
    public bool Dark { get; set; } = true;
    public bool Hidden { get; set; }
    public List<Group> Groups { get; set; } = [];
    public List<DesktopWidget> Widgets { get; set; } = [];
}

public sealed class Group
{
    public const int MinOpacity = 50;
    public const int DefaultOpacity = 60;
    public const int DefaultRadius = 24;
    public const int MaxOpacity = 100;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "新建分组";
    public string Icon { get; set; } = "📁";
    public WidgetMode Mode { get; set; } = WidgetMode.Card;
    public bool Locked { get; set; }
    public bool Collapsed { get; set; }
    public bool ListView { get; set; }
    public bool ShowItemNames { get; set; } = true;
    public ResourceSort Sort { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public double Width { get; set; } = 340;
    public double Height { get; set; } = 255;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, DisplayPlacement>? DisplayPlacements { get; set; }
    public int Columns { get; set; } = 4;
    public int IconSize { get; set; } = 32;
    public int Spacing { get; set; } = 4;
    public int Radius { get; set; } = DefaultRadius;
    public int Opacity { get; set; } = DefaultOpacity;
    public bool ShowTitle { get; set; } = true;
    public string? Color { get; set; }
    public List<Resource> Items { get; set; } = [];
}

public sealed class Resource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Path { get; set; } = "";
    public string? Alias { get; set; }

    [JsonIgnore]
    public string Name => string.IsNullOrWhiteSpace(Alias)
        ? System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path)) is { Length: > 0 } name
            ? name : Path
        : Alias;
}

public static class GroupOperations
{
    public static int Add(Group group, IEnumerable<string> paths)
    {
        var existing = new HashSet<string>(group.Items.Select(item => item.Path), StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var path in paths)
        {
            if (!Path.IsPathFullyQualified(path)) continue;
            string normalized;
            try { normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { continue; }
            if (!existing.Add(normalized)) continue;
            group.Items.Add(new Resource { Path = normalized });
            count++;
        }
        return count;
    }

    public static bool Move(Group source, Group target, Resource item)
    {
        if (!source.Items.Contains(item) || target.Items.Any(other =>
            string.Equals(item.Path, other.Path, StringComparison.OrdinalIgnoreCase))) return false;
        source.Items.Remove(item);
        target.Items.Add(item);
        return true;
    }

    public static bool Reorder(Group group, Resource item, int offset)
    {
        int index = group.Items.IndexOf(item);
        int next = index + offset;
        if (index < 0 || next < 0 || next >= group.Items.Count) return false;
        group.Items.RemoveAt(index);
        group.Items.Insert(next, item);
        return true;
    }

    public static Group Copy(Group original)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<Group>(
            System.Text.Json.JsonSerializer.Serialize(original))!;
        copy.Id = Guid.NewGuid();
        copy.Name += " 副本";
        copy.X = null;
        copy.Y = null;
        copy.DisplayPlacements = null;
        foreach (var item in copy.Items) item.Id = Guid.NewGuid();
        return copy;
    }

    public static IEnumerable<Resource> Browse(Group group, string query)
    {
        var matches = group.Items.Where(item =>
            item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            item.Path.Contains(query, StringComparison.OrdinalIgnoreCase));
        return group.Sort switch
        {
            ResourceSort.Name => matches.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase),
            ResourceSort.Type => matches.OrderBy(item => Path.GetExtension(item.Path), StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => matches
        };
    }
}

