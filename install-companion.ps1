# Builds the companion (Release) and installs it for this Windows user, with a Start menu shortcut,
# so it can be started like any other app. Run it again to update; quit the companion first.
param([string]$Destination = "$env:LOCALAPPDATA\Programs\EchoPanel Companion")

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\EchoPanel.Companion\EchoPanel.Companion.csproj'

if (Get-Process EchoPanel.Companion -ErrorAction SilentlyContinue) {
    throw "The companion is running. Quit it from its tray icon, then run this again."
}

# An ordinary Release build: its output folder runs as it is (the app is unpackaged). Not
# `dotnet publish -r win-x64`, which hands the runtime to EchoPanel.UI's Android target as well and
# fails restoring Mono packs. A failed build leaves the installed copy as it was.
$tfm = 'net10.0-windows10.0.19041.0'
dotnet build $project -c Release -f $tfm
if ($LASTEXITCODE -ne 0) { throw "The build failed; nothing was installed." }
$staging = Join-Path $PSScriptRoot "src\EchoPanel.Companion\bin\Release\$tfm\win-x64"
if (-not (Test-Path (Join-Path $staging 'EchoPanel.Companion.exe'))) { throw "No build output in $staging." }

New-Item -ItemType Directory -Force $Destination | Out-Null
robocopy $staging $Destination /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying into $Destination failed (robocopy exit $LASTEXITCODE)." }
$exe = Join-Path $Destination 'EchoPanel.Companion.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'EchoPanel Companion.lnk'
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $Destination
$link.IconLocation = "$exe,0"
$link.Save()

Write-Host ""
Write-Host "Installed in $Destination"
Write-Host "Start it from the Start menu: EchoPanel Companion"
