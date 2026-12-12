# Releases and live updates: design

Date: 2026-12-12. Status: draft for approval. Updated after a builder check; decisions made on your
behalf are marked *My call*.

## Intent

Today EchoPanel is only installed by building it from source: .NET 10, the MAUI workloads, Java 17
and the Android SDK, then `deploy.ps1` and `install-companion.ps1`. That stops almost anyone who
finds the project page from trying it.

The long-term goal is that someone installs the companion, and the companion walks them from a
boxed Echo Show to a paired, working panel. That guided setup waits until a new Show arrives to
develop and test it on. **This design is the part that comes first and that everything else stands
on:** ready-built releases, and a companion that keeps itself and its Shows up to date. It's built
and proven on the Show already on the wall and on the emulator.

## Goals

- Every push to `main` that changes the apps builds and publishes a GitHub release: the Show app
  and the companion, with **one version number for both** (lockstep).
- The companion notices a new release and tells the user. On the user's say-so it **updates
  itself, then updates every paired Show** it can reach.
- Pairings, Home Assistant tokens, layouts, tiles and EchoMuse settings survive every update, on
  both sides.
- `deploy.ps1` and `install-companion.ps1` keep working alongside releases: a local build and a
  release can replace each other on the same Show or PC.

## Non-goals (for now)

- The guided setup from a boxed Show (unlock, TWRP, LineageOS, first install). Later, with a new Show.
- A web or WebUSB installer.
- Code-signing the companion. **Decided: ship unsigned for now; apply to SignPath Foundation's free
  open-source signing later** (see "Code signing, later" below). Until then SmartScreen warns on the
  first, browser-downloaded install; updates the companion fetches itself aren't marked as
  downloaded from the internet, so they don't warn.
- The setup walkthrough on mikehole.com (unlock, LineageOS). The page gets a download button only
  (section 10).
- macOS or Linux companions.

## Anti-goals: a failure even if everything else works

- **Anything that uninstalls EchoPanel from a Show,** or needs it uninstalled. Uninstalling wipes
  the Show's pairing, its Home Assistant token and its EchoMuse settings. Nothing in the companion
  issues an uninstall, a data clear or a downgrade install.
- An update that leaves a Show without EchoPanel as its home screen.
- An update that silently changes a Show nobody asked to update. The companion asks once per
  version, then does the companion and its Shows together.
- A release signed with a key the existing Show won't accept.

## Constraints and facts

- **Signing.** The Show's EchoPanel, and every `deploy.ps1` build, is signed with this PC's .NET
  Android debug key (`%LOCALAPPDATA%\Xamarin\Mono for Android\debug.keystore`, alias
  `androiddebugkey`, certificate SHA-256 `FF:03:DA:AE:…:CA:2C`, valid to 2056). Android only accepts
  an update signed with the same key (or a newer one the old key has approved through APK
  Signature Scheme v3 rotation).
- **Version codes must rise.** Android refuses an install with a lower `versionCode` than the one
  installed (`INSTALL_FAILED_VERSION_DOWNGRADE`). Today both apps are `ApplicationVersion` 1.
- **Processor.** The Show needs `android-arm` (32-bit userspace); the emulator needs `android-x64`
  (`-p:ForEmulator=true`). One APK per ABI, as now.
- **Where data lives.** The companion's data is in `%LOCALAPPDATA%\EchoPanel\` (pairings, link
  certificate, layouts, tiles, Home Assistant); the program is in
  `%LOCALAPPDATA%\Programs\EchoPanel Companion\` today (from `install-companion.ps1`); with Velopack
  it moves to Velopack's own folder (section 4). An install or update replaces only the program,
  never `%LOCALAPPDATA%\EchoPanel\`.
- **The debug companion** (`dotnet run`, `CompanionFiles.IsDebug`, port 8791) is a separate
  companion with its own data. It never checks for or installs updates.
- **The emulator build connects only to the debug companion.** `-p:ForEmulator=true` (the only
  way to build `android-x64`) also defines `EMULATOR`, and `CompanionFinder.cs` then connects only to
  `https://10.0.2.2:8791`, skipping mDNS. Its link connection reaches the PC from `127.0.0.1`, where
  the emulator's adb also listens (port 5555 for `emulator-5554`).
- **The companion needs the .NET 10 runtime today.** The build `install-companion.ps1` makes is
  framework-dependent (`runtimeconfig.json` asks for `Microsoft.NETCore.App` 10.0); the Windows App
  SDK parts are already in the folder. A download from the website must run without it.
- **Reaching a Show.** Shows connect to the companion over the TLS link; `CompanionServer` already
  records each connected Show's IP address (`PanelInfo.Address`). Setup stage 4 leaves adb listening
  on port 5555 across restarts (`persist.adb.tcp.port`).
- **Proven by a throwaway spike** (scratch, not in the repo), against the Android 11 emulator, with
  a minimal adb client written from AOSP's protocol docs: connect, run commands, sync-push 20 MB
  intact (checksums match), stream-install an APK (`exec:cmd package install -r -S <size>`), set
  and read the home activity, `root:`/`unroot:`, and persistent properties. An install keeps the
  app as home. The Android-format public key built from `~/.android/adbkey` matched adb's own
  `adbkey.pub` byte for byte. **Not yet proven:** a device that checks the key live (the emulator
  has `ro.adb.secure=0`), and the real Show over Wi-Fi.

## Approaches considered

**How the companion talks to a Show**

| Approach | Trade-off | Decision |
|---|---|---|
| Google's `adb`/`fastboot`, downloaded from Google on first use | Proven tools, least new code; depends on Google's download, parses text output, fights the adb server for devices | Not chosen |
| The companion's own adb client, in managed code | No outside programs or licence questions; the same code serves setup later; more code to own | **Chosen**, after the spike showed it working first time |

**How a new version reaches a Show**

| Approach | Trade-off | Decision |
|---|---|---|
| The companion installs it over adb on Wi-Fi | Uses what setup already leaves on (adb on 5555), same path as the first install; adb stays open on the home network, as today | **Chosen** (my call; you asked that the companion update its Shows) |
| The panel installs it itself, sent over the paired TLS link | adb could be switched off; silent install needs EchoPanel as device owner, a heavy, hard-to-undo setting | Not now |

**Signing key**

| Approach | Trade-off | Decision |
|---|---|---|
| This PC's debug key, stored as a GitHub secret | The Show and emulator update cleanly; `deploy.ps1` and releases interchange; certificate reads "Android Debug"; the key file must stay private | **Chosen by you** |
| A new release key, rotated from the debug key (v3 lineage) | Cleaner name; more to get right; `deploy.ps1` would need the new key | Possible later, without reinstalling |
| A new key without rotation | Every existing Show would need an uninstall | Ruled out |

**Installer and self-update for the companion**

| Approach | Trade-off | Decision |
|---|---|---|
| A zip the companion installs itself from | Nothing extra to build; but double-clicking the exe inside a zip without extracting it runs it without its DLLs, so it fails; self-update written by hand | Rejected |
| Velopack: `Setup.exe`, per-user install, Apps entry, self-update from GitHub releases with delta packages | Open source, active (1.2.161, Sept 2026), made for GitHub Actions; replaces the riskiest hand-written parts; the companion must start through Velopack's code, unproven for MAUI | **Chosen by you**, proven by a spike first |
| Inno Setup | Classic free Setup.exe builder; no updates, so self-update still hand-written | Not chosen |

## The design

### 1. Versions

- One version for both apps: **`1.0.<n>`**, where `<n>` is the commit count of `HEAD`
  (`git rev-list --count HEAD`; 51 today). `ApplicationVersion` (Android's `versionCode`) is `<n>`,
  `ApplicationDisplayVersion` is `1.0.<n>`.
- Computed in `Directory.Build.props` for every build, local or CI, so a local build of the same
  commit has the same version as its release, and a local build ahead of `main` is newer. This is
  what keeps `deploy.ps1` and releases interchangeable without downgrade errors.
- A build outside a git checkout (no `git`) falls back to `1.0.0` / versionCode 1.

### 2. The release workflow

`.github/workflows/release.yml`, on push to `main` (ignoring changes only under `docs/`, `*.md`
and `.claude/`) and by hand (`workflow_dispatch`). One `windows-latest` job:

1. Check out with full history (the version needs the commit count).
2. .NET 10 SDK, `maui-android` and `maui-windows` workloads, Microsoft OpenJDK 17.
3. `dotnet test tests/EchoPanel.Core.Tests`. A failure stops the release.
4. Restore the keystore from the `ANDROID_SIGNING_KEYSTORE` secret (base64) to the runner's temp
   folder; build the panel `-c Release` twice, `android-arm` and `android-x64`
   (`-p:ForEmulator=true`), signed with it (`AndroidKeyStore=true`, alias and passwords from
   secrets). *My call:* the x64 APK stays an emulator build, which looks for the debug companion. It
   exists to test updates on the emulator, not for anyone's real device.
5. Build the companion, then package it with Velopack (`dotnet tool install -g vpk`;
   `vpk download github` to fetch the previous release for delta packages; `vpk pack` with the
   version `1.0.<n>` and pack id `EchoPanelCompanion`). This gives `Setup.exe`, the full and delta
   update packages and Velopack's release index.
   **No .NET needed on the PC.** Preferred: build the companion self-contained, so it carries .NET 10
   (the builder has to get past the problem `install-companion.ps1` notes: `dotnet publish -r
   win-x64` hands the runtime to `EchoPanel.UI`'s Android target too, so set the runtime identifier
   and self-contained for the Windows target only). Fallback if that can't be made to work: keep it
   framework-dependent and have Velopack's Setup install the .NET 10 Desktop Runtime as a
   prerequisite (`vpk pack --framework`).
6. Publish release `v1.0.<n>` with:
   - `EchoPanel-Show-arm.apk`, `EchoPanel-Show-x64.apk`, and `SHA256SUMS.txt` for them
   - `EchoPanel-Companion-Setup.exe` (Velopack's Setup, renamed to a fixed name)
   - Velopack's update packages and index, under the names Velopack gives them (the companion's
     updater reads these; nobody downloads them by hand)
   - release notes generated from the commits since the previous release.

   File names carry no version (the release's tag and title do), so
   `https://github.com/mikehole/EchoPanel/releases/latest/download/EchoPanel-Companion-Setup.exe`
   always fetches the newest companion.
7. Delete the keystore from the runner.

A release whose tag already exists (a re-run) is left alone.

### 3. The adb client (`EchoPanel.Core/Adb/`)

The spike's protocol code, made production-grade and platform-neutral (it runs over any `Stream`):

- `AdbConnection`: CNXN/AUTH handshake (signature first, then offer the public key and wait up to
  two minutes for the user to accept on the Show), streams with flow control, and skipping
  messages addressed to already-closed streams (the spike's one protocol bug).
- `AdbKey`: the Android public-key format and token signing.
- `AdbDevice`: the only operations the companion needs, by name: read properties, read an installed
  package's versionCode, install an APK by streaming it, read and set the home activity, start an
  activity. **No general-purpose shell is exposed to the rest of the companion**, and nothing that
  can uninstall, clear data or install with `-d`.
- Over TCP for now. USB is for the later setup guide.
- The companion's adb key: a 2048-bit RSA key generated once, stored DPAPI-protected in
  `%LOCALAPPDATA%\EchoPanel\adb-key.protected`, named `EchoPanel Companion on <PC name>` on the Show.

### 4. Installing the companion (Velopack)

- **First, a throwaway spike**, before any of this is built on: the companion starting through
  Velopack (`VelopackApp.Build().Run()` as the very first thing, which in a MAUI Windows app means
  replacing the generated `Main`), packed with `vpk`, installed with its `Setup.exe`, then updated
  from a second local package and restarted. If MAUI can't be made to start this way, stop and come
  back to the choice of installer.
- `EchoPanel-Companion-Setup.exe` installs for the current user, with no admin prompt, into
  Velopack's folder (`%LOCALAPPDATA%\EchoPanelCompanion\`, a different name from the data folder
  `%LOCALAPPDATA%\EchoPanel\` on purpose), adds the Start menu shortcut and an entry in **Settings →
  Apps → Installed apps** with Uninstall, and starts the companion.
- Uninstalling removes the program and shortcut and **keeps `%LOCALAPPDATA%\EchoPanel\`**, so a
  reinstall keeps its pairings.
- `install-companion.ps1` changes to build, pack a local Velopack package of the current version and
  run its Setup, so a local build and a release install the same way into the same place. On its
  first start from Velopack's folder, the companion removes the old
  `%LOCALAPPDATA%\Programs\EchoPanel Companion\` folder and its Start menu shortcut, if they exist.
- The debug companion (`IsDebug`) skips Velopack entirely.

### 5. Checking for an update (companion)

- When the companion starts and every six hours, Velopack's update manager checks the repository's
  GitHub releases (its GitHub source, unauthenticated).
- Only a companion installed by Velopack checks (not `IsDebug`, not one run from a build folder).
- Newer release: a bar on the companion's Home page, "EchoPanel 1.0.<n> is available", with the
  release notes and **Update**; one tray notification per new version. Network errors are quiet;
  the next check tries again.

### 6. The companion updates itself

On **Update**:

1. Velopack downloads the update (the delta when it can) and checks it. Download the Show APKs the
   paired Shows need (by their ABI; arm when unknown) and check them against `SHA256SUMS.txt`. Any
   failure: say so, change nothing.
2. Record "after restart, update Shows to 1.0.<n>" in `%LOCALAPPDATA%\EchoPanel\updates\`.
3. Velopack applies the update and restarts the companion.
4. The restarted companion carries on with its Shows.

### 7. The companion updates its Shows

**When.** *My call:* Shows follow the companion's own version, not simply the latest release. A
Show is out of date when its EchoPanel is older than the companion **and** a release of the
companion's exact version exists to install from. Then:

- After a companion self-update, every out-of-date Show is updated without asking again (the one
  **Update** covered both).
- Otherwise (a Show newly paired, or the companion updated by hand or by `install-companion.ps1`),
  the Panels page shows that Show as out of date with an **Update** button, and the Home page offers
  **Update all Shows**. Nothing happens until it's pressed.
- A companion built locally, with no release of its version, never updates Shows; `deploy.ps1`
  covers those.
- The debug companion never updates itself, but does offer **Update** for the Shows connected to
  it, from the release of the latest version, so the emulator can be tested. Its Shows' adb address
  is the address their link arrived from (`127.0.0.1` for the emulator).

**How.** For each Show, one at a time, with progress on the Panels page ("Updating…", "Up to date",
"Accept on the Show", "Can't reach adb", …):

1. Connect to `<Show address>:5555` (the address from its link connection; a per-Show adb port
   setting for anyone not on 5555). The first time, the Show asks "Allow USB debugging?" for the
   companion's key: the page says to tick **Always allow** and tap **Allow**.
2. Read `ro.product.cpu.abi` and EchoPanel's installed versionCode. Already at or above the
   release: done.
3. Stream-install the APK for its ABI (`-r`, never `-d`). Android installs atomically: on failure the
   old app stays, and the page shows Android's message.
4. Make sure EchoPanel is still the home activity (set it if not), then start it.

A Show that's offline or unreachable is retried when it next connects to the companion. A Show
whose install fails with a signature mismatch (a Show set up from another PC's build) is reported
as such and never retried automatically.

### 8. `deploy.ps1` refuses a downgrade

With versions from the commit count, deploying from a checkout behind the latest release would be a
downgrade, which Android refuses. *My call:* `deploy.ps1` first reads the installed versionCode
(`adb shell dumpsys package com.mikehole.echopanel`) and stops with a clear message if the build
would be older. **The builder must also confirm** whether .NET for Android's `-t:Run` install ever
uninstalls and retries after a failed install (on a downgrade or a signature mismatch). If it can,
`deploy.ps1` must prevent it, because that would wipe the Show's pairing. Check this on the emulator
first, never on the Show.

### 9. Download from the website

The "Get one" section of mikehole.com/echopanel gets a **Download for Windows** button pointing at
the fixed latest-release link above, with three lines under it: run the Setup, which installs the
companion and starts it; Windows may warn because it isn't code-signed
(**More info → Run anyway**); the Show still has to be unlocked and running LineageOS first (the
existing steps, linked). This lands in the mikehole.com repository, and only after a release has
installed and updated cleanly here. Publishing the site stays your call, as before.

### 10. What doesn't change

- The link protocol, pairing, certificates and data files on both sides.
- `deploy.ps1`'s job, apart from the downgrade check (section 8).

## Code signing, later

Not built now, but the release workflow is shaped so it can be added without restructuring:

- The companion's build output is uploaded as a workflow artifact before `vpk pack`, which is the
  point where a signing step (SignPath's `submit-signing-request` action) slots in; the signed files
  are then packed, and the Setup signed the same way.
- Everything up to publishing runs on GitHub-hosted runners, as SignPath requires.

What SignPath will need, for when you apply (from its terms): an OSI licence for every component
(EchoPanel is MIT; ask whether the bundled .NET runtime and Windows App SDK count as allowed system
libraries); an existing unsigned release; two-factor sign-in on GitHub and SignPath; a "Code signing
policy" section on the GitHub README and the mikehole.com download page with their attribution line,
the team's roles and a privacy statement. Each signing needs a person to approve it on SignPath's
site, so once it's on, only releases you approve get signed; the others stay unsigned and the
companion updates from either. The publisher shown is "SignPath Foundation".

## Testing

- **The Velopack spike** (section 4) before anything is built on it.

- **Core tests** (`tests/EchoPanel.Core.Tests`): the version calculation; the adb message framing
  and checksum; the public-key format against a fixed test key pair and its known `adbkey.pub`
  line; the handshake and stream flow against an in-memory fake device, including a late CLSE for
  a closed stream, the public-key offer and a refused key; sync push and streamed install against
  the fake; that `AdbDevice` never sends an uninstall, a clear or `-d`; release comparison; hash
  checking.
- **The emulator**: a release's x64 APK installed by the debug companion's **Update**, home kept,
  app started.
- **The Show**: the first companion-driven update of the real Show happens only after asking you,
  like any deploy. Its pairing, Home Assistant token and EchoMuse connection are checked afterwards
  the same way as after a `deploy.ps1` deploy.
- **The release workflow**: one manual run before relying on pushes.

## Rollout

1. The `ANDROID_SIGNING_KEYSTORE` secret (and its passwords) set on the GitHub repository. Sending
   the key to GitHub is your step to approve.
2. Versions, workflow and adb client land; the first release appears.
3. Your installed companion predates Velopack, so it moves once by hand: run the release's Setup
   (or the new `install-companion.ps1`). It lands in Velopack's folder, removes the old one, and keeps
   its pairings. From then on it updates itself.
4. The first update of the emulator (debug companion), then of the Show from the installed companion's
   **Update** on the Panels page (after asking you).
5. A clean install from the downloaded Setup somewhere without .NET and without your companion
   (Windows Sandbox, another Windows user or another PC: your choice, since each needs setting up),
   then the website's download button.

## Left to the builder

- Exact UI wording and layout on the Home and Panels pages, following the companion's existing style.
- How the companion's `Main` hands over to Velopack, within what the spike (section 4) proves.
- How release notes are generated (`gh release create --generate-notes` is fine).
- Logging.
