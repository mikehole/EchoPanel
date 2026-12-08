# EchoPanel

A touch panel for an unlocked Amazon Echo Show, written in .NET MAUI. It runs as the Show's home
screen, draws its own layout on the device itself and will talk to Home Assistant directly. There is
no dashboard server and no streamed UI: Home Assistant supplies the data, the Show does the drawing.

Status: early. The app runs full screen as the launcher. Taps change only what is drawn, using
sample tiles (`Models/SampleData.cs`); the Home Assistant connection is next.

## What it looks like

- **Home page:** the clock, date and weather on the left, six tiles on the right.
- **More pages:** swipe left for pages of eight tiles each, with dots along the bottom showing which
  page is up. After two minutes on another page the panel slides back home.
- **Tiles:** a toggle (light, switch, lock) lights up in its own colour when on. An action (scene,
  script) lights up for a moment when tapped. A sensor shows its reading. Every tap gives a quick
  press-in.
- **Icons:** Material Design Icons, named as Home Assistant names them (`mdi:lightbulb`), so an
  entity's own icon can be used as it is.

## The device

Built and tested on an **Echo Show 5, 1st gen (2019, `checkers`)** running LineageOS 18.1
(Android 11). Getting there means unlocking the Show with
[amonet-checkers](https://xdaforums.com/t/unlock-root-twrp-unbrick-amazon-echo-show-5-1st-gen-2019-checkers.4762900/)
and installing R0rt1z2's LineageOS 18.1 build from TWRP. Follow that thread exactly; it is the
part that can brick a device.

Things about this hardware the project depends on:

- **The userspace is 32-bit** (`armeabi-v7a`) even though the kernel is 64-bit. .NET 10 no longer
  builds 32-bit ARM by default, so the project sets `<RuntimeIdentifiers>android-arm</RuntimeIdentifiers>`.
  Without it the install fails with `IncompatibleCpuAbiException`.
- **The screen is 960×480** landscape at a density of about 1.22.
- **Buttons after the unlock:** hold only *Volume Up* while plugging in power for TWRP, only
  *Volume Down* for fastboot. The old three-button combination no longer works.

## Building

Needs Windows with the .NET 10 SDK, then once, from an admin prompt:

```powershell
dotnet workload install maui-android
winget install Microsoft.OpenJDK.17
```

and once, from this folder, to fetch the Android SDK into your profile:

```powershell
dotnet build EchoPanel -t:InstallAndroidDependencies -f net10.0-android "-p:AndroidSdkDirectory=$env:LOCALAPPDATA\Android\Sdk" -p:AcceptAndroidSDKLicenses=True
```

## Deploying over Wi-Fi

On the Show, turn on Developer options → USB debugging, connect USB once and run `adb tcpip 5555`.
Then:

```powershell
./deploy.ps1 -Device <show-address>:5555
```

`adb tcpip` lasts until the Show reboots.

## Making it the home screen

The app declares itself a HOME activity. After the first install:

```powershell
adb shell cmd package set-home-activity com.mikehole.echopanel/com.mikehole.echopanel.MainActivity
```

It then starts on boot and the Home button returns to it. To leave it: swipe down from the top edge
for the system bars, then the quick settings gear. To go back to the normal launcher: Settings → Apps
→ Default apps → Home app.

## Licence

MIT, see [LICENSE](LICENSE). The bundled fonts keep their own licences: Material Design Icons under
Apache 2.0 and Open Sans under the SIL Open Font License. See
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
