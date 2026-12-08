# EchoPanel

A touch panel for an unlocked Amazon Echo Show, written in .NET MAUI. It runs as the Show's home
screen, draws its own layout on the device itself and will talk to Home Assistant directly. There is
no dashboard server and no streamed UI: Home Assistant supplies the data, the Show does the drawing.

Status: early. The app runs full screen as the launcher with a test layout; the Home Assistant
connection and the real layout are next.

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

MIT, see [LICENSE](LICENSE). The bundled Open Sans fonts come from the MAUI template and are under
the SIL Open Font License.
