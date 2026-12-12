# Builds the companion (Release) from this checkout, packs it with Velopack, and runs the Setup it makes:
# the same installer a release publishes, so this PC gets the companion exactly as other people do.
# It installs for this Windows user in %LOCALAPPDATA%\EchoPanelCompanion, adds it to Start and to
# Settings -> Apps, and starts it. Pairings and layouts stay in %LOCALAPPDATA%\EchoPanel, which neither
# installing nor uninstalling touches. Quit the companion first.
#
#   ./install-companion.ps1
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\EchoPanel.Companion\EchoPanel.Companion.csproj'

if (Get-Process EchoPanel.Companion -ErrorAction SilentlyContinue) {
    throw "The companion is running. Quit it from its tray icon, then run this again."
}

# The version: 1.0.<commit count>, as Directory.Build.props works it out, passed on so both agree.
$build = (git -C $PSScriptRoot rev-list --count HEAD).Trim()
if ($build -notmatch '^\d+$') { throw "Couldn't count this checkout's commits (git rev-list): $build" }
$version = "1.0.$build"

# An ordinary Release build, self-contained (set in the project), not `dotnet publish -r win-x64`, which
# hands the runtime to EchoPanel.UI's Android target as well and fails restoring Mono packs.
$tfm = 'net10.0-windows10.0.19041.0'
dotnet build $project -c Release -f $tfm "-p:EchoPanelBuildNumber=$build"
if ($LASTEXITCODE -ne 0) { throw "The build failed; nothing was installed." }
$output = Join-Path $PSScriptRoot "src\EchoPanel.Companion\bin\Release\$tfm\win-x64"
if (-not (Test-Path (Join-Path $output 'EchoPanel.Companion.exe'))) { throw "No build output in $output." }

# Velopack's packer, at the version in dotnet-tools.json.
dotnet tool restore | Out-Null
$releases = Join-Path $PSScriptRoot 'artifacts\companion'
dotnet vpk pack --packId EchoPanelCompanion --packVersion $version --packDir $output `
    --mainExe EchoPanel.Companion.exe --packTitle 'EchoPanel Companion' --packAuthors 'mikehole' `
    --icon (Join-Path $PSScriptRoot 'src\EchoPanel.Companion\Resources\Tray\tray.ico') --outputDir $releases
if ($LASTEXITCODE -ne 0) { throw "Packing failed; nothing was installed." }

# Wait for the Setup itself, not for the companion it starts.
$setup = Start-Process (Join-Path $releases 'EchoPanelCompanion-win-Setup.exe') -PassThru
$setup.WaitForExit()
if ($setup.ExitCode -ne 0) { throw "Setup failed (exit $($setup.ExitCode))." }

Write-Host ""
Write-Host "Installed EchoPanel Companion $version in $env:LOCALAPPDATA\EchoPanelCompanion"
Write-Host "Start it from the Start menu: EchoPanel Companion. Remove it from Settings -> Apps."
