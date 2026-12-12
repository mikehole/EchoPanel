# Build EchoPanel and install + start it on an Echo Show over Wi-Fi adb.
#
#   ./deploy.ps1 -Device 192.168.1.50:5555      (or set $env:ECHOPANEL_DEVICE once)
#
# The Show must already be listening for adb on the network (`adb tcpip 5555` over USB, which lasts
# until the next reboot). See README.md.
param(
    [string]$Device = $env:ECHOPANEL_DEVICE,
    [string]$Configuration = 'Debug'
)

if (-not $Device) { throw 'Give -Device <address:port> or set $env:ECHOPANEL_DEVICE.' }

if (-not $env:JAVA_HOME) {
    $jdk = Get-ChildItem 'C:\Program Files\Microsoft' -Directory -Filter 'jdk-17*' -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $jdk) { throw 'No JDK 17 found: winget install Microsoft.OpenJDK.17, or set JAVA_HOME.' }
    $env:JAVA_HOME = $jdk.FullName
}

adb connect $Device | Out-Host

# This checkout's build number (Directory.Build.props uses the same count), passed to the build so the
# two agree. Shows run userdebug images, where an install quietly replaces a newer build with an older
# one, so refuse that here.
$build = (git -C $PSScriptRoot rev-list --count HEAD).Trim()
if ($build -notmatch '^\d+$') { throw "Couldn't count this checkout's commits (git rev-list): $build" }
$package = adb -s $Device shell dumpsys package com.mikehole.echopanel
$installed = ($package | Select-String 'versionCode=(\d+)' | Select-Object -First 1).Matches.Groups[1].Value
if ($installed -and [int]$installed -gt [int]$build) {
    throw "The Show has EchoPanel build $installed; this checkout is build $build, which would be a downgrade. Update this checkout (git pull) first."
}

# The build is signed with this PC's Android debug key. When the app on the Show was signed with another
# key (a release, or another PC's build), -t:Run quietly uninstalls it and installs this one, which
# deletes the Show's pairing, Home Assistant access and settings. So compare the two first.
if ($installed) {
    $sdk = "$env:LOCALAPPDATA\Android\Sdk"
    $apksigner = Get-ChildItem "$sdk\build-tools" -Recurse -Filter apksigner.bat -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $apksigner) { throw "No apksigner under $sdk\build-tools, so the Show's app signer can't be checked." }
    $keystore = "$env:LOCALAPPDATA\Xamarin\Mono for Android\debug.keystore"
    $ours = if (Test-Path $keystore) {
        $list = & "$env:JAVA_HOME\bin\keytool.exe" -list -v -keystore $keystore -alias androiddebugkey -storepass android 2>$null
        (($list | Select-String 'SHA256:\s*([0-9A-F:]{95})').Matches.Groups[1].Value -replace ':', '').ToLowerInvariant()
    }
    $path = ((adb -s $Device shell pm path com.mikehole.echopanel) | Select-String '^package:(.+base\.apk)').Matches.Groups[1].Value
    if (-not $path) { throw "Couldn't find EchoPanel's APK on $Device to check its signer." }
    $pulled = Join-Path ([IO.Path]::GetTempPath()) "echopanel-installed-$PID.apk"
    try {
        adb -s $Device pull $path $pulled | Out-Null
        if ($LASTEXITCODE) { throw "Couldn't copy EchoPanel's APK from $Device to check its signer." }
        $certs = & $apksigner.FullName verify --print-certs $pulled
        $theirs = ($certs | Select-String 'certificate SHA-256 digest: ([0-9a-f]{64})' | Select-Object -First 1).Matches.Groups[1].Value
    }
    finally { Remove-Item $pulled -ErrorAction SilentlyContinue }
    if (-not $ours -or $theirs -ne $ours) {
        throw "EchoPanel on $Device is signed with another key ($theirs) than this PC's builds ($(if ($ours) { $ours } else { 'no debug key yet' })). Installing this build would uninstall it first and lose its pairing and settings. Update it the way it was installed (the companion, for a release), or uninstall it on the Show yourself if that's what you want."
    }
}

# Always an .apk, never the Release default .aab: deploying an app bundle uninstalls the app first
# (.NET for Android's _DeployAppBundle), which deletes its pairing, Home Assistant access and settings,
# so the Show has to be paired again. An .apk is installed over the old one and keeps them.
dotnet build "$PSScriptRoot\src\EchoPanel.Panel\EchoPanel.Panel.csproj" -t:Run -f net10.0-android -c $Configuration `
    -p:AndroidPackageFormat=apk "-p:EchoPanelBuildNumber=$build" `
    "-p:AndroidSdkDirectory=$env:LOCALAPPDATA\Android\Sdk" "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:AdbTarget=-s $Device"
