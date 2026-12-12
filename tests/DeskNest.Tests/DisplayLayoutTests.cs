using System.Drawing;
using DeskNest.Core;
using Xunit;

namespace DeskNest.Tests;

public sealed class DisplayLayoutTests
{
    static readonly DisplayScreen Laptop = new(new(0, 0, 1366, 768), new(0, 0, 1366, 728), 1.25, true);
    static readonly DisplayScreen External = new(new(-2560, 0, 2560, 1440), new(-2560, 0, 2560, 1400), 1.5, false);

    [Fact]
    public void UnpluggingLargerScreenPreservesSpacingAndReconnectingRestoresPositions()
    {
        var connected = new DisplayLayout([External, Laptop]);
        var disconnected = new DisplayLayout([Laptop]);
        var left = connected.Record(null, -1220, 1040, 340, 180);
        var right = connected.Record(null, -620, 1040, 340, 180);

        var smallLeft = Fit(disconnected, left);
        var smallRight = Fit(disconnected, right);
        Assert.True(Laptop.WorkArea.Contains(smallLeft));
        Assert.True(Laptop.WorkArea.Contains(smallRight));
        Assert.False(smallLeft.IntersectsWith(smallRight));
        Assert.True(smallLeft.Right < smallRight.Left);
        Assert.Equal(new Rectangle(-1220, 1040, 510, 270), Fit(connected, left));
        Assert.Equal(new Rectangle(-620, 1040, 510, 270), Fit(connected, right));
    }

    [Fact]
    public void LaptopEditKeepsExternalLayoutAndSurvivesSaving()
    {
        var connected = new DisplayLayout([External, Laptop]);
        var disconnected = new DisplayLayout([Laptop]);
        var placements = connected.Record(null, -1800, 100, 340, 220);
        placements = disconnected.Record(placements, 50, 30, 280, 180);
        var directory = Path.Combine(Path.GetTempPath(), "DeskNest-display-" + Guid.NewGuid().ToString("N"));
        var store = new ConfigStore(directory);
        try
        {
            store.Save(new DeskState { Groups = [new Group { DisplayPlacements = placements }] });
            var group = Assert.Single(store.Load().Groups);
            Assert.Equal(new Rectangle(-1800, 100, 510, 330), Fit(connected, group.DisplayPlacements!));
            Assert.Equal(new Rectangle(50, 30, 350, 225), Fit(disconnected, group.DisplayPlacements!));
            Assert.Null(GroupOperations.Copy(group).DisplayPlacements);
        }
        finally
        {
            if (File.Exists(store.FilePath)) File.Delete(store.FilePath);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    [Fact]
    public void OversizedWindowFitsWithoutChangingAspectRatio()
    {
        var layout = new DisplayLayout([Laptop]);
        var (bounds, _) = layout.Fit(null, 1300, 700, 1600, 800);
        Assert.Equal(new Rectangle(0, 45, 1366, 683), bounds);
    }

    [Fact]
    public void AutomaticWidgetsFitSmallHighDpiScreenWithoutOverlapping()
    {
        var sizes = new[] { 148, 180, 180, 228, 258, 258, 310, 245, 200, 148, 148, 148 }
            .Select(height => new SizeF(300, height)).ToArray();
        var bounds = DisplayLayout.ArrangeAutomatic(Laptop.WorkArea, 1.5, sizes);
        Assert.All(bounds, rect => Assert.True(Laptop.WorkArea.Contains(rect)));
        for (int i = 0; i < bounds.Length; i++)
            Assert.DoesNotContain(bounds.Take(i), rect => rect.IntersectsWith(bounds[i]));
        Assert.True(bounds[0].Width < 450);
    }

    static Rectangle Fit(DisplayLayout layout, Dictionary<string, DisplayPlacement> placements)
    {
        var placement = Assert.IsType<DisplayPlacement>(layout.Find(placements));
        return layout.Fit(placement, placement.X, placement.Y, placement.Width, placement.Height).Bounds;
    }
}
