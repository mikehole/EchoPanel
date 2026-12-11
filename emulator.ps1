# Run the debug panel on an Android emulator shaped like an Echo Show 5: no Show needed.
#
#   ./emulator.ps1              create the emulator if needed, start it, build, install and run
#   ./emulator.ps1 -NoDeploy    just start the emulator
#   ./emulator.ps1 -Recreate    throw the emulator away and make it again (wipes its data)
#
# The emulator runs Android 11 (API 30, as LineageOS 18.1 on the Show) at 960 x 480 and the Show's
# density. It is x86_64, so the panel is built for android-x64 here (ForEmulator) instead of the Show's
# android-arm.
# The first run downloads the emulator and its system image (about 1.5 GB) with sdkmanager.
param(
    [string]$Name = 'EchoShow5',
    [string]$Configuration = 'Debug',
    [switch]$NoDeploy,
    [switch]$Recreate
)
$ErrorActionPreference = 'Stop'

$sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:LOCALAPPDATA\Android\Sdk" }
$image = 'system-images;android-30;default;x86_64'
$adb = "$sdk\platform-tools\adb.exe"
$emulator = "$sdk\emulator\emulator.exe"

if (-not $env:JAVA_HOME) {
    $jdk = Get-ChildItem 'C:\Program Files\Microsoft' -Directory -Filter 'jdk-17*' -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $jdk) { throw 'No JDK 17 found: winget install Microsoft.OpenJDK.17, or set JAVA_HOME.' }
    $env:JAVA_HOME = $jdk.FullName
}

$tools = Get-ChildItem "$sdk\cmdline-tools" -Directory -ErrorAction SilentlyContinue |
    Sort-Object { if ($_.Name -eq 'latest') { [version]'999.0' } else { [version]($_.Name -replace '[^\d.]', '') } } -Descending |
    Select-Object -First 1
if (-not $tools) { throw "No Android command-line tools under $sdk\cmdline-tools." }
$sdkmanager = "$($tools.FullName)\bin\sdkmanager.bat"
$avdmanager = "$($tools.FullName)\bin\avdmanager.bat"

# The emulator and the Android 11 image. Licenses are not accepted here: if sdkmanager asks, run it yourself.
if (-not (Test-Path $emulator) -or -not (Test-Path "$sdk\system-images\android-30\default\x86_64")) {
    Write-Host 'Installing the emulator and the Android 11 system image...'
    $null | & $sdkmanager --install emulator $image
    if ($LASTEXITCODE) { throw 'sdkmanager failed. Accept the SDK licenses with: sdkmanager --licenses' }
}

$avdHome = if ($env:ANDROID_AVD_HOME) { $env:ANDROID_AVD_HOME } else { "$env:USERPROFILE\.android\avd" }
$config = "$avdHome\$Name.avd\config.ini"

if ($Recreate -and (Test-Path $config)) { & $avdmanager delete avd -n $Name | Out-Host }

if (-not (Test-Path $config)) {
    Write-Host "Creating the $Name emulator..."
    'no' | & $avdmanager create avd -n $Name -k $image --force | Out-Host
    if ($LASTEXITCODE) { throw 'avdmanager could not create the emulator.' }

    # The Show: 960 x 480 landscape at a density of about 1.22 (docs/device.md), with a microphone
    # for the voice tiles and the PC's keyboard for typing into it.
    $settings = [ordered]@{
        'hw.lcd.width' = '960'; 'hw.lcd.height' = '480'; 'hw.lcd.density' = '196'
        'hw.initialOrientation' = 'landscape'; 'hw.keyboard' = 'yes'; 'hw.audioInput' = 'yes'
        'hw.ramSize' = '2048'; 'hw.gpu.enabled' = 'yes'; 'hw.gpu.mode' = 'auto'
        'showDeviceFrame' = 'no'; 'skin.dynamic' = 'yes'; 'skin.name' = '960x480'; 'skin.path' = '_no_skin'
    }
    $lines = Get-Content $config | Where-Object { $settings.Keys -notcontains ($_ -split '=', 2)[0].Trim() }
    $lines += $settings.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }
    Set-Content $config $lines -Encoding ascii
}

# Already running? Each emulator answers `emu avd name` with the name it was started with.
function Find-Emulator {
    foreach ($line in & $adb devices) {
        if ($line -match '^(emulator-\d+)\s+device') {
            $serial = $Matches[1]
            if (((& $adb -s $serial emu avd name) | Select-Object -First 1).Trim() -eq $Name) { return $serial }
        }
    }
}

& $adb start-server | Out-Null
$serial = Find-Emulator
if (-not $serial) {
    Write-Host "Starting $Name..."
    # Not -WindowStyle Minimized: an emulator started minimized sends Windows only silence, all the
    # time it runs, although Android plays as normal. Minimizing it once it's up is fine.
    # -no-snapshot: a fresh boot every time. Resuming a snapshot brings back the panel's connections to
    # Home Assistant and EchoMuse as Android left them, but dead on the PC's side.
    Start-Process $emulator -ArgumentList '-avd', $Name, '-netdelay', 'none', '-netspeed', 'full', '-no-snapshot'
    $deadline = (Get-Date).AddMinutes(4)
    while (-not ($serial = Find-Emulator)) {
        if ((Get-Date) -gt $deadline) { throw "$Name didn't come up within 4 minutes." }
        Start-Sleep -Seconds 2
    }
}
while ((& $adb -s $serial shell getprop sys.boot_completed 2>$null) -ne '1') { Start-Sleep -Seconds 2 }
# The emulator's microphone hears only silence until it's told to use the PC's, on every start, so
# the voice tiles say "Didn't hear anything." This turns it on, as Extended controls → Microphone does.
& $adb -s $serial emu avd hostmicon | Out-Null
Write-Host "$Name is up as $serial, using this PC's microphone."

if ($NoDeploy) { return }

# Always an .apk, as in deploy.ps1: Release would otherwise build an app bundle, whose install
# uninstalls the app first (losing the pairing) and leaves native libraries packed.
dotnet build "$PSScriptRoot\src\EchoPanel.Panel\EchoPanel.Panel.csproj" -t:Run -f net10.0-android -c $Configuration `
    -p:ForEmulator=true -p:AndroidPackageFormat=apk "-p:AndroidSdkDirectory=$sdk" "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:AdbTarget=-s $serial"
if ($LASTEXITCODE) { throw 'The build or install failed.' }

# Be the home screen, as on the Show, so Home comes back to the panel.
& $adb -s $serial shell cmd package set-home-activity com.mikehole.echopanel/com.mikehole.echopanel.MainActivity | Out-Host
