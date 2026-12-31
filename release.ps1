# Builds the plugin on this PC, which needs the game, and publishes the dll as a GitHub release.
#   .\release.ps1           a pre-release of the current commit, tagged dev-<short sha>
#   .\release.ps1 0.2.0     the public release 0.2.0, from master only
#   -DryRun                 checks, tests and builds, but publishes nothing
param(
    [Parameter(Position = 0)][string]$Version,
    [string]$GameDir = 'G:\SteamLibrary\steamapps\common\Nuclear Option',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

function Stop-Release([string]$Message) {
    Write-Host "Release failed: $Message" -ForegroundColor Red
    exit 1
}

# A stale value of this variable breaks dotnet.
Remove-Item env:MSBuildSDKsPath -ErrorAction SilentlyContinue

foreach ($tool in 'git', 'gh', 'dotnet') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
        Stop-Release "$tool was not found."
    }
}
if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') {
    Stop-Release "'$Version' is not a version like 0.2.0. Leave it out for a development build."
}

Push-Location $PSScriptRoot
try {
    # What goes into the dll must be exactly what the tag points at.
    if (git status --porcelain -- src tests Directory.Build.props) {
        Stop-Release 'there are uncommitted changes. Commit or stash them first.'
    }
    git fetch --quiet origin
    if ($LASTEXITCODE -ne 0) { Stop-Release 'could not reach GitHub.' }
    $sha = git rev-parse HEAD
    $short = git rev-parse --short HEAD
    if (-not (git branch --remotes --contains $sha)) {
        Stop-Release "commit $short is not on GitHub. Push it first."
    }
    if ($Version -and $sha -ne (git rev-parse origin/master)) {
        Stop-Release 'a public release is built from master as it is on GitHub. Switch to it and pull.'
    }
    $tag = if ($Version) { $Version } else { "dev-$short" }
    if (git ls-remote --tags origin "refs/tags/$tag") {
        Stop-Release "the release $tag already exists."
    }

    dotnet test tests\Core.Tests -c Release --nologo
    if ($LASTEXITCODE -ne 0) { Stop-Release 'the tests failed.' }

    $build = @('src\Plugin\Plugin.csproj', '-c', 'Release', '--no-incremental', '--nologo',
        "-p:GameDir=$($GameDir.TrimEnd('\'))", "-p:CommitSha=$short")
    if ($Version) { $build += "-p:Version=$Version" }
    dotnet build @build
    if ($LASTEXITCODE -ne 0) { Stop-Release 'the build failed.' }
    $dll = 'src\Plugin\bin\Release\net472\NOStrategicOverlay.dll'

    if ($DryRun) {
        Write-Host "Dry run: built $dll for release $tag, published nothing."
        return
    }

    $release = @($tag, $dll, '--target', $sha, '--title', $tag)
    if ($Version) {
        $release += @('--latest', '--generate-notes')
    }
    else {
        $release += @('--prerelease', '--notes', "Development build of $short.")
    }
    gh release create @release
    if ($LASTEXITCODE -ne 0) { Stop-Release 'GitHub did not accept the release.' }
}
finally {
    Pop-Location
}
