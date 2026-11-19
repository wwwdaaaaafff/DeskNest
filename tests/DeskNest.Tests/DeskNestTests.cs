using DeskNest.Core;
using Xunit;

namespace DeskNest.Tests;

public sealed class DeskNestTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "DeskNest-tests-" + Guid.NewGuid().ToString("N"));
    ConfigStore Store => new(folder);

    [Fact]
    public void VirtualReferencesAreDeduplicatedWithinGroupAndCanBeShared()
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "课程资料 ü & 原稿.txt");
        File.WriteAllText(path, "原始内容");
        var source = new Group();
        var target = new Group();
        Assert.Equal(1, GroupOperations.Add(source, [path, path, "relative.txt"]));
        Assert.Equal(1, GroupOperations.Add(target, [path]));
        Assert.False(GroupOperations.Move(source, target, source.Items[0]));
        target.Items.Clear();
        Assert.True(GroupOperations.Move(source, target, source.Items[0]));
        Assert.Empty(source.Items);
        Assert.Equal("课程资料 ü & 原稿.txt", target.Items.Single().Name);
        target.Items.Clear();
        Assert.Equal("原始内容", File.ReadAllText(path));
    }

    [Fact]
    public void CopyAndSortPreserveManualOrderAndOriginalIdentifiers()
    {
        var original = new Group { X = -1200 };
        GroupOperations.Add(original, [Path.Combine(folder, "b.txt"), Path.Combine(folder, "a.txt")]);
        var copy = GroupOperations.Copy(original);
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Null(copy.X);
        Assert.NotEqual(original.Items[0].Id, copy.Items[0].Id);
        copy.Items[0].Alias = "副本名称";
        Assert.Equal("b.txt", original.Items[0].Name);
        Assert.True(GroupOperations.Reorder(original, original.Items[1], -1));
        original.Sort = ResourceSort.Name;
        Assert.Equal("b.txt", GroupOperations.Browse(original, "B.TXT").Single().Name);
        Assert.Equal("a.txt", original.Items[0].Name);
    }

    [Fact]
    public void RoundTripPreservesPlacementAndPreferences()
    {
        var state = new DeskState { Dark = false, Hidden = true };
        var group = new Group { X = -500, Y = 93, Mode = WidgetMode.Mini, Locked = true, Collapsed = true,
            Width = 482, Radius = 14, Columns = 6, ListView = true, ShowItemNames = false,
            Sort = ResourceSort.Type, Color = "#123456" };
        GroupOperations.Add(group, [Path.Combine(folder, "尚未创建.lnk"), Path.Combine(folder, "网页.url")]);
        state.Groups.Add(group);
        Store.Save(state);
        var loaded = Store.Load();
        var saved = Assert.Single(loaded.Groups);
        Assert.False(loaded.Dark);
        Assert.True(loaded.Hidden);
        Assert.True(saved.Locked && saved.Collapsed && saved.ListView);
        Assert.False(saved.ShowItemNames);
        Assert.Equal((-500, 93, WidgetMode.Mini, ResourceSort.Type), (saved.X!.Value, saved.Y!.Value, saved.Mode, saved.Sort));
        Assert.Equal((482d, 14, 6, "#123456"), (saved.Width, saved.Radius, saved.Columns, saved.Color));
        Assert.Equal(group.Items.Select(item => item.Path), saved.Items.Select(item => item.Path));
    }

    [Fact]
    public void GroupOpacityUsesGlassDefaultsAndPreservesSavedChoices()
    {
        var store = Store;
        Directory.CreateDirectory(folder);
        File.WriteAllText(store.FilePath, """{"Version":1,"Groups":[{"Opacity":50,"Radius":3},{"Opacity":94,"Radius":16},{"Opacity":49}]}""");

        Assert.Equal(60, new Group().Opacity);
        Assert.True(new Group().ShowItemNames);
        var state = store.Load();
        Assert.All(state.Groups, group => Assert.True(group.ShowItemNames));
        Assert.Equal(new[] { 60, 94, 50 }, state.Groups.Select(group => group.Opacity));
        Assert.Equal(new[] { 24, 16, 24 }, state.Groups.Select(group => group.Radius));

        store.Save(state);
        Assert.Equal(new[] { 60, 94, 50 }, store.Load().Groups.Select(group => group.Opacity));
    }

    [Fact]
    public void WidgetsAndPlansRoundTripAlongsideFileGroups()
    {
        var location = new WeatherLocation("香港", 22.28, 114.16);
        var plan = new PlanEntry(new DateOnly(2026, 11, 13), "整理本周计划", Done: true);
        var state = new DeskState
        {
            Groups = [new Group { Name = "工作" }],
            Widgets =
            [
                new DesktopWidget { Kind = WidgetKind.Clock, X = -500, Y = 42, Locked = true },
                new DesktopWidget { Kind = WidgetKind.Weather, Location = location },
                new DesktopWidget { Kind = WidgetKind.Planner, Plans = [plan] }
            ]
        };
        Store.Save(state);
        var loaded = Store.Load();
        Assert.Equal("工作", Assert.Single(loaded.Groups).Name);
        Assert.Equal((-500, 42, true), (loaded.Widgets[0].X!.Value, loaded.Widgets[0].Y!.Value, loaded.Widgets[0].Locked));
        Assert.Equal(location, loaded.Widgets[1].Location);
        Assert.Equal(plan, Assert.Single(loaded.Widgets[2].Plans));
    }

    [Fact]
    public void CorruptPrimaryRecoversBackupWithoutDestroyingEither()
    {
        var store = Store;
        var state = new DeskState();
        store.Save(state);
        state.Groups.Add(new Group());
        store.Save(state);
        File.WriteAllText(store.FilePath, "{broken");
        Assert.Empty(store.Load().Groups);
        Assert.NotNull(store.Notice);
        store.Save(state);
        Assert.Single(Store.Load().Groups);
        Assert.Single(Directory.GetFiles(folder, "layout.json.invalid-*"));
        Assert.Contains("Groups", File.ReadAllText(store.BackupPath));
    }

    [Fact]
    public void MissingVersionMigratesAndFutureVersionIsRejected()
    {
        Directory.CreateDirectory(folder);
        var store = Store;
        File.WriteAllText(store.FilePath, """{"Groups":[{"Name":"旧分组","Columns":500}]}""");
        var loaded = store.Load();
        Assert.Equal(2, loaded.Version);
        Assert.Empty(loaded.Widgets);
        Assert.Equal(12, loaded.Groups.Single().Columns);
        File.WriteAllText(store.FilePath, """{"Version":999}""");
        Assert.Throws<NotSupportedException>(() => store.Load());
        Assert.Contains("999", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void LargeGroupAndRepeatedEditsRoundTrip()
    {
        var group = new Group();
        var state = new DeskState { Groups = [group] };
        var store = Store;
        GroupOperations.Add(group, Enumerable.Range(0, 3000).Select(i => Path.Combine(folder, $"{i:0000}.txt")));
        for (int i = 0; i < 15; i++)
        {
            state.Groups.Add(GroupOperations.Copy(group));
            state.Groups.RemoveAt(1);
            group.X = i * 7;
            store.Save(state);
        }
        var restored = Assert.Single(store.Load().Groups);
        Assert.Equal(3000, restored.Items.Count);
        Assert.Equal(98, restored.X);
        Assert.Single(GroupOperations.Browse(restored, "2999.txt"));
    }

    public void Dispose()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
        Directory.Delete(folder);
    }
}

