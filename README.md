# EchoPanel

A touch panel for an unlocked Amazon Echo Show 5, written in .NET MAUI. It replaces the Show's home
screen with tiles for Home Assistant, your Windows PC and Zoom, drawn on the Show itself. There is no
dashboard server and no web page in a kiosk browser. Home Assistant supplies the data, and the Show
does the drawing.

![EchoPanel's home page on an Echo Show 5](docs/images/show-home.png)

A **companion tray app** on the PC designs the layout and sends it to the Show, and carries out
anything the Show asks of the PC. Home Assistant tiles talk to Home Assistant directly, so they keep
working with the PC off.

```
 PC: companion (tray)  ── layout, over TLS ──▶  Show: panel
          ▲            ◀── PC commands ──────       │
          └──────────── Home Assistant ◀────────────┘
```

## What it does

- **Home Assistant**: lights, switches, locks, sensors, scenes and scripts. Hold a dimmable light for
  a brightness bar.
- **Your PC**: media keys and volume, copy and paste, screenshots, lock and power, CPU and memory,
  and shortcuts that open an app (or switch to it if it's already open), run a script, press keys,
  or move one app's sound between two outputs (Spotify to a Bluetooth speaker and back).
- **Zoom**: mute, camera, raise hand, share and leave, with live state, and tiles that join your own
  meetings.
- **Voice**: an **Assistant** tile makes the Show a voice satellite of
  [EchoMuse](https://github.com/wilbowes/EchoMuse), working like an Echo Dot's action button: tap
  to talk, and the answer comes back spoken through Home Assistant's Assist, follow-up questions
  included. **Dictate** types what you say on the PC.
- **Pages** of tiles in six sizes, page buttons, and a home page with the clock, the weather and up
  to two tabs of tiles beside them.
- **Weather** fetched by the Show itself from Open-Meteo: free, no account or key, and no Home
  Assistant needed.
- **A layout designer** on the PC that previews exactly what the Show will draw, with drag and drop,
  thousands of icons, brand logos and your apps' own icons.
- **Per-Show settings**: name, brightness, dimming at night, clock style, which layout it draws.

![The layout designer in the companion](docs/images/companion-layout.png)

More, with pictures, in [Features](docs/features.md).

## What you need

- An **Echo Show 5, 1st generation** (2019, model H23K37), on Fire OS **older than 6575.1**.
  No other Echo has been tested. [Which Echo](docs/device.md) explains how to tell.
- The Show **unlocked**, running **LineageOS 18.1**. This can brick the device, so read the guide
  first.
- A **Windows PC** to run the companion. (The .NET 10 SDK only if you build EchoPanel yourself.)
- **Home Assistant**, for the Home Assistant tiles. The PC and Zoom tiles work without it.
- **EchoMuse**, installed as a Home Assistant add-on, for the Assistant tile only.

## Getting started

**[Download the latest release](https://github.com/mikehole/EchoPanel/releases/latest)**:
`EchoPanel-Companion-Setup.exe` for the PC and `EchoPanel-Show-arm.apk` for the Show. Or start at
EchoPanel's website, **[echopanel.mikehole.com](https://echopanel.mikehole.com/)**.

[**Setting up a Show**](docs/setup.md) goes from Amazon's box to EchoPanel: checking the
firmware, the unlock, installing LineageOS, then installing and pairing EchoPanel.

If your Show already runs LineageOS with adb over Wi-Fi, run `EchoPanel-Companion-Setup.exe`, then:

```powershell
adb connect <show-address>:5555
adb install EchoPanel-Show-arm.apk
adb shell cmd package set-home-activity com.mikehole.echopanel/com.mikehole.echopanel.MainActivity
adb shell am start -n com.mikehole.echopanel/com.mikehole.echopanel.MainActivity
```

Choose your PC on the Show, and approve the code in the companion. From then on the companion
tells you when there's a new release, updates itself, then updates your Shows
([Updates](docs/setup.md#updates)). To build it yourself, see
[Building it yourself](docs/setup.md#building-it-yourself).

### Without a Show

```powershell
./emulator.ps1
```

This runs the debug panel on an Android emulator shaped like the Show: Android 11, 960 × 480,
landscape, at the Show's density. The first run downloads the emulator and its system image (about
1.5 GB) and creates an emulator called `EchoShow5`. After that it starts the emulator if it isn't
running, then builds, installs and starts the panel as its home screen. Run it again after any
change. `-NoDeploy` only starts the emulator; `-Recreate` wipes it and makes it again. It also
gives the emulator your PC's microphone for the voice tiles, which an emulator otherwise feeds
silence. If you start the emulator another way, turn on **Virtual microphone uses host audio input**
under Extended controls (…) → Microphone.

The emulator is x86_64, so the panel is built for it with `-p:ForEmulator=true` instead of the
Show's 32-bit ARM. That build also skips mDNS, which can't cross the emulator's NAT: it offers
**This PC (debug companion)**, the debug companion on the PC running the emulator
(`10.0.2.2:8791`), and pairs with it as a Show would, code and all.

### A debug companion beside the installed one

A debug build of the companion (`dotnet run --project src/EchoPanel.Companion`, or F5) is a
second companion, so it can run while the installed one keeps your Shows going:

- It keeps its files in `%LOCALAPPDATA%\EchoPanel.Debug`, not `%LOCALAPPDATA%\EchoPanel`, so it
  has its own identity, certificate and pairings, and saving a layout in it reaches only the
  panels paired with it.
- It serves on port 8791, not 8790, and calls itself "*your PC* (debug)". Its window and tray
  icon say "EchoPanel Companion (debug)". To name a build something else, build it with
  `-p:CompanionTitle="..."`.
- Its first start copies the installed companion's layouts, tiles and pictures. It doesn't copy
  the Home Assistant or EchoMuse sign-ins: sign it in to Home Assistant on its own. (A companion
  deletes the Home Assistant tokens of Shows it doesn't know, so a copy would delete your Shows'.)

The emulator's panel pairs with it. A real Show can too, if TCP 8791 is open inbound.

## Status

EchoPanel is young, and runs on one Show so far. The companion is Windows only, and its installer
isn't code-signed yet. See
[Not done yet](docs/features.md#not-done-yet).

## The code

| Project | What it is |
|---|---|
| `src/EchoPanel.Core` | Layouts, the tile catalog, the Show–PC link and pairing, the Home Assistant client, PC and Zoom state, and the EchoMuse device client. Plain .NET, no UI. |
| `src/EchoPanel.UI` | How the panel looks: tiles, pages, the swiping panel, theme, fonts and icons. A MAUI library both apps draw with, so the companion's preview matches the Show. |
| `src/EchoPanel.Panel` | The Android app on the Show. |
| `src/EchoPanel.Companion` | The tray app on the PC. |
| `tests/EchoPanel.Core.Tests` | Tests for the core. |

Every push to `main` that changes the apps publishes a release (`.github/workflows/release.yml`):
see [Releases](docs/setup.md#releases).

```powershell
dotnet test tests/EchoPanel.Core.Tests
```

### Working on it with Claude Code

The repository includes a [Claude Code](https://claude.com/claude-code) skill,
[`.claude/skills/echopanel`](.claude/skills/echopanel/SKILL.md), that gives Claude the project's
build and deploy steps, a map of the code, and the safety rules for working on a Show. Claude Code
picks it up when you work in this folder.

## Thanks

EchoPanel stands on other people's work:

- **R0rt1z2 (Rortiz2), k4y0z and bengris32** for
  [amonet-checkers](https://xdaforums.com/t/unlock-root-twrp-unbrick-amazon-echo-show-5-1st-gen-2019-checkers.4762900/),
  the unlock and TWRP for this Show, building on **xyz`**'s original amonet.
- **R0rt1z2** for the [LineageOS 18.1 build](https://github.com/amazon-oss/releases/releases/tag/lineage-18.1-checkers-v0.7)
  for `checkers`.
- **[EchoMuse](https://github.com/wilbowes/EchoMuse)**, whose controller the Assistant tile joins
  as a device, and whose device protocol it is written against.
- **[Open-Meteo](https://open-meteo.com)** for the weather forecasts and place search (data under
  CC BY 4.0).
- **Pictogrammers** for Material Design Icons, and **Simple Icons** for the brand logos.

## Licence

MIT, see [LICENSE](LICENSE). The bundled fonts keep their own licences: Material Design Icons under
Apache 2.0, Simple Icons under CC0 and Open Sans under the SIL Open Font License. See
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

EchoPanel isn't affiliated with or endorsed by Amazon. Echo and Echo Show are Amazon's trademarks.
Unlocking your Show voids any warranty it has left.
