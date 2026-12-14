# Setting up a Show: from Amazon's box to EchoPanel

This takes an Echo Show 5 (1st gen) from Fire OS to EchoPanel in five stages:

1. [Check the Show](#1-check-the-show) — the right model, on old enough firmware.
2. [Get into fastboot mode](#2-get-into-fastboot-mode) without letting Fire OS update.
3. [Unlock it](#3-unlock-it) with amonet-checkers, which installs TWRP recovery.
4. [Install LineageOS](#4-install-lineageos) 18.1 from TWRP.
5. [Install EchoPanel](#5-install-echopanel): the companion on your PC, which installs the app on the
   Show and makes it the home screen; then pair them.

After that the companion keeps both apps up to date: [Updates](#updates).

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
- A **Windows or Linux PC** for the unlock. The companion needs **Windows** (see stage 5).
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

That keeps adb listening on port 5555 across restarts. After the restart, unplug the cable, and
turn **Rooted debugging** off again (Settings → System → Advanced → Developer options): it was only
for the step above, and EchoPanel doesn't need it. The companion finds the Show from here on: its
**Add a Show** (stage 5) lists every Show on your network that has adb over Wi-Fi on.

If you'd rather not leave adb open on your network permanently, use `adb tcpip 5555` instead, which
lasts only until the next restart. The companion then can't update the Show while adb is off.

> [!NOTE]
> adb over Wi-Fi only obeys PCs the Show has allowed, but the connection isn't encrypted, and an
> allowed PC stays allowed: to forget them all, use **Revoke USB debugging authorizations** in
> Developer options. Keep the Show on your home network, not a guest or shared one, and leave
> Rooted debugging off.

## 5. Install EchoPanel

You install the companion on your Windows PC from
[EchoPanel's releases page](https://github.com/mikehole/EchoPanel/releases/latest), and the
companion installs the app on the Show. From then on it keeps both up to date (see
[Updates](#updates)).

### The companion

Download **EchoPanel-Companion-Setup.exe** and run it. It installs the companion for your Windows
account (no admin prompt) and starts it. It lives in the system tray; click its icon to open the
window. It's in the Start menu as **EchoPanel Companion**.

The installer isn't code-signed yet, so Windows SmartScreen may say it "protected your PC". Choose
**More info**, check the publisher line reads *Unknown publisher* for `EchoPanelCompanion`, then
**Run anyway**.

### Add the Show

In the companion, open **Panels → Add a Show**. It searches your network for Shows with adb over
Wi-Fi on (stage 4) and lists them; searching doesn't ask the Show anything. If yours isn't listed,
type its address under **Not listed?** (Settings → About tablet → IP address on the Show).

Choose **Install** next to your Show. The first time, the Show asks whether to allow this PC:

![The Show asking to allow USB debugging from the PC](images/show-allow-debugging.png)

Tick **Always allow from this computer** and tap **Allow**. (It says USB, but it means this
connection.) The companion then downloads the Show app from the release it matches, checks its
signature, installs it, makes it the Show's home screen, and opens it, asking it to pair with this
PC. If you turned **Rooted debugging** on in stage 4 and haven't turned it off yet, the companion
reminds you.

EchoPanel now starts when the Show boots, and the Home button returns to it. To get out of it,
swipe down from the top edge for the system bars and use the quick settings gear. To go back to
LineageOS's own launcher: Settings → Apps → Default apps → Home app.

If the Show already has EchoPanel from someone else's build, the companion asks before replacing
it, since replacing removes the old app's pairing and settings. A device that isn't an Echo Show 5
gets a warning first; EchoPanel is installed on it as an ordinary app, not as its home screen.

### Pair the Show with the companion

1. Installed with **Add a Show**, the Show starts pairing with that PC by itself: go to step 2.
   Otherwise EchoPanel opens on **Pair with your PC** and lists the PCs running the companion on
   your network. Tap yours.
2. The Show and the companion both show a **code**. If they match, approve it in the companion.
3. The Show now draws the companion's default layout, and keeps it when the PC is off. A new
   companion's layout is just the home page (clock and weather): add tiles to it under **Layout**.

If the Show can't find the PC, look at the companion's **Home** page under **Connection**. It
reports what Windows Firewall is doing: the companion needs TCP port 8790 open inbound, and your
network set to **Private**, not Public.

The link between them is TLS, and each side remembers the other's certificate from the pairing, so
another machine can't pretend to be your PC later.

### If you reinstall the companion

A reinstalled companion, or one whose settings were removed, is a new PC as far as the Show is
concerned: the Show keeps waiting for the old one, and draws its last layout meanwhile. Either:

- **From the companion:** **Panels → Add a Show**, and **Install** next to the Show. It updates
  EchoPanel if needed and asks the Show to pair with this PC. On the Show, tap **Pair**, then
  approve the code in the companion.
- **On the Show:** after two minutes without its PC, the line at the top left of the home page reads
  **Can't find** *your PC's name*. Tap it, then **Pair with another PC**, and pair as above.
  **Keep waiting** leaves it as it is, for a PC that's only asleep or switched off.

### Connect Home Assistant

In the companion, open **Home Assistant**:

1. It looks for Home Assistant on your network. Pick it, or type its address.
2. **Sign in with Home Assistant** opens Home Assistant's own login page in your browser. Or paste a
   long-lived access token, made in Home Assistant under your profile → Security.

The companion then gives each paired Show **its own** Home Assistant token. The Show talks to Home
Assistant directly from then on, so Home Assistant tiles keep working with the PC off.

To make widgets and actions from what Home Assistant has, open **Actions and widgets → Import from
Home Assistant**: tick the lights, switches, scenes and so on you want, and **Import**. Then add them
to the Show under **Layout**.

You're done. [Features](features.md) covers what to put on the Show.

### Without the companion

To install the Show app by hand instead, download **EchoPanel-Show-arm.apk** from the same release
(the Show's build: its userspace is 32-bit ARM), then, from the folder you saved it to:

```powershell
adb connect <show-address>:5555
adb install EchoPanel-Show-arm.apk
adb shell cmd package set-home-activity com.mikehole.echopanel/com.mikehole.echopanel.MainActivity
adb shell am start -n com.mikehole.echopanel/com.mikehole.echopanel.MainActivity
```

Then pair it as above.

## Updates

Every change to EchoPanel is published as a new release. The companion looks for one when it
starts and every six hours after; **Check for updates**, under **Updates** at the bottom of its
**Home** page, looks straight away, and says which version this is and when it last looked. When
there is one it says so, in a Windows notification and at the top of its **Home** page. **What's
new** lists the changes. **Update** then:

1. downloads the new companion and the Show app, and checks the Show app against the release's
   `SHA256SUMS.txt`;
2. closes, updates itself and starts again;
3. updates each paired Show over adb, one at a time, as each one is connected. The Show's pairing,
   layout, Home Assistant access and settings stay as they are, and EchoPanel stays its home
   screen.

The first time it updates a Show, the Show asks whether to **allow USB debugging** from this PC
(over the network, despite the name). Tick **Always allow** and tap **Allow**. That's the only
time it asks.

Each Show's page in the companion (**Panels**) has an **EchoPanel on the Show** section: the build
the Show has, the last update's outcome, an **Update** button, and the adb port if you moved it
from 5555. **Home** offers **Update all Shows** when a Show is behind the companion.

If a Show is off or unreachable when the companion updates, it's updated the next time it
connects. If it says *Installed from another PC's build*, the Show's app was signed by someone
else's build (see below): Android won't update an app with a different signer, so either update it
the way it was installed, or uninstall it on the Show and install the release's (which means
pairing again). Once that's done, press **Update** on the Show's page to try again.

## Building it yourself

To change EchoPanel, build both apps from source on a Windows PC.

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
./deploy.ps1 -Device <show-address>:5555 -Configuration Release
```

This builds the panel, installs it over Wi-Fi and starts it. Set `$env:ECHOPANEL_DEVICE` once to
leave off `-Device`. Run it again after any change. Its version is the checkout's commit count, so
it refuses to install over a newer build (`git pull` first).

Your build is signed with your PC's own Android debug key, which isn't the key the releases are
signed with. A Show running your build can't take a release's update (the companion says *Installed
from another PC's build*; **Panels → Add a Show** can replace it with the release, after asking). The other way round, the build tools would quietly uninstall the release
to install yours, losing the Show's pairing and settings, so `deploy.ps1` checks the installed app's
signer first and stops if it isn't yours.

### Install the companion you built

Close the running companion first (tray icon → Exit), then:

```powershell
./install-companion.ps1
```

It builds the companion, packs it as a release would, and runs its installer, which replaces the
installed companion and keeps its pairings and settings. `dotnet run --project src/EchoPanel.Companion`
runs a debug build instead, which is a second companion with its own pairings on port 8791: see the
README.

### Releases

A push to `main` runs [`.github/workflows/release.yml`](../.github/workflows/release.yml), which
tests, builds and signs the Show app (ARM, and x86_64 for the emulator), packs the companion with
[Velopack](https://velopack.io), and publishes it all as release `v1.0.<commit count>`. Changes to
`docs/` and Markdown files only don't make a release. Signing the Show app needs four repository
secrets: `ANDROID_SIGNING_KEYSTORE` (the keystore, base64), `ANDROID_SIGNING_STORE_PASSWORD`,
`ANDROID_SIGNING_KEY_ALIAS` and `ANDROID_SIGNING_KEY_PASSWORD`. Every release has to be signed with
the same key, or installed Shows can't take its update.

## Getting back

- **Reinstall LineageOS** (or a newer build): TWRP, then stage 4 again.
- **Back to Fire OS:** possible from TWRP with a Fire OS image, but outside what this guide covers.
  Ask in the XDA thread, and don't flash anything to the bootloader partitions while trying.
- **Remove EchoPanel only:** Settings → Apps → EchoPanel → Uninstall, after choosing another home app.
