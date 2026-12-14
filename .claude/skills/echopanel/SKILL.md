---
name: echopanel
description: Use when working in the EchoPanel repository, or on an Echo Show 5 (checkers) running EchoPanel - building or deploying the panel app or the Windows companion, adding tiles, PC parts or Home Assistant features, debugging pairing, adb, Zoom or Home Assistant problems, or helping someone unlock and set up a Show.
---

# EchoPanel

EchoPanel is two .NET 10 MAUI apps sharing a core library:

- **Panel** (`src/EchoPanel.Panel`): an Android app that is the home screen of an unlocked Echo
  Show 5 1st gen (`checkers`, LineageOS 18.1, Android 11, 32-bit userspace, 960 × 480).
- **Companion** (`src/EchoPanel.Companion`): a Windows tray app that designs layouts, sends them to
  paired Shows over TLS, and carries out PC and Zoom commands for them.

The Show talks to Home Assistant directly with its own token; the companion only issues it.

User-facing docs: `README.md`, `docs/device.md` (which Echo, firmware cutoff, buttons),
`docs/setup.md` (unlock → LineageOS → EchoPanel), `docs/features.md`. Code map:
[references/codebase.md](references/codebase.md).

## Safety rules for a real Show

These protect hardware that may not be recoverable, and hold even when the user asks otherwise.
For anything about the unlock or a broken Show, the
[amonet-checkers XDA thread](https://xdaforums.com/t/unlock-root-twrp-unbrick-amazon-echo-show-5-1st-gen-2019-checkers.4762900/)
outranks this skill and the docs: its authors maintain the tool.

1. **Never write the bootloader (LK), preloader, TZ, or any other critical partition**, and never
   suggest `fastboot flash` to them. Most `checkers` units have no BROM recovery; a bad write there
   is a permanent brick. OS images go on through TWRP only (`docs/setup.md` stage 4). If asked to
   write one, decline, and work through "A Show that won't boot" below instead.
2. **The unlock (`fastbrick.bat` / `fastbrick.sh`) is the user's to run**, after they have read the
   XDA thread. Explain what the script will print and when to type `YES` (`docs/setup.md` stage 3);
   don't run it for them.
3. **Fire OS 6575.1 and later can't be unlocked**, and a Show on Fire OS updates itself as soon as
   it's online. A Show that has never been set up (new, or factory reset) must not be set up: it
   goes straight to fastboot, and the unlock script refuses a too-new bootloader before writing
   anything. A Show that is already set up: keep it off Wi-Fi and read Settings → Device Options →
   About Device first. Second-hand units may be either; treat one that's already set up as
   possibly too new.
4. **Don't tap tiles on the Show or press Test in the companion** to check your work unless the user
   says so. Tiles switch real lights, lock or shut down the PC, and leave meetings.
5. **Deploying to the Show changes what's on someone's wall.** Ask before each deploy.

## Build, test, deploy

```powershell
dotnet test tests/EchoPanel.Core.Tests                    # the core; no device needed
dotnet build src/EchoPanel.Companion -f net10.0-windows10.0.19041.0
dotnet run --project src/EchoPanel.Companion             # the debug companion, beside the installed one
./install-companion.ps1                                    # packs and installs the Release companion (Velopack)
./deploy.ps1 -Device <show-address>:5555                   # or set $env:ECHOPANEL_DEVICE
```

- **Pushing to `main` publishes a release** (`.github/workflows/release.yml`, unless only `docs/` or
  Markdown changed): installed companions offer it, update themselves, then install it on their
  Shows. Push only when the user says so.
- **The website is `site/`** (Astro), served at echopanel.mikehole.com. A push to `main` that
  changes `site/` deploys it (`.github/workflows/site.yml`, Cloudflare Pages project `echopanel`)
  and never publishes a release. Run `npm run build` then `npm run check` in `site/` before pushing.
- **Versions are `1.0.<git rev-list --count HEAD>`** (`Directory.Build.props`, overridable with
  `-p:EchoPanelBuildNumber=`), the Android `versionCode` included. `deploy.ps1` refuses to install a
  lower build than the Show has. Never install a lower build on a Show any other way: userdebug
  LineageOS accepts the downgrade silently.
- **Release APKs are signed with the release key** (secrets `ANDROID_SIGNING_*`); local builds with
  this PC's debug key. The release key is this PC's debug keystore, so here they match; on another
  PC a Show updated by one can't take the other (`SignatureMismatch` in the companion).

- **A debug companion is a separate companion** (`CompanionFiles.cs`): `%LOCALAPPDATA%\EchoPanel.Debug`,
  port 8791 (`PanelLink.DebugPort`), named "<machine> (debug)", titled "EchoPanel Companion (debug)"
  (the `CompanionTitle` build property, read back as `CompanionFiles.Title`). Its first start copies the installed
  one's layouts, tiles and pictures, never `homeassistant.json` or `echomuse.json`: `SyncShows`
  deletes the HA tokens of Shows a companion doesn't know, so a copy would delete the live Shows'.
  Every companion file path goes through `CompanionFiles.File`; don't add one that doesn't.
- **Close that build's running companion before building it.** A running `EchoPanel.Companion.exe`
  locks its own output folder and the build fails with a file-in-use error. The installed one runs
  from `%LOCALAPPDATA%\EchoPanelCompanion\current` (Velopack) and doesn't get in the way; its data
  stays in `%LOCALAPPDATA%\EchoPanel`. Close it before `install-companion.ps1`, which refuses
  otherwise.
- `deploy.ps1` finds JDK 17 under `C:\Program Files\Microsoft` when `JAVA_HOME` isn't set, connects
  adb and runs `-t:Run` on the panel. The live Show gets `-Configuration Release`.
- **Always deploy an `.apk` (`-p:AndroidPackageFormat=apk`, which `deploy.ps1` passes), never the
  Release default `.aab`.** Deploying an app bundle uninstalls the app first, which deletes the Show's
  pairing, Home Assistant access and settings, so it has to be paired again. Check after a deploy:
  `dumpsys package com.mikehole.echopanel` should show the same `firstInstallTime` as before.
- `./emulator.ps1` runs the debug panel on an x86_64 Android 11 emulator (`EchoShow5`, 960 × 480,
  density 196), building it with `-p:ForEmulator=true` (android-x64). It needs no permission to
  deploy, so prefer it for checking UI work. mDNS doesn't cross the emulator's NAT, so that build
  (`EMULATOR` constant, `CompanionFinder.cs`) lists only "This PC (debug companion)" at
  `10.0.2.2:8791` and finds any paired id there: run the debug companion to pair it. Once it's paired, its tiles are as real as a Show's
  (rule 4 applies). Its adb serial is `emulator-5554` unless another emulator is running.
- The panel must keep `<RuntimeIdentifiers>android-arm</RuntimeIdentifiers>` for the Show. Without it the install
  fails with `IncompatibleCpuAbiException`: the Show's kernel is 64-bit but its userspace is 32-bit.
- Home screen after first install:
  `adb shell cmd package set-home-activity com.mikehole.echopanel/com.mikehole.echopanel.MainActivity`
- **Users install the Show app from the companion** (Panels → Add a Show, `ShowInstaller.cs`), not
  with adb. Its search only probes (never offers the PC's key, so no Allow prompt); **Install** on a
  real Show is an install on someone's wall: rule 5 applies, so don't press it unless told. It
  uninstalls only for Replace, after the user agrees in a dialog.

## Looking at the Show without touching it

```powershell
adb -s <show-address>:5555 exec-out screencap -p > show.png      # read-only
adb -s <show-address>:5555 logcat -d -t 300 | Select-String "echopanel|FATAL|monodroid"
```

To change page, swipe in the empty strip along the bottom (the page dots), which can't hit a tile:
`adb shell input swipe 800 470 150 470 250` (left) or `150 470 800 470` (right).

## The companion's files

`%LOCALAPPDATA%\EchoPanel\` (a debug build: `EchoPanel.Debug\`, the same files): `layouts.json` (all layouts), `tiles.json` (the catalog of widgets,
actions, shortcuts, meetings), `companion.json` (identity and pairings), `homeassistant.json`,
`link-certificate.protected` (DPAPI), `pictures\` (app icons by id).

**Saving in the companion sends the layout to every Show using it, immediately.** Before an
experiment that edits layouts or tiles, copy `layouts.json` and `tiles.json` aside, and put them
back afterwards (with the companion closed).

## A Show that won't boot

Work out where it is before doing anything. Each step only reads or boots; none writes partitions.

1. **Unplug power, hold volume up only, plug in.** TWRP appears → the unlock is intact. Reinstall
   LineageOS from TWRP (`docs/setup.md` stage 4). This fixes almost everything EchoPanel or
   LineageOS can break.
2. **No TWRP: hold volume down only while plugging in.** Fastboot appears → the unlock is intact
   but recovery is gone or broken. Stop and send the user to the XDA thread; don't flash
   anything yourself.
3. **Black screen, and it connects and disconnects from the PC over and over**: that's USB download
   (rescue) mode, usually from holding mute + volume down. Unplug, and try step 1 with no other
   button held.
4. **Nothing at all**, or step 3 with no buttons held: the XDA thread, and only its instructions.

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| Show lists no PCs when pairing | Companion not running; network set to Public; no inbound rule for TCP 8790. The companion's Home page reports the firewall state (`FirewallCheck.cs`). |
| Firewall reads open, still no PCs | Show and PC on different subnets or VLANs, or the router isolates Wi-Fi clients or drops multicast. Shows find the companion by mDNS (`_echopanel._tcp`, `MdnsAdvertiser.cs` / `CompanionFinder.cs`). |
| "If EchoPanel Companion was reinstalled, pair again" | The companion's certificate changed (new `link-certificate.protected`); the Show pinned the old one. Pair again. |
| Show reads "Can't find *PC*", or keeps an old layout after the companion was reinstalled | Its companion's identity (`companion.json`) is gone. Tap the line → Pair with another PC, or Panels → Add a Show → Install, which asks it to pair. Don't clear the Show's data for this. |
| `adb connect` refused after a reboot | Used `adb tcpip 5555`, which doesn't survive a reboot. Over USB: `adb root`, `adb shell setprop persist.adb.tcp.port 5555`. |
| Home Assistant tiles read Off for ~30 s after the panel restarts | Normal: waiting for the first state from Home Assistant's WebSocket. |
| Zoom tiles stuck or wrong after a Zoom update | Zoom renamed its accessibility names. `ZoomReader.cs` documents the names it expects (read via MSAA, not UI Automation). |
| No weather line on the home page | No town set for that Show (companion → Panels → Weather), or the Show can't reach `api.open-meteo.com`. A reading older than three hours is hidden on purpose (`WeatherReport.MaxAge`); `WeatherFeed.cs` retries every 5 minutes. |
| PC tiles offline | Companion not running, PC asleep, or the Show isn't paired. HA tiles still work. |

## Conventions

- Layout JSON is versioned (`PanelLayout.Version`); a panel refuses a version it doesn't know.
  New optional fields must be safe for an older panel to ignore. The existing ones are documented
  with what an older panel does with them.
- The companion fills in a tile's label, icon, colour and kind from the catalog before sending, so
  the panel never needs the catalog.
- Shortcut targets, scripts and meeting links stay on the PC. The Show sends only the catalog id
  (`TileDefinition.Uses`) to `/run`. Don't add anything that sends them to the Show.
- PC and Zoom work runs on the companion; `RunsOnPc` marks such tiles.
- Tests live in `tests/EchoPanel.Core.Tests` and cover the core only; UI is checked by screenshots.
