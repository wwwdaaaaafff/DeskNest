param([switch]$Interactive)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ProbeNative {
    [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
}
'@
$window = New-Object Windows.Window
$window.Title = 'DeskNest probe'
$window.Width = 370
$window.Height = 200
$window.WindowStartupLocation = 'Manual'
$window.Left = 48
$window.Top = 48
$window.WindowStyle = 'None'
$window.AllowsTransparency = $true
$window.Background = [Windows.Media.Brushes]::Transparent
$window.ShowInTaskbar = $false
$window.ShowActivated = $false
$window.AllowDrop = $true
$border = New-Object Windows.Controls.Border
$border.CornerRadius = New-Object Windows.CornerRadius 20
$border.Background = [Windows.Media.BrushConverter]::new().ConvertFrom('#E6223451')
$label = New-Object Windows.Controls.TextBlock
$label.Text = 'DeskNest probe | Drop a test file | Esc exits'
$label.Foreground = [Windows.Media.Brushes]::White
$label.HorizontalAlignment = 'Center'
$label.VerticalAlignment = 'Center'
$border.Child = $label
$window.Content = $border
$window.Add_KeyDown({ if ($_.Key -eq 'Escape') { $window.Close() } })
$window.Add_Drop({
    if ($_.Data.GetDataPresent([Windows.DataFormats]::FileDrop)) {
        $label.Text = 'FileDrop received: ' + @($_.Data.GetData([Windows.DataFormats]::FileDrop)).Count
    }
})
$window.Show()
$hwnd = [Windows.Interop.WindowInteropHelper]::new($window).Handle
$dpi = [ProbeNative]::GetDpiForWindow($hwnd)
$file = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
try {
    $layout = @{ x = [double]48; y = [double]48; width = [double]370 }
    $layout | ConvertTo-Json | Set-Content -LiteralPath $file -Encoding UTF8
    $restored = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
    if ([double]$restored.x -ne $layout.x -or [double]$restored.width -ne $layout.width) { throw 'Layout round trip failed' }
    $payload = [Windows.DataObject]::new([Windows.DataFormats]::FileDrop, [string[]]@($file))
    $label.Text = 'Drop a test file here | Esc exits'
    [pscustomobject]@{
        Handle = $hwnd.ToInt64(); Visible = $window.IsVisible; AllowsTransparency = $window.AllowsTransparency
        Topmost = $window.Topmost; ShellHandle = [ProbeNative]::GetShellWindow().ToInt64()
        WindowDpi = $dpi; FileDropPayload = $payload.GetData([Windows.DataFormats]::FileDrop)[0] -eq $file
        JsonRoundTrip = $true
    } | ConvertTo-Json -Compress
    if ($Interactive) {
        $window.Add_Closed({ [Windows.Threading.Dispatcher]::CurrentDispatcher.BeginInvokeShutdown('Normal') })
        [Windows.Threading.Dispatcher]::Run()
    }
} finally {
    if ($window.IsVisible) { $window.Close() }
    if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) }
}

