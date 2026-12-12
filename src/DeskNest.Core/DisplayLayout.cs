using System.Drawing;
using System.Globalization;
using System.Text.Json.Serialization;

namespace DeskNest.Core;

public sealed record DisplayPlacement(int X, int Y, double Width, double Height,
    int AreaX, int AreaY, int AreaWidth, int AreaHeight, double DpiScale)
{
    public int ScreenX { get; init; }
    public int ScreenY { get; init; }
    public int ScreenWidth { get; init; }
    public int ScreenHeight { get; init; }
    public bool Automatic { get; init; }
    [JsonIgnore]
    public Rectangle Area => new(AreaX, AreaY, AreaWidth, AreaHeight);
    [JsonIgnore]
    public Rectangle ScreenBounds => new(ScreenX, ScreenY, ScreenWidth, ScreenHeight);

    internal bool IsValid => AreaWidth > 0 && AreaHeight > 0 && DpiScale is > 0 and <= 10 &&
        Width is > 0 and <= 1600 && Height is > 0 and <= 1100;
}

public readonly record struct DisplayScreen(Rectangle Bounds, Rectangle WorkArea, double DpiScale, bool IsPrimary);

public sealed class DisplayLayout
{
    readonly DisplayScreen[] screens;
    public DisplayScreen Primary { get; }
    public string Configuration { get; }

    public DisplayLayout(IEnumerable<DisplayScreen> screens)
    {
        this.screens = screens.OrderBy(screen => screen.Bounds.X).ThenBy(screen => screen.Bounds.Y)
            .ThenBy(screen => screen.Bounds.Width).ThenBy(screen => screen.Bounds.Height).ToArray();
        Primary = this.screens.Single(screen => screen.IsPrimary);
        Configuration = string.Join("|", this.screens.Select(screen => string.Create(CultureInfo.InvariantCulture,
            $"{screen.Bounds.X},{screen.Bounds.Y},{screen.Bounds.Width},{screen.Bounds.Height},{screen.DpiScale},{screen.IsPrimary}")));
    }

    public DisplayPlacement? Find(Dictionary<string, DisplayPlacement>? placements)
    {
        if (placements is null) return null;
        if (placements.TryGetValue(Configuration, out var exact) && exact is { IsValid: true }) return exact;
        return placements.Values.FirstOrDefault(placement => placement is { IsValid: true, Automatic: false });
    }

    public bool Contains(int x, int y) => ScreenAt(x, y).HasValue;

    public Dictionary<string, DisplayPlacement> Record(Dictionary<string, DisplayPlacement>? placements,
        int x, int y, double width, double height, bool automatic = false)
    {
        var screen = ScreenAt(x, y) ?? Primary;
        var area = screen.WorkArea;
        var result = placements is null ? new Dictionary<string, DisplayPlacement>() : new(placements);
        result[Configuration] = new(x, y, width, height, area.X, area.Y, area.Width, area.Height, screen.DpiScale)
        {
            ScreenX = screen.Bounds.X, ScreenY = screen.Bounds.Y,
            ScreenWidth = screen.Bounds.Width, ScreenHeight = screen.Bounds.Height,
            Automatic = automatic
        };
        return result;
    }

    public (Rectangle Bounds, double DpiScale) Fit(DisplayPlacement? placement, int x, int y, double width, double height)
    {
        var screen = ScreenAt(x, y) ?? Primary;
        if (placement is not null)
        {
            screen = FindTargetScreen(placement.ScreenBounds);
            x = placement.X;
            y = placement.Y;
        }

        var area = screen.WorkArea;
        double dpi = screen.DpiScale;
        double sizeScale = dpi;
        if (placement is not null)
        {
            double horizontal = (double)area.Width / placement.AreaWidth;
            double vertical = (double)area.Height / placement.AreaHeight;
            sizeScale = Math.Min(dpi, placement.DpiScale * Math.Min(horizontal, vertical));
            double relativeX = Math.Clamp((x - (double)placement.AreaX) / placement.AreaWidth, 0, 1);
            double relativeY = Math.Clamp((y - (double)placement.AreaY) / placement.AreaHeight, 0, 1);
            x = area.Left + (int)Math.Round(relativeX * area.Width);
            y = area.Top + (int)Math.Round(relativeY * area.Height);
        }

        sizeScale = Math.Min(sizeScale, Math.Min(area.Width / width, area.Height / height));
        int pixelWidth = Math.Clamp((int)Math.Round(width * sizeScale), 1, area.Width);
        int pixelHeight = Math.Clamp((int)Math.Round(height * sizeScale), 1, area.Height);
        return (new Rectangle(Math.Clamp(x, area.Left, area.Right - pixelWidth),
            Math.Clamp(y, area.Top, area.Bottom - pixelHeight), pixelWidth, pixelHeight), dpi);
    }

    public static Rectangle[] ArrangeAutomatic(Rectangle area, double dpi, IReadOnlyList<SizeF> sizes)
    {
        var rectangles = new Rectangle[sizes.Count];
        for (double scale = dpi; ; scale *= .9)
        {
            int gap = (int)Math.Round(10 * scale);
            int right = area.Right - gap, top = area.Top + gap;
            int y = top, columnWidth = 0, columnStart = 0;
            for (int i = 0; i < sizes.Count; i++)
            {
                int width = Math.Clamp((int)Math.Round(sizes[i].Width * scale), 1, area.Width);
                int height = Math.Clamp((int)Math.Round(sizes[i].Height * scale), 1, area.Height);
                if (i > columnStart && y + height + gap > area.Bottom)
                {
                    right -= columnWidth + gap;
                    y = top;
                    columnStart = i;
                    columnWidth = 0;
                }
                columnWidth = Math.Max(width, columnWidth);
                rectangles[i] = new Rectangle(right - width, y, width, height);
                y += height + gap;
            }
            if (rectangles.All(area.Contains) || scale < .1) return rectangles;
        }
    }

    DisplayScreen? ScreenAt(int x, int y)
    {
        foreach (var screen in screens)
            if (screen.Bounds.Contains(x, y)) return screen;
        return null;
    }

    DisplayScreen FindTargetScreen(Rectangle previousBounds)
    {
        var target = Primary;
        long largestOverlap = 0;
        foreach (var screen in screens)
        {
            if (screen.Bounds == previousBounds) return screen;
            var intersection = Rectangle.Intersect(screen.Bounds, previousBounds);
            long overlap = (long)intersection.Width * intersection.Height;
            if (overlap <= largestOverlap) continue;
            largestOverlap = overlap;
            target = screen;
        }
        return target;
    }
}
