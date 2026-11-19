using System.Text.Json;

namespace DeskNest.Core;

public sealed class DesktopShortcuts
{
    readonly string vault;
    readonly string desktop;
    readonly Dictionary<string, string> entries = new(StringComparer.OrdinalIgnoreCase);

    public DesktopShortcuts(string dataDirectory, string desktopDirectory)
    {
        vault = Path.Combine(dataDirectory, "Shortcuts");
        desktop = string.IsNullOrWhiteSpace(desktopDirectory)
            ? "" : Path.TrimEndingDirectorySeparator(Path.GetFullPath(desktopDirectory));
        if (!Directory.Exists(vault)) return;
        foreach (var folder in Directory.EnumerateDirectories(vault))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _)) continue;
            try
            {
                string? original = JsonSerializer.Deserialize<string>(File.ReadAllText(Path.Combine(folder, "origin.json")));
                if (original is not null && IsShortcutPath(original))
                    entries.TryAdd(original, Path.Combine(folder, Path.GetFileName(original)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Leave the folder available for manual recovery.
            }
        }
    }

    public string VaultDirectory => vault;
    public string DesktopDirectory => desktop;

    static bool IsShortcutPath(string path) =>
        Path.IsPathFullyQualified(path) &&
        (Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
         Path.GetExtension(path).Equals(".url", StringComparison.OrdinalIgnoreCase));

    public bool CanStow(string path)
    {
        if (desktop.Length == 0 || !IsShortcutPath(path)) return false;
        return string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), desktop, StringComparison.OrdinalIgnoreCase)
            && File.Exists(path) && !IsStowed(path);
    }

    public bool IsStowed(string original) =>
        entries.TryGetValue(original, out string? stored) && File.Exists(stored);

    public string Resolve(string original) =>
        IsStowed(original) ? entries[original] : original;

    public IReadOnlyList<string> ListStowed() => entries.Keys.Where(IsStowed)
        .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToList();

    public bool Stow(string path)
    {
        path = Path.GetFullPath(path);
        if (!CanStow(path)) return false;
        if (!entries.TryGetValue(path, out var stored))
        {
            var folder = Path.Combine(vault, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            using (var journal = new FileStream(Path.Combine(folder, "origin.json"), FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(journal, path);
                journal.Flush(flushToDisk: true);
            }
            stored = Path.Combine(folder, Path.GetFileName(path));
            entries.Add(path, stored);
        }
        File.Move(path, stored, overwrite: false);
        if (File.Exists(path))
            throw new IOException("桌面快捷方式仍然存在。收纳目录中的副本已保留。");
        return true;
    }

    public bool Restore(string original)
    {
        if (!IsStowed(original)) return false;
        if (desktop.Length == 0 ||
            !string.Equals(Path.GetDirectoryName(original), desktop, StringComparison.OrdinalIgnoreCase))
            throw new IOException("桌面路径已改变。请从收纳目录手动取回该快捷方式。");
        if (File.Exists(original) || Directory.Exists(original))
            throw new IOException($"桌面已有同名项目「{Path.GetFileName(original)}」。请先处理同名项目再恢复。");
        File.Move(entries[original], original, overwrite: false);
        if (File.Exists(entries[original]))
            throw new IOException("桌面上的副本已恢复，收纳目录中的副本也仍然存在。");
        return true;
    }
}

