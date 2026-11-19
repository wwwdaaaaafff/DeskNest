using DeskNest.Core;
using Xunit;

namespace DeskNest.Tests;

public sealed class DesktopShortcutsTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "DeskNest-shortcut-test-" + Guid.NewGuid().ToString("N"));
    string Desktop => Path.Combine(root, "个人桌面");
    DesktopShortcuts Open() => new(root, Desktop);

    public DesktopShortcutsTests() => Directory.CreateDirectory(Desktop);

    [Theory]
    [InlineData("课程 资料 ü.lnk")]
    [InlineData("课程 资料 ü.url")]
    public void StowAndRestoreSurviveReloadWithoutChangingShortcutBytes(string name)
    {
        var original = Path.Combine(Desktop, name);
        byte[] content = [1, 0, 0, 4, 9];
        File.WriteAllBytes(original, content);

        var store = Open();
        Assert.True(store.Stow(original));
        Assert.False(File.Exists(original));
        Assert.False(store.Stow(original));
        Assert.Equal(name, Path.GetFileName(store.Resolve(original)));

        store = Open();
        Assert.Equal(original, Assert.Single(store.ListStowed()));
        Assert.Equal(content, File.ReadAllBytes(store.Resolve(original)));
        Assert.True(store.Restore(original));
        Assert.Equal(content, File.ReadAllBytes(original));
        Assert.Empty(Open().ListStowed());
        Assert.Equal(original, Open().Resolve(original));
    }

    [Fact]
    public void RestoreConflictPreservesBothFilesAndCanBeRetried()
    {
        var original = Path.Combine(Desktop, "同名.lnk");
        File.WriteAllText(original, "原始快捷方式");
        var store = Open();
        Assert.True(store.Stow(original));
        File.WriteAllText(original, "新的快捷方式");

        Assert.Throws<IOException>(() => Open().Restore(original));
        Assert.Equal("新的快捷方式", File.ReadAllText(original));
        Assert.Equal("原始快捷方式", File.ReadAllText(Open().Resolve(original)));
        File.Move(original, Path.Combine(Desktop, "保留.lnk"));
        Assert.True(Open().Restore(original));
        Assert.Equal("原始快捷方式", File.ReadAllText(original));
    }

    [Fact]
    public void OrdinaryFilesAndShortcutsOutsidePersonalDesktopStayInPlace()
    {
        var ordinary = Path.Combine(Desktop, "报告.docx");
        var outside = Path.Combine(root, "非桌面.lnk");
        File.WriteAllText(ordinary, "报告");
        File.WriteAllText(outside, "快捷方式");
        Assert.False(Open().Stow(ordinary));
        Assert.False(Open().Stow(outside));
        Assert.Equal("报告", File.ReadAllText(ordinary));
        Assert.Equal("快捷方式", File.ReadAllText(outside));
    }

    public void Dispose()
    {
        var vault = Path.Combine(root, "Shortcuts");
        if (Directory.Exists(vault))
        {
            foreach (var folder in Directory.EnumerateDirectories(vault))
            {
                foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
                Directory.Delete(folder);
            }
            Directory.Delete(vault);
        }
        foreach (var file in Directory.EnumerateFiles(Desktop)) File.Delete(file);
        Directory.Delete(Desktop);
        foreach (var file in Directory.EnumerateFiles(root)) File.Delete(file);
        Directory.Delete(root);
    }
}

