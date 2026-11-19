using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Screen = System.Windows.Forms.Screen;

namespace DeskNest;

internal sealed class WindowsPlatform
{
    readonly SemaphoreSlim iconSlots = new(4);
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("DeskNest") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
            {
                var exe = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定程序路径。");
                if (Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请使用 DeskNest.exe 设置开机启动。");
                key.SetValue("DeskNest", $"\"{exe}\"");
            }
            else key.DeleteValue("DeskNest", throwOnMissingValue: false);
        }
    }

    public static async Task OpenAsync(string path, bool reveal, string? workingDirectory = null)
    {
        await Task.Run(() =>
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new FileNotFoundException("资源已移动、删除或暂不可访问。", path);
            var start = new ProcessStartInfo(path) { UseShellExecute = true };
            if (workingDirectory is not null) start.WorkingDirectory = workingDirectory;
            if (reveal)
            {
                start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                start.ArgumentList.Add($"/select,{path}");
            }
            using var process = Process.Start(start);
        });
    }

    public static bool ShowsHiddenItems
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("Hidden") is 1;
        }
    }

    public static void NotifyDesktopItemChanged(string path)
    {
        const uint Attributes = 0x800;
        const uint UpdatedDirectory = 0x1000;
        const uint UnicodePath = 5;
        SHChangeNotify(Attributes, UnicodePath, path, 0);
        SHChangeNotify(UpdatedDirectory, UnicodePath, Path.GetDirectoryName(path), 0);
    }

    public async Task<(ImageSource? Icon, bool Missing)> ReadIconAsync(string path, CancellationToken cancellation)
    {
        await iconSlots.WaitAsync(cancellation);
        try { return await Task.Run(() => ReadIcon(path), cancellation); }
        finally { iconSlots.Release(); }
    }

    static (ImageSource? Icon, bool Missing) ReadIcon(string path)
    {
        bool folder = Directory.Exists(path);
        if (!folder && !File.Exists(path)) return (null, true);
        int com = CoInitializeEx(0, 0); // COINIT_MULTITHREADED for the background worker.
        Marshal.ThrowExceptionForHR(com);
        try
        {
            const uint Icon = 0x100;
            const uint UseFileAttributes = 0x10;
            var size = (uint)Marshal.SizeOf<ShellFileInfo>();
            var result = SHGetFileInfo(path, 0, out var info, size, Icon);
            if (result != 0 && info.Icon != 0) return (CopyIcon(info.Icon), false);
            if (info.Icon != 0) DestroyIcon(info.Icon);
            result = SHGetFileInfo(path, folder ? 0x10u : 0x80u, out info, size, Icon | UseFileAttributes);
            if (result != 0 && info.Icon != 0) return (CopyIcon(info.Icon), false);
            if (info.Icon != 0) DestroyIcon(info.Icon);

            var stock = new StockIconInfo { Size = (uint)Marshal.SizeOf<StockIconInfo>() };
            int stockResult = SHGetStockIconInfo(folder ? 3 : 0, Icon, ref stock);
            if (stockResult == 0 && stock.Icon != 0) return (CopyIcon(stock.Icon), false);
            if (stock.Icon != 0) DestroyIcon(stock.Icon);
            return (null, false);
        }
        finally { CoUninitialize(); }
    }

    static ImageSource CopyIcon(nint icon)
    {
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { DestroyIcon(icon); }
    }

    public static void Place(Window window, int x, int y)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var screen = Screen.FromPoint(new System.Drawing.Point(x, y));
        var area = screen.WorkingArea;
        var scale = ScaleAt(x, y);
        int width = Math.Min(area.Width, (int)Math.Ceiling(window.Width * scale));
        int height = Math.Min(area.Height, (int)Math.Ceiling(window.Height * scale));
        x = Math.Clamp(x, area.Left, area.Right - width);
        y = Math.Clamp(y, area.Top, area.Bottom - height);
        if (!SetWindowPos(handle, 0, x, y, width, height, 0x0004 | 0x0010))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static void ExcludeFromAppSwitching(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        const int extendedStyle = -20;
        const int toolWindow = 0x00000080;
        const int appWindow = 0x00040000;
        int style = GetWindowLong(handle, extendedStyle);
        SetWindowLong(handle, extendedStyle, (style | toolWindow) & ~appWindow);
    }

    public static double ScaleAt(int x, int y)
    {
        var monitor = MonitorFromPoint(new PointNative(x, y), 2);
        var result = GetDpiForMonitor(monitor, 0, out uint dpi, out _);
        return result == 0 && dpi > 0 ? dpi / 96.0 : 1;
    }

    public static (int X, int Y) Position(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0 || !GetWindowRect(hwnd, out var rect)) return (60, 60);
        return (rect.Left, rect.Top);
    }

    public static void SetCaptionColors(Window window, Color background, Color text)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || SystemParameters.HighContrast) return;
        const int captionColor = 35;
        const int textColor = 36;
        int fill = ToColorRef(background);
        int ink = ToColorRef(text);
        DwmSetWindowAttribute(handle, captionColor, ref fill, sizeof(int));
        DwmSetWindowAttribute(handle, textColor, ref ink, sizeof(int));

        static int ToColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RectNative { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    readonly struct PointNative(int x, int y) { public readonly int X = x, Y = y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShellFileInfo
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StockIconInfo
    {
        public uint Size;
        public nint Icon;
        public int SystemIndex, IconIndex;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Location;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern nint SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);
    [DllImport("shell32.dll")]
    static extern int SHGetStockIconInfo(int stockId, uint flags, ref StockIconInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern void SHChangeNotify(uint change, uint flags, string? path, nint unused);
    [DllImport("ole32.dll")] static extern int CoInitializeEx(nint reserved, uint mode);
    [DllImport("ole32.dll")] static extern void CoUninitialize();
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out RectNative rect);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(PointNative point, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}

