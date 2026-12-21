$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'InstallerUi\InstallerUi.csproj'
$payload = Join-Path $root 'dist\EasyDock.Alpha-Setup-1.0.0.exe'
if (-not (Test-Path -LiteralPath $payload)) {
    throw "Missing Inno Setup backend: $payload"
}

# Same normal-integrity caches as build.ps1 (the workspace is Low integrity).
$env:NUGET_PACKAGES = Join-Path $env:LOCALAPPDATA 'EasyDockAlphaNuGet'
$env:DOTNET_CLI_HOME = Join-Path $env:LOCALAPPDATA 'EasyDockAlphaDotnet'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$publishDir = Join-Path $env:LOCALAPPDATA 'Programs\EasyDockAlpha\winui-installer-publish'
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsAppSDKSelfContained=true `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
    -o $publishDir --nologo -v:minimal
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$exe = Join-Path $publishDir 'EasyDock.Alpha-WinUI3-Setup-1.0.0.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Published WinUI installer not found: $exe" }
$target = Join-Path $root 'dist\EasyDock.Alpha-WinUI3-Setup-1.0.0.exe'
Copy-Item -LiteralPath $exe -Destination $target -Force
Write-Host ("WinUI installer: {0} ({1:N0} bytes)" -f $target, (Get-Item -LiteralPath $target).Length)
if ($args -contains '-CopyToDesktop') {
    $desktop = [Environment]::GetFolderPath('Desktop')
    Copy-Item -LiteralPath $target -Destination (Join-Path $desktop 'EasyDock.Alpha-WinUI3-Setup-1.0.0.exe') -Force
    Write-Host "Copied to $desktop"
}
