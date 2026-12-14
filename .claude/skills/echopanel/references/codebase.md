# EchoPanel code map

## src/EchoPanel.Core (plain .NET, unit-tested)

| File | What it holds |
|---|---|
| `Layout.cs` | `PanelLayout` → `PageDefinition` (Home or Grid style, icon) → `TileDefinition` (place, size, icon, accent, kind, HA entity and tap service, `RunsOnPc`, `Confirm`, `GoToPage`, `ShowsPages`). `Accents`. |
| `PageGrid.cs` | `TileSize` (Button 1×1, Short 2×1, Tile 2×2, Wide 4×2, Tall 2×4, Large 4×4) and placing tiles on a page's grid: 6×4 cells on a home page, 8×4 elsewhere. |
| `LayoutEdits.cs`, `LayoutRules.cs` | Edits the designer makes (add, move, resize, remove) and what makes a layout valid. |
| `LayoutLibrary.cs`, `LayoutLibraryStore.cs` | Several named layouts, one default; `layouts.json`. |
| `LayoutJson.cs`, `LayoutStore.cs` | JSON options and atomic saves. |
| `TileCatalog.cs`, `TileCatalogStore.cs` | What tiles are made from: `WidgetDefinition` (HA entity + tap), `ActionDefinition` (HA service), `ZoomParts`, `MeetingDefinition`, PC parts switched on, `ShortcutDefinition`s; `tiles.json`. Upgrades version 1 catalogs. |
| `PageJumps.cs` | Tiles that go to a page, and the pages tile. |
| `Icons.cs`, `IconIndex.cs` | Icon strings: `mdi:` or bare MDI names, `si:<slug>` brand logos, `app:<16 hex>` pictures. The picture registry (`pictures.json`). |
| `PanelSettings.cs` | Per-Show settings: name, return home, brightness, night dimming, clock, layout id, weather place and °F. |
| `SampleLayout.cs` | The demo a Show draws until a companion sends it a layout. A new companion starts from `LayoutLibrary.Starter()` instead (one empty home page), so its catalog starts empty. |
| `Pc/PcParts.cs` | `PcPart` built-ins (media, editing keys, desktop, power, status) with name, icon, accent, confirm text and key combo; `ShortcutDefinition` (Open / Script / Keys / Sound, `Ask`, `SwitchTo`; Sound moves `App` between `Output` and `OtherOutput`, `SoundOutput.Short` names one on a tile); `PcApps` (`shell:AppsFolder\<AUMID>` targets). |
| `Pc/KeyCombo.cs` | Parses "Ctrl+Shift+S" style combos. |
| `Pc/PcState.cs` | What the PC reports to Shows (now playing, volume, CPU, memory, activity, app in front, outputs connected and where each sound shortcut's app plays). |
| `Weather/` | `OpenMeteo` (forecast and place search, the only `IWeatherSource`), `WeatherPlace` (rounded to 2 decimals), `WeatherReport`, `WeatherCodes` (WMO code → text and MDI icon), `WeatherLine` ("7° · Light rain from 15:00" from a report and the time now). |
| `Zoom/` | `ZoomReader` turns Zoom's MSAA names into `ZoomState`; `ZoomLink` builds join links. |
| `Prompts/` | Prompt tiles: `PromptReply` (the text sent to the OpenClaw agent, the `echopanel_reply` script's config, reading its event), `PromptAgent` (finds the agent's entity), `PromptJobs` (Sending, Working, Done, No answer yet after five minutes). |
| `HomeAssistant/` | `HaDiscovery` + `Mdns` (zeroconf), `HaProbe`, `HaApi` (REST), `HaSocket` (WebSocket API, state subscriptions), `HaAddress`; `HaRegistry` (rooms and hidden entities from the area, device and entity registries) and `HaImport` (which entities Import from Home Assistant lists, and the widgets and actions they become). `HaEntity` carries an entity's icon, device class and whether it's a leftover (`restored`). |
| `Adb/` | The companion's own adb client, over TCP to a Show's port 5555: `AdbMessage` (wire format), `AdbKey` (the RSA key's Android public-key form and AUTH signature), `AdbConnection` (CNXN/AUTH handshake, `shell:` and `exec:` streams), `AdbDevice` (only what installing and updating need: properties, versionCode, the installed signer, `cmd package install -r -S` from a stream, uninstall (Replace only), home activity, start), `AdbBanner` (what a device's CNXN banner says), `AdbSessionGate` (one adb session at a time across installs and updates), `ApkSigner.cs` (the signer hash dumpsys prints, from an APK's v1 signature block). `AdbConnection.ProbeAsync` reads who a device is and whether it allows this PC, and never offers the public key, so a search never brings up the Allow prompt. No adb.exe. |
| `Updates/` | `ReleaseVersion` (`v1.0.N`), `Sha256Sums`, `PendingShowUpdate` (`updates\pending.json`: Show update owed after the companion's own), `ShowUpdatePlan` (install or not, which APK for an ABI), `ShowInstallPlan.cs` (Add a Show: which addresses to search, what a device is, Install / Update / Replace / AlreadyHas, a typed address), `SearchRun` (a search's results, dropped when a newer search starts), `LegacyInstall` (removes the pre-Velopack install). |
| `Link/` | Show ↔ PC link. `PanelLink` constants (service `_echopanel._tcp`, port 8790, `DebugPort` 8791, `/pair`, `/events`, `/run`). `CompanionServer` (TLS listener, SSE events: layout, settings, homeassistant, pc), `CompanionClient` (the Show's side), `Pairing` + `PairingCode` (code both sides show), `LinkCertificate` (pinned at pairing), `Sse`. `LinkWatch` (when the Show counts its PC as lost: 2 minutes; the "Can't find" status line), `PairOffer` (the `echopanel.pair` intent extra Add a Show sends, and what the Show does with it). |

## src/EchoPanel.UI (MAUI library both apps draw with)

| File | What it holds |
|---|---|
| `Views/PanelView` | The swiping carousel of pages, page dots, return home. `ShowPage(index, animate)`. |
| `Views/HomeView`, `Views/GridPageView`, `Views/PageTemplateSelector` | The two page styles. The home page's weather line binds to `WeatherNow`. |
| `Views/TileGrid`, `Views/TileView` | Tile placement and drawing; press-in; hold detection. |
| `TileState.cs` | View models (`PageState.Tiles` is replaced in place so the designer preview doesn't jump). |
| `IconView.cs`, `Mdi.cs` | Draws MDI glyphs, brand logos and pictures. |
| `Theme.cs`, `Clock.cs`, `PanelName.cs`, `WeatherNow.cs` | Colours, the shared clock, the Show's name, the weather line. |

## src/EchoPanel.Panel (Android)

| File | What it holds |
|---|---|
| `MainPage` | Hosts `PanelView`; caches the last layout in `layout.json` in app data so it survives restarts with the PC off. |
| `CompanionLink.cs` | Pairing, the SSE stream from the companion, `/run` requests; pinned fingerprint and token in `Preferences`. `Lost`, `Forget()` (pair with another PC). `Platforms/Android/PairRequests.cs` takes the `echopanel.pair` extra; `MainPage` asks before replacing a pairing. |
| `Platforms/Android/CompanionFinder.cs` | Finds companions by mDNS. |
| `HomeAssistantConnection.cs` | The Show's own HA WebSocket connection. |
| `WeatherFeed.cs` | Fetches the forecast for the place in the settings every 20 minutes, caches it in `Preferences`, redraws the line every minute. |
| `BrightnessSheet.cs`, `ConfirmSheet.cs`, `PagesSheet.cs` | Hold-for-brightness, yes/no before risky taps (and Send for a prompt), the list of pages. |
| `AnswerSheet.cs` | The OpenClaw agent's answer to a prompt tile, until dismissed; later answers queue. |
| `Platforms/Android/MainActivity.cs` | Declares the HOME activity; full screen. |

## src/EchoPanel.Companion (Windows tray app)

| File | What it holds |
|---|---|
| `CompanionFiles.cs` | The companion's folder, port, name and title (`CompanionTitle` build property): a debug build is a second companion (`EchoPanel.Debug`, 8791), seeded with the installed one's layouts. |
| `CompanionHost.cs` | Owns the stores, the server, and what a Show's `/run` does (`RunForShow`). Updates a Show that connects while a Show update is pending or its last one failed. |
| `Platforms/Windows/Program.cs` | Custom `Main` (`DISABLE_XAML_GENERATED_MAIN`): Velopack's hooks first (stop running companions before uninstall), then WinUI. |
| `CompanionUpdates.cs` | Looks for a newer release (GitHub, or `ECHOPANEL_RELEASES_DIR` for a debug build) every 6 h; downloads and verifies the Show APKs, then Velopack updates and restarts the companion. |
| `ShowUpdater.cs`, `AdbKeyStore.cs` | Updates a Show over adb, one at a time: version, ABI, install, home, start. Per-Show port, build and retry in `show-updates.json`; the adb key, DPAPI-protected, in `adb-key.protected`. |
| `ShowInstaller.cs`, `ShowAdb.cs` | Add a Show (Panels): searches the network (a quiet probe on port 5555 of each address on this PC's networks), then installs on the one chosen: Allow prompt, release APK, signer check, Replace only after asking, home, start (with a pair offer, `AdbDevice.OfferPairingAsync`, when the Show isn't paired with this PC), the Rooted debugging reminder. `ShowAdb` opens an adb session (connect, wait for Allow) for it and for `ShowUpdater`. |
| `HomePage`, `LayoutPage`, `PanelsPage`, `HomeAssistantPage`, `ActionsPage` | The five pages in the window. `LayoutPage` is the designer (drag and drop, `RebuildPreview`). |
| `Popup.cs`, `IconPopup.cs`, `AppPopup.cs`, `ImportPopup.cs`, `IconPicker.cs`, `IconChoices.cs` | The card-over-dimmed-page popups, the icon chooser and the app chooser. `ImportPopup` is Import from Home Assistant, opened from `ActionsPage`; `HomeAssistantLink.RegistryAsync` reads the registries for it. |
| `HomeAssistantLink.cs` | Companion's HA sign-in (browser login via loopback redirect, or long-lived token) and per-Show tokens. |
| `LinkIdentity.cs` | The companion's TLS certificate, DPAPI-protected. |
| `Platforms/Windows/PcControl.cs` | Carries out PC parts and shortcuts (media session, volume, key presses, power). |
| `Platforms/Windows/SoundRouting.cs` | Sound outputs (Core Audio) and one app's output, through the undocumented `IAudioPolicyConfigFactory` the Volume mixer uses (called through its vtable: its id differs between Windows 10 and 11). |
| `Platforms/Windows/AppWindows.cs` | "Switch to it if it's already open": finds a taskbar window by AUMID or process path and brings it forward. `Sta.Run` for shell COM work. |
| `Platforms/Windows/AppIcons.cs` | Lists Start menu apps (shell AppsFolder) and extracts their icons. |
| `Platforms/Windows/ZoomControl.cs` | Polls Zoom's accessibility tree once a second and presses its controls. |
| `Platforms/Windows/MdnsAdvertiser.cs`, `FirewallCheck.cs`, `TrayIcon.cs`, `Dpapi.cs` | Advertising to Shows, firewall diagnosis, tray icon, secret storage. |

## site (the website, echopanel.mikehole.com)

| File | What it holds |
|---|---|
| `src/pages/index.astro` | The whole site: one page, its copy and styles. Download links use `releases/latest/download/`. |
| `src/layouts/Site.astro`, `src/styles/global.css` | Header, footer and meta tags; colours and fonts copied from mikehole.com. |
| `public/images/` | Screenshots, the highlight reel (`reel.mp4`) and its poster. |
| `reel/` | Renders the reel from the screenshots through headless Edge (`npm run render`). |
| `scripts/check.mjs` | Runs after the build, locally and in `site.yml`: every file the page refers to exists, and the canonical and social image are on echopanel.mikehole.com. |

## Recipes

**A new built-in PC part.** Add it to `PcPart` and `PcParts.All` (name, icon, accent, `PcGroup`,
kind, description; `Confirm` for anything destructive; `Keys` if it is only a key press). A part
with `Keys` is pressed by the fall-through case in `PcControl.cs`'s `switch (part)`; any other part
needs a `case` of its own there. `PcTests.cs` lists the key-press parts by name
(`Only_key_press_parts_have_keys_and_every_part_has_a_group_name`), so a new one with `Keys` goes on
that list too, and every part needs a distinct id. Parts
start switched off: the user turns them on in Actions and widgets (`TileCatalog.SwitchPc`), and
nothing else is needed for that. If it reports state, add the field to `PcState` and read it in
`PcControl.Read()`, which is what the Shows are sent. `Audio` covers the speaker (default render
endpoint) only; anything about the microphone needs the capture endpoint. Add a test in
`PcTests.cs`, and add the part to its group's row in `docs/features.md`.

**A new optional field on a tile.** Add it to `TileDefinition` as nullable or defaulted, say in its
doc comment what an older panel does with it, fill it in where the companion resolves tiles from the
catalog, read it in `EchoPanel.UI`, and add a round-trip case to `LayoutJsonTests.cs`.

**A new tile size.** Add it to `TileSize.All` in `PageGrid.cs`, then the designer's size buttons in
`LayoutPage.xaml`, and check `TileView` lays out icon and text sensibly at that size.
