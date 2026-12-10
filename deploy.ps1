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
# Always an .apk, never the Release default .aab: deploying an app bundle uninstalls the app first
# (.NET for Android's _DeployAppBundle), which deletes its pairing, Home Assistant access and settings,
# so the Show has to be paired again. An .apk is installed over the old one and keeps them.
dotnet build "$PSScriptRoot\src\EchoPanel.Panel\EchoPanel.Panel.csproj" -t:Run -f net10.0-android -c $Configuration `
    -p:AndroidPackageFormat=apk `
    "-p:AndroidSdkDirectory=$env:LOCALAPPDATA\Android\Sdk" "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:AdbTarget=-s $Device"
