using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DeskNest;

internal sealed class DesktopLayer
{
    const int WindowPositionChanging = 0x0046;
    const uint NoSize = 0x0001;
    const uint NoMove = 0x0002;
    const uint NoZOrder = 0x0004;
    const uint NoActivate = 0x0010;
    const uint NoOwnerZOrder = 0x0200;
    const uint NoSendChanging = 0x0400;
    const uint PreviousWindow = 3;
    const int ExtendedStyle = -20;
    const int Topmost = 0x0008;
    static readonly nint Bottom = 1;
    static readonly nint NotTopmost = -2;

    readonly HashSet<nint> widgets = [];
    readonly DispatcherTimer timer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(200)
    };

    public DesktopLayer() => timer.Tick += (_, _) => RefreshOrder();

    public void Register(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        WindowsPlatform.ExcludeFromAppSwitching(window);
        HwndSource.FromHwnd(handle).AddHook(KeepZOrder);
        widgets.Add(handle);
        // Place the HWND before its first show, without activating the card.
        RefreshOrder(handle);
        timer.Start();
        window.Closed += (_, _) =>
        {
            widgets.Remove(handle);
            if (widgets.Count == 0) timer.Stop();
        };
    }

    void RefreshOrder(nint opening = 0)
    {
        var desktop = FindDesktop();
        if (desktop == 0)
        {
            if (opening != 0) MoveBehind(opening, Bottom);
            return;
        }

        // Explorer moves the desktop itself forward for Show Desktop. Follow that window
        // while leaving ordinary application windows above the cards.
        var anchor = GetWindow(desktop, PreviousWindow);
        int visibleInLayer = 0;
        while (widgets.Contains(anchor))
        {
            if (IsWindowVisible(anchor) || anchor == opening) visibleInLayer++;
            anchor = GetWindow(anchor, PreviousWindow);
        }
        if (visibleInLayer == widgets.Count(handle => handle == opening || IsWindowVisible(handle))) return;

        if (anchor == 0 || (GetWindowLong(anchor, ExtendedStyle) & Topmost) != 0) anchor = NotTopmost;
        foreach (var handle in widgets)
        {
            if (handle != opening && !IsWindowVisible(handle)) continue;
            MoveBehind(handle, anchor);
        }
    }

    static nint FindDesktop()
    {
        var shell = GetShellWindow();
        if (shell == 0 || FindWindowEx(shell, 0, "SHELLDLL_DefView", null) != 0) return shell;

        GetWindowThreadProcessId(shell, out uint shellProcess);
        for (var worker = FindWindowEx(0, 0, "WorkerW", null); worker != 0;
             worker = FindWindowEx(0, worker, "WorkerW", null))
        {
            if (!IsWindowVisible(worker) || FindWindowEx(worker, 0, "SHELLDLL_DefView", null) == 0) continue;
            GetWindowThreadProcessId(worker, out uint process);
            if (process == shellProcess) return worker;
        }
        return shell;
    }

    static void MoveBehind(nint handle, nint anchor) =>
        SetWindowPos(handle, anchor, 0, 0, 0, 0, NoSize | NoMove | NoActivate | NoOwnerZOrder | NoSendChanging);

    static nint KeepZOrder(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WindowPositionChanging)
        {
            // Allow clicks to focus the editor without raising the card.
            var position = Marshal.PtrToStructure<WindowPosition>(lParam);
            position.Flags |= NoZOrder;
            Marshal.StructureToPtr(position, lParam, false);
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPosition
    {
        public nint Window, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint FindWindowEx(nint parent, nint after, string className, string? title);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
