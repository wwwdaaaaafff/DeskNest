param(
    [string]$Executable = (Join-Path $PSScriptRoot '../artifacts/DeskNest-win-x64/DeskNest.exe'),
    [string]$RuntimeDirectory,
    [string]$OutputRoot = [IO.Path]::GetTempPath(),
    [string]$ExtractDirectory
)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $Executable).Path
$output = Join-Path (Resolve-Path -LiteralPath $OutputRoot).Path ('DeskNest-smoke-' + [guid]::NewGuid().ToString('N'))

function Invoke-Smoke([string]$ProfilePath) {
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.Arguments = '--smoke-test "' + $ProfilePath + '"'
    if ($RuntimeDirectory) { $start.EnvironmentVariables['DOTNET_ROOT'] = (Resolve-Path -LiteralPath $RuntimeDirectory).Path }
    if ($ExtractDirectory) { $start.EnvironmentVariables['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = (Resolve-Path -LiteralPath $ExtractDirectory).Path }
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (-not $process.WaitForExit(45000)) {
            $process.Kill()
            throw 'DeskNest smoke timed out.'
        }
        return $process.ExitCode
    } finally { $process.Dispose() }
}

$exitCode = Invoke-Smoke $output
if ($exitCode -ne 0) {
    $log = Join-Path $output 'DeskNest.log'
    if ([IO.File]::Exists($log)) { Get-Content -LiteralPath $log }
    throw "Smoke failed with exit code $exitCode. Output: $output"
}
if ((Get-Content -LiteralPath (Join-Path $output 'smoke-result.txt') -Raw).Trim() -ne 'PASS') {
    throw 'Smoke result marker is missing or invalid.'
}

$gate = [Threading.Mutex]::new($false, 'Local\DeskNest.Smoke.v1')
$locked = $false
try {
    $locked = $gate.WaitOne(0)
    if (-not $locked) { throw 'Another DeskNest smoke test is already running.' }
    $secondProfile = $output + '-duplicate'
    $duplicate = Invoke-Smoke $secondProfile
    if ($duplicate -ne 2 -or [IO.Directory]::Exists($secondProfile)) {
        throw "Duplicate-instance check failed with exit code $duplicate."
    }
} finally {
    if ($locked) { $gate.ReleaseMutex() }
    $gate.Dispose()
}
Write-Output "PASS - WPF views, desktop storage and restore, settings, utility widgets and duplicate instance."
Write-Output "Smoke output: $output"

