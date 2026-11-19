using DeskNest.Core;
using Xunit;

namespace DeskNest.Tests;

public sealed class DesktopItemsTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "DeskNest-visibility-" + Guid.NewGuid().ToString("N"));
    string Desktop => Path.Combine(root, "模拟桌面");
    DesktopItems Open() => new(root, Desktop);

    public DesktopItemsTests() => Directory.CreateDirectory(Desktop);

    [Theory]
    [InlineData("原路径 ü.txt")]
    [InlineData("原路径 ü.lnk")]
    public void HidingPreservesTheExactFilePathAndOtherAttributes(string name)
    {
        var path = Path.Combine(Desktop, name);
        File.WriteAllText(path, "unchanged");
        File.SetAttributes(path, FileAttributes.Archive | FileAttributes.NotContentIndexed);
        var initial = File.GetAttributes(path);
        Assert.True(Open().Stow(path));
        Assert.Equal(initial | FileAttributes.Hidden, File.GetAttributes(path));
        Assert.Equal(path, Open().Resolve(path));
        Assert.Equal(path, Assert.Single(Open().ListStowed()));
        Assert.Equal("unchanged", File.ReadAllText(path));
        Assert.True(Open().Restore(path));
        Assert.Equal(initial, File.GetAttributes(path));
        Assert.Empty(Open().ListStowed());
    }

    [Fact]
    public void FolderVisibilityDoesNotChangeItsContents()
    {
        var path = Directory.CreateDirectory(Path.Combine(Desktop, "工作资料")).FullName;
        var child = Path.Combine(path, "稿件.txt");
        File.WriteAllText(child, "稿件");
        var childAttributes = File.GetAttributes(child);
        Assert.True(Open().Stow(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
        Assert.Equal(path, Open().Resolve(path));
        Assert.Equal(childAttributes, File.GetAttributes(child));
        Assert.Equal("稿件", File.ReadAllText(child));
        Assert.True(Open().Restore(path));
        Assert.False(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void AlreadyHiddenItemsAndFilesOutsideTheDesktopStayUnchanged()
    {
        var path = Path.Combine(Desktop, "预先隐藏.txt");
        var outside = Path.Combine(root, "其他目录.txt");
        File.WriteAllText(path, "原有文件");
        File.WriteAllText(outside, "其他文件");
        File.SetAttributes(path, FileAttributes.Hidden);
        Assert.False(Open().Stow(path));
        Assert.False(Open().Restore(path));
        Assert.False(Open().Stow(outside));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
        Assert.False(File.GetAttributes(outside).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void RestorationWillNotUnhideAReplacementAtTheSamePath()
    {
        var path = Path.Combine(Desktop, "文件.txt");
        File.WriteAllText(path, "原文件");
        Assert.True(Open().Stow(path));
        File.Move(path, Path.Combine(Desktop, "已移动.txt"));
        File.WriteAllText(path, "另一个文件");
        File.SetAttributes(path, FileAttributes.Hidden);
        Assert.Throws<IOException>(() => Open().Restore(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void LegacyMigrationRestoresTheOriginalPathAndKeepsItHidden()
    {
        var path = Path.Combine(Desktop, "旧快捷方式.lnk");
        File.WriteAllText(path, "旧快捷方式");
        var oldVersion = new DesktopShortcuts(root, Desktop);
        Assert.True(oldVersion.Stow(path));
        Assert.False(File.Exists(path));
        Assert.Equal(path, Assert.Single(Open().ListLegacy()));

        File.WriteAllText(path, "同名新项目");
        Assert.Throws<IOException>(() => Open().Migrate(path));
        Assert.Equal("同名新项目", File.ReadAllText(path));
        File.Move(path, Path.Combine(Desktop, "保留新项目.lnk"));

        Assert.True(Open().Migrate(path));
        Assert.Equal(path, Open().Resolve(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
        Assert.Empty(Open().ListLegacy());
        Assert.Equal("旧快捷方式", File.ReadAllText(path));
        Assert.True(Open().Restore(path));
        Assert.False(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
    }

    public void Dispose()
    {
        var vault = Path.Combine(root, "Shortcuts");
        if (Directory.Exists(vault))
        {
            foreach (var folder in Directory.EnumerateDirectories(vault)) ClearFiles(folder);
            Directory.Delete(vault);
        }
        ClearFiles(Path.Combine(root, "DesktopVisibility"));
        ClearFiles(Path.Combine(Desktop, "工作资料"));
        ClearFiles(Desktop);
        ClearFiles(root);
    }

    static void ClearFiles(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (var file in Directory.EnumerateFiles(path)) File.Delete(file);
        Directory.Delete(path);
    }
}

