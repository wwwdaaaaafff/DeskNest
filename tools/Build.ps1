param(
    [ValidateSet('Build', 'Test', 'Publish')]
    [string]$Task = 'Build',
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$localTools = Join-Path $root '.tools'
$localSdk = Join-Path $localTools 'dotnet/dotnet.exe'
$localPackages = Join-Path $localTools 'packages'
$dotnet = 'dotnet'
$previousCliHome = $env:DOTNET_CLI_HOME
$previousPackages = $env:NUGET_PACKAGES

Push-Location -LiteralPath $root
try {
    if (Test-Path -LiteralPath $localSdk -PathType Leaf) {
        $dotnet = $localSdk
        $env:DOTNET_CLI_HOME = $localTools
        if (Test-Path -LiteralPath $localPackages -PathType Container) {
            $env:NUGET_PACKAGES = $localPackages
        }
    }

    switch ($Task) {
        'Build' { & $dotnet build 'DeskNest.slnx' -m:1 }
        'Test' { & $dotnet test 'tests/DeskNest.Tests/DeskNest.Tests.csproj' -m:1 }
        'Publish' {
            if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/DeskNest-win-x64' }
            $publishArgs = @(
                'src/DeskNest/DeskNest.csproj', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true'
                '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true'
                '-p:DebugType=None', '-p:DebugSymbols=false', '-o', $OutputDirectory, '-m:1'
            )
            & $dotnet publish @publishArgs
        }
    }
    if ($LASTEXITCODE -ne 0) { throw "DeskNest $Task failed (exit code $LASTEXITCODE)." }
} finally {
    $env:DOTNET_CLI_HOME = $previousCliHome
    $env:NUGET_PACKAGES = $previousPackages
    Pop-Location
}
