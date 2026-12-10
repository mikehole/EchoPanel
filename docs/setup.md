# Setting up a Show: from Amazon's box to EchoPanel

This takes an Echo Show 5 (1st gen) from Fire OS to EchoPanel in five stages:

1. [Check the Show](#1-check-the-show) — the right model, on old enough firmware.
2. [Get into fastboot mode](#2-get-into-fastboot-mode) without letting Fire OS update.
3. [Unlock it](#3-unlock-it) with amonet-checkers, which installs TWRP recovery.
4. [Install LineageOS](#4-install-lineageos) 18.1 from TWRP.
5. [Install EchoPanel](#5-install-echopanel), make it the home screen and pair it with the companion.

Stages 2 and 3 are the dangerous ones. Stages 4 and 5 can be redone as often as you like.

> [!CAUTION]
> **Unlocking can permanently brick the Show.** Most units have no low-level recovery mode to fall
> back on, so a failure during the unlock may not be fixable. You do this at your own risk; neither
> this project nor the people who wrote the unlock are responsible for what happens to your device.
>
> - Use only the tools and files named here, for this model only.
> - **Never flash or modify the bootloader (LK), preloader, TZ or any other critical partition.**
>   Nothing in this guide asks you to. Fire OS or LineageOS images go on through TWRP only.
> - Keep the Show on its power adapter from start to finish.
> - Read each stage to the end before starting it.

The unlock is the work of R0rt1z2 (Rortiz2), k4y0z and bengris32, building on xyz`'s original amonet.
Its own instructions live in the
[amonet-checkers XDA thread](https://xdaforums.com/t/unlock-root-twrp-unbrick-amazon-echo-show-5-1st-gen-2019-checkers.4762900/).
**Read that thread's first post too.** Where it and this guide disagree, the thread wins: it is
maintained by the people who wrote the tool, and it will be updated when things change. This guide
is the path that was followed for EchoPanel's own Show, written out end to end.

## What you need

- An **Echo Show 5, 1st gen** (model H23K37) on **Fire OS older than 6575.1**. See
  [Which Echo](device.md) for how to tell.
- Its **power adapter**.
- A **micro-USB data cable**. Some cables carry power only; if the PC never notices the Show,
  try another cable.
- A **Windows or Linux PC** for the unlock. Building EchoPanel needs **Windows** (see stage 5).
- [Android platform tools](https://developer.android.com/tools/releases/platform-tools)
  (`adb` and `fastboot`) on the PC, on your `PATH`.
- On Windows, a USB driver for the Show: the Kindle Fire driver, or
  [Google's USB driver](https://developer.android.com/studio/run/win-usb). Google's driver was the
  one used here.
- About an hour, most of it waiting.

## 1. Check the Show

**If the Show is new, or hasn't been switched on for a long time, skip this check.** Don't set it up
at all: setting it up connects it to Wi-Fi, and it will update itself to a version that can't be
unlocked. Go straight to stage 2. The unlock script checks the bootloader for you before it writes
anything.

**If the Show is already in use**, on the Show open Settings → Device Options → About Device and
read the Fire OS version.

- **Below 6575.1:** carry on. Disconnect the Show from Wi-Fi now (forget the network) so it can't
  update before you're done.
- **6575.1 or later:** stop. This method won't work on it.

## 2. Get into fastboot mode

1. Unplug the Show's power.
2. Hold **all three buttons** on top (volume up, volume down and mute) together.
3. Still holding them, plug the power back in.
4. Keep holding until the screen shows `=> FASTBOOT mode...`, then let go.
5. Connect the Show to the PC with the micro-USB cable.

The Show never boots Fire OS on the way to this screen, so it can't update itself.

**On Windows**, the Show may appear in Device Manager as an unknown "Android" device with a yellow
warning. Install the driver by hand:

1. In Device Manager, right-click the **Android** device and choose **Update driver**.
2. Choose **Browse my computer for drivers**, then **Let me pick from a list of available drivers**.
3. Choose **Have Disk…** and point it at `android_winusb.inf` from Google's USB driver.
4. Pick **Android ADB Interface** and accept the warning.

Check that the PC can see it:

```powershell
fastboot devices
```

One line with a serial number means you're ready.

## 3. Unlock it

Download the current **amonet-checkers** release (`amonet-checkers-v2.0.2.zip` at the time of
writing) from the attachments of the first post in the
[XDA thread](https://xdaforums.com/t/unlock-root-twrp-unbrick-amazon-echo-show-5-1st-gen-2019-checkers.4762900/).
XDA asks you to sign in before it lets you download attachments. Extract the zip to a folder of its
own.

With the Show still on its FASTBOOT screen and connected:

- **Windows:** double-click `fastbrick.bat` in the extracted folder.
- **Linux:** open a terminal in the extracted folder and run `./fastbrick.sh`.

The script reads the Show before it does anything. It should report:

- `Detected: CHECKERS - Echo Show 5 1st Generation - 2019`
- the bootloader (LK) build, a date from 2019 or so, and
- the payload it will use.

Then it asks you to type `YES`.

**Don't type YES** if it names any other device, says the device is patched, or refuses the
bootloader build. At that point nothing has been written, and you can unplug the Show and walk
away. In particular:

- **eMMC read-only:** the Show's storage has failed. The unlock can't help.
- **Device mismatch:** this isn't a 1st gen Show 5, or isn't one the tool recognises.
- **Patched / bootloader too new:** the Show updated to 6575.1 or later.

Once you type `YES`:

- After a 10-second grace period, **don't touch anything**: not the Show, the cable or the window.
  If the Show's own screen gives instructions, follow them.
- It may sit at `Sending payload...` for a while, retrying. Nothing is written until that succeeds.
- The whole thing can take **up to five minutes**. The Show then reboots into **TWRP**, the
  recovery the unlock installs.

From now on the buttons work differently. See [Buttons after the unlock](device.md#buttons-after-the-unlock):
hold **volume up only** while plugging in power to get back to TWRP.

## 4. Install LineageOS

EchoPanel runs on R0rt1z2's **LineageOS 18.1** build for `checkers` (Android 11). Download the
release zip from the
[LineageOS 18.1 checkers v0.7 release](https://github.com/amazon-oss/releases/releases/tag/lineage-18.1-checkers-v0.7)
(`lineage-18.1-20260904-UNOFFICIAL-checkers.zip`). Its XDA thread has the build's notes and known
issues. v0.7 is the build EchoPanel is tested on; newer ones will probably work but haven't been
tried.

> [!WARNING]
> This **erases everything on the Show**: Fire OS, its apps and its data. TWRP stays, so you can come
> back to this stage and reinstall at any time.

With the Show in TWRP and connected over USB (on Windows it may need the driver again, as in
stage 2), check that `adb` can reach it:

```powershell
adb devices
```

It should list one device in `recovery`. Then wipe the Show, copy the zip across, check it arrived
intact, and install it. TWRP accepts these as commands over `adb`, so you don't need to tap through
its menus:

```powershell
adb shell twrp format data
adb shell twrp wipe cache
adb shell twrp wipe dalvik
adb push lineage-18.1-20260904-UNOFFICIAL-checkers.zip /data/lineage.zip
adb shell md5sum /data/lineage.zip
```

Compare that checksum with the zip on your PC (on Windows,
`(Get-FileHash -Algorithm MD5 lineage-18.1-20260904-UNOFFICIAL-checkers.zip).Hash`). If they match:

```powershell
adb shell twrp install /data/lineage.zip
adb shell rm /data/lineage.zip
adb reboot
```

The first start takes several minutes on the LineageOS animation. Then:

1. Go through LineageOS setup and **join your Wi-Fi**. Skip anything to do with accounts.
2. Open **Settings → About tablet** and tap **Build number** seven times, until it says you are a
   developer.
3. Open **Settings → System → Advanced → Developer options** and turn on **USB debugging**.
   Turn on **Rooted debugging** as well; the next step needs it.
4. With the USB cable connected, the Show asks whether to allow USB debugging from this PC. Tick
   **Always allow** and tap **Allow**.

### adb over Wi-Fi

EchoPanel is installed over the network, so the Show can sit wherever it's going to live. Find its
address under Settings → About tablet → IP address (or on your router), then, still over USB:

```powershell
adb root
adb shell setprop persist.adb.tcp.port 5555
adb reboot
```

That keeps adb listening on port 5555 across restarts. After the restart, unplug the cable and:

```powershell
adb connect <show-address>:5555
```

If you'd rather not leave adb open on your network permanently, use `adb tcpip 5555` instead, which
lasts only until the next restart.

> [!NOTE]
> With adb over Wi-Fi left on, anyone on your network with adb can control the Show. On a home
> network that's usually acceptable; on a shared one, use `adb tcpip` and turn it on only when
> you need it.

## 5. Install EchoPanel

There are no prebuilt downloads yet, so EchoPanel is built from source on a Windows PC. The same
PC runs the companion app that designs the Show's layout.

### Build tools, once

From an admin prompt:

```powershell
dotnet workload install maui-android maui-windows
winget install Microsoft.OpenJDK.17
```

(Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) first if you don't have it.)
Then, from the repository's folder, fetch the Android SDK into your profile:

```powershell
dotnet build src/EchoPanel.Panel -t:InstallAndroidDependencies "-p:AndroidSdkDirectory=$env:LOCALAPPDATA\Android\Sdk" -p:AcceptAndroidSDKLicenses=True
```

### Deploy to the Show

```powershell
./deploy.ps1 -Device <show-address>:5555
```

This builds the panel, installs it over Wi-Fi and starts it. Set `$env:ECHOPANEL_DEVICE` once to
leave off `-Device`. Run it again after any change.

### Make it the home screen

After the first install:

```powershell
adb shell cmd package set-home-activity com.mikehole.echopanel/com.mikehole.echopanel.MainActivity
```

EchoPanel now starts when the Show boots, and the Home button returns to it. To get out of it,
swipe down from the top edge for the system bars and use the quick settings gear. To go back to
LineageOS's own launcher: Settings → Apps → Default apps → Home app.

### Run the companion and pair

On the PC, install the companion:

```powershell
./install-companion.ps1
```

Then start **EchoPanel Companion** from the Start menu. It lives in the system tray; click its icon
to open the window. (`dotnet run --project src/EchoPanel.Companion` runs a debug build instead,
which is a second companion with its own pairings on port 8791: see the README.)

1. On the Show, EchoPanel opens on **Pair with your PC** and lists the PCs running the companion
   on your network. Tap yours.
2. The Show and the companion both show a **code**. If they match, approve it in the companion.
3. The Show now draws the companion's default layout, and keeps it when the PC is off.

If the Show can't find the PC, look at the companion's **Home** page under **Connection**. It
reports what Windows Firewall is doing: the companion needs TCP port 8790 open inbound, and your
network set to **Private**, not Public.

The link between them is TLS, and each side remembers the other's certificate from the pairing, so
another machine can't pretend to be your PC later. If you reinstall the companion, pair again.

### Connect Home Assistant

In the companion, open **Home Assistant**:

1. It looks for Home Assistant on your network. Pick it, or type its address.
2. **Sign in with Home Assistant** opens Home Assistant's own login page in your browser. Or paste a
   long-lived access token, made in Home Assistant under your profile → Security.

The companion then gives each paired Show **its own** Home Assistant token. The Show talks to Home
Assistant directly from then on, so Home Assistant tiles keep working with the PC off.

You're done. [Features](features.md) covers what to put on the Show.

## Getting back

- **Reinstall LineageOS** (or a newer build): TWRP, then stage 4 again.
- **Back to Fire OS:** possible from TWRP with a Fire OS image, but outside what this guide covers.
  Ask in the XDA thread, and don't flash anything to the bootloader partitions while trying.
- **Remove EchoPanel only:** Settings → Apps → EchoPanel → Uninstall, after choosing another home app.
