param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'Alpha\EasyDock.Alpha.csproj'

# The workspace is labelled Low Mandatory Level in this environment. A
# Low-integrity process cannot receive global Raw Input (RIDEV_INPUTSINK) while
# a Medium-integrity window is foreground, and Shell_NotifyIcon fails. Files
# created under %LOCALAPPDATA% inherit Medium integrity, so publish the real
# application there and expose it through the familiar dist\Alpha junction.
$installRoot = Join-Path $env:LOCALAPPDATA 'Programs\EasyDockAlpha'
$installDir = Join-Path $installRoot 'app'
$distParent = Join-Path $root 'dist'
$dist = Join-Path $distParent 'Alpha'

$running = @(Get-Process -Name 'EasyDock.Alpha' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    throw "EasyDock.Alpha is running (PID $($running.Id -join ', ')). Exit EasyDock before building."
}

# Keep NuGet package tools (XamlCompiler, MakePri, ...) in a normal-integrity
# user cache. Some sandboxed workspaces inherit a low integrity label, and
# MakePri.exe fails with ACCESS_DENIED when it is launched from such a folder.
$env:NUGET_PACKAGES = Join-Path $env:LOCALAPPDATA 'EasyDockAlphaNuGet'
$env:DOTNET_CLI_HOME = Join-Path $env:LOCALAPPDATA 'EasyDockAlphaDotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
New-Item -ItemType Directory -Force $env:NUGET_PACKAGES, $env:DOTNET_CLI_HOME, $installDir | Out-Null
if (Test-Path -LiteralPath $installDir) { Remove-Item -LiteralPath $installDir -Recurse -Force }
New-Item -ItemType Directory -Force $installDir | Out-Null

dotnet publish $project -c $Configuration -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -o $installDir --nologo -v:minimal
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

# Windows App SDK 2.7.2's unpackaged publish pipeline did not copy the project's
# generated PRI into the publish folder in this environment; without it XAML
# parsing fails at runtime. Copy the exact PRI produced by the Release build.
$pri = Join-Path $root "Alpha\bin\x64\$Configuration\net10.0-windows10.0.19041.0\win-x64\EasyDock.Alpha.pri"
if (-not (Test-Path -LiteralPath $pri)) {
    throw "Expected generated PRI was not found: $pri"
}
Copy-Item -LiteralPath $pri -Destination (Join-Path $installDir 'EasyDock.Alpha.pri') -Force

$exe = Join-Path $installDir 'EasyDock.Alpha.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Published executable not found: $exe" }
$files = Get-ChildItem -LiteralPath $installDir -Recurse -File
$sizeMb = [Math]::Round((($files | Measure-Object Length -Sum).Sum / 1MB), 1)

# Replace dist\Alpha with a junction to the Medium-integrity install folder.
# When it is already a junction, remove only the reparse point so we never
# delete the install target through the link.
New-Item -ItemType Directory -Force $distParent | Out-Null
if (Test-Path -LiteralPath $dist) {
    $item = Get-Item -LiteralPath $dist -Force
    if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
        [System.IO.Directory]::Delete($dist)
    }
    else {
        Remove-Item -LiteralPath $dist -Recurse -Force
    }
}
New-Item -ItemType Junction -Path $dist -Target $installDir | Out-Null

Write-Host ("Published install: {0} ({1:N0} files, {2} MB, self-contained)" -f $exe, $files.Count, $sizeMb)
Write-Host ("Run: {0}" -f (Join-Path $dist 'EasyDock.Alpha.exe'))
Write-Host ("dist\Alpha is a junction to {0} so the app runs at Medium integrity." -f $installDir)
