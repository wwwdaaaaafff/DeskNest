using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace DeskNest.Core;

public sealed class DesktopItems
{
    readonly DesktopShortcuts legacy;
    readonly string journalDirectory;
    readonly Dictionary<string, (string Journal, Entry Item)> entries = new(StringComparer.OrdinalIgnoreCase);

    public DesktopItems(string dataDirectory, string desktopDirectory)
    {
        legacy = new DesktopShortcuts(dataDirectory, desktopDirectory);
        journalDirectory = Path.Combine(dataDirectory, "DesktopVisibility");
        if (!Directory.Exists(journalDirectory)) return;
        foreach (var journal in Directory.EnumerateFiles(journalDirectory, "*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(journal), "N", out _)) continue;
            try
            {
                var item = JsonSerializer.Deserialize<Entry>(File.ReadAllText(journal));
                if (item is not null && Path.IsPathFullyQualified(item.Path))
                    entries.TryAdd(item.Path, (journal, item));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Preserve unreadable records for manual recovery.
            }
        }
    }

    public string DesktopDirectory => legacy.DesktopDirectory;
    public string VaultDirectory => legacy.VaultDirectory;

    public bool CanStow(string path) =>
        IsDirectChild(path) && !legacy.IsStowed(path) && TryGetAttributes(path) is { } attributes &&
        (attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0;

    public bool IsStowed(string path) => legacy.IsStowed(path) ||
        (entries.ContainsKey(path) && TryGetAttributes(path) is { } attributes &&
            (attributes & FileAttributes.Hidden) != 0);

    public bool IsLegacy(string path) => legacy.IsStowed(path);
    public string Resolve(string path) => legacy.Resolve(path);

    public IReadOnlyList<string> ListStowed() => entries.Keys.Concat(legacy.ListStowed())
        .Distinct(StringComparer.OrdinalIgnoreCase).Where(IsStowed)
        .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToList();

    public IReadOnlyList<string> ListLegacy() => legacy.ListStowed();

    public bool Stow(string path)
    {
        if (!CanStow(path)) return false;
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        using var handle = OpenItem(path);
        var info = ReadInfo(handle, path);
        if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return false;
        if ((info.Attributes & FileAttributes.Directory) == 0 && info.Links > 1)
            throw new IOException("此文件有多个硬链接。隐藏它也会影响其他位置。");
        if (info.IndexHigh == 0 && info.IndexLow == 0)
            throw new IOException("此文件系统无法确认项目身份。");

        Directory.CreateDirectory(journalDirectory);
        var journal = entries.TryGetValue(path, out var previous) ? previous.Journal :
            Path.Combine(journalDirectory, Guid.NewGuid().ToString("N") + ".json");
        var item = new Entry(path, info.Volume, info.IndexHigh, info.IndexLow, info.CreatedHigh, info.CreatedLow);
        WriteJournal(journal, item);
        entries[path] = (journal, item);
        SetHidden(handle, path, info.Attributes, true);
        return true;
    }

    public bool Restore(string path)
    {
        if (legacy.IsStowed(path)) return legacy.Restore(path);
        if (!entries.TryGetValue(path, out var entry)) return false;

        using var handle = OpenItem(path);
        var info = ReadInfo(handle, path);
        if (entry.Item != new Entry(entry.Item.Path, info.Volume, info.IndexHigh, info.IndexLow,
            info.CreatedHigh, info.CreatedLow))
            throw new IOException("该路径的项目已被替换。原有隐藏状态未被修改。");

        if ((info.Attributes & FileAttributes.Hidden) != 0) SetHidden(handle, path, info.Attributes, false);
        File.Delete(entry.Journal);
        entries.Remove(path);
        return true;
    }

    public bool Migrate(string path)
    {
        if (!legacy.Restore(path)) return false;
        if (Stow(path)) return true;
        throw new IOException("快捷方式已迁回原路径。Windows 未将它隐藏，请确认桌面显示状态。");
    }

    bool IsDirectChild(string path)
    {
        if (DesktopDirectory.Length == 0 || !Path.IsPathFullyQualified(path)) return false;
        try
        {
            return string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))),
                DesktopDirectory, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    static FileAttributes? TryGetAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    static void WriteJournal(string journal, Entry item)
    {
        var temporary = journal + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, item);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, journal, overwrite: true);
    }

    static SafeFileHandle OpenItem(string path)
    {
        // Read/write attributes, share reads and writes, and pin the directory entry against replacement.
        var handle = CreateFile(path, 0x180, 3, 0, 3, 0x02200000, 0);
        if (!handle.IsInvalid) return handle;
        var error = NativeError(path);
        handle.Dispose();
        throw error;
    }

    static HandleInfo ReadInfo(SafeFileHandle handle, string path)
    {
        if (!GetFileInformationByHandle(handle, out var info)) throw NativeError(path);
        return info;
    }

    static void SetHidden(SafeFileHandle handle, string path, FileAttributes attributes, bool hidden)
    {
        var next = hidden ? (attributes & ~FileAttributes.Normal) | FileAttributes.Hidden : attributes & ~FileAttributes.Hidden;
        var info = new BasicInfo { Attributes = next == 0 ? FileAttributes.Normal : next };
        if (!SetFileInformationByHandle(handle, 0, in info, (uint)Marshal.SizeOf<BasicInfo>()))
            throw NativeError(path);
        if (((ReadInfo(handle, path).Attributes & FileAttributes.Hidden) != 0) != hidden)
            throw new IOException("文件系统未保留所需的隐藏状态。");
    }

    static IOException NativeError(string path) =>
        new($"{Path.GetFileName(path)}：{new Win32Exception(Marshal.GetLastWin32Error()).Message}");

    sealed record Entry(string Path, uint Volume, uint IndexHigh, uint IndexLow, uint CreatedHigh, uint CreatedLow);

    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo
    {
        public FileAttributes Attributes;
        public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BasicInfo
    {
        public long Created, Accessed, Written, Changed;
        public FileAttributes Attributes;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleInfo info);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, in BasicInfo info, uint size);
}

