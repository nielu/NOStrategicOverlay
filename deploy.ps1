# Builds the plugin and copies it into the game. Close the game first.
param(
    [string]$GameDir = 'G:\SteamLibrary\steamapps\common\Nuclear Option'
)

$ErrorActionPreference = 'Stop'

function Stop-Deploy([string]$Message) {
    Write-Host "Deploy failed: $Message" -ForegroundColor Red
    exit 1
}

# A stale value of this variable breaks dotnet.
Remove-Item env:MSBuildSDKsPath -ErrorAction SilentlyContinue

# A trailing backslash would escape the closing quote of the argument.
$GameDir = $GameDir.TrimEnd('\')
$pluginDir = Join-Path $GameDir 'BepInEx\plugins'
if (-not (Test-Path -LiteralPath $pluginDir)) {
    Stop-Deploy "'$pluginDir' does not exist. Check -GameDir and that BepInEx 5 is installed."
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Stop-Deploy 'dotnet was not found. Install the .NET 8 SDK.'
}

$project = Join-Path $PSScriptRoot 'src\Plugin\Plugin.csproj'
dotnet build $project -c Release "-p:GameDir=$GameDir"
if ($LASTEXITCODE -ne 0) {
    Stop-Deploy 'the build failed, nothing was copied.'
}

$dll = Join-Path $PSScriptRoot 'src\Plugin\bin\Release\net472\NOStrategicOverlay.dll'
try {
    Copy-Item -LiteralPath $dll -Destination $pluginDir -Force
}
catch {
    Stop-Deploy "could not copy the dll (is the game running?): $($_.Exception.Message)"
}
Write-Host "Copied NOStrategicOverlay.dll to $pluginDir"
