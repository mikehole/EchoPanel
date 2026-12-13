# Add a Show Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Panels → **Add a Show** finds Shows on the network and installs EchoPanel on the one the user picks, with no terminal.

**Architecture:** Core gains the testable parts: a quiet adb probe that never offers the PC's key, the connect banner's properties, the APK's and the installed app's signer, an uninstall, which subnet addresses to sweep, and the install decision. The companion gains `ShowAdb` (one adb session at a time, shared with `ShowUpdater`), `ShowInstaller` (sweep, probe, install), and the **Add a Show** view in Panels, plus a pointer from Home.

**Tech Stack:** .NET 10 MAUI (companion, Windows), `EchoPanel.Core` (net10.0), xUnit, `System.Formats.Asn1` (in the box) for the APK's signature block.

**Spec:** `docs/superpowers/specs/2026-12-13-companion-installs-show-design.md`

## Global Constraints

- A search never sends the PC's public key (adb AUTH type 3) to any device. Only the device the user chose gets it.
- EchoPanel's data on a Show is removed only by **Replace it**, after its confirmation.
- Copy fixed by the spec, verbatim:
  - status while waiting: *Accept on the Show: tick Always allow, then Allow*
  - not a Show: *This doesn't look like an Echo Show 5 (it says {device}). Install EchoPanel on it anyway? It goes on as an ordinary app, not as its home screen.*
  - no build: *No release of EchoPanel to install from*
  - Replace: *EchoPanel on this Show came from another build. Replacing it removes it and its pairing and settings, then installs the release. Replace it?*
  - done: *Installed. On the Show, choose this PC to pair.*
  - after Replace of a paired Show, appended: *Its old entry in Panels can be forgotten there.*
  - rooted hint, once per Show: *If you turned on Rooted debugging during setup, turn it off now: Settings → System → Advanced → Developer options. EchoPanel doesn't need it.*
  - Add a Show's intro: *Finds Shows running LineageOS with adb over Wi-Fi turned on (setup guide, stage 4).*
  - Home with no Shows: *No Shows yet: Panels → Add a Show.*
- Sweep: port 5555, at most 64 connects at once, 800 ms each; probe answer within 2 s; adapters that are up, IPv4, with a default gateway; a subnet bigger than /24 is cut to the /24 around the PC's address; the PC's own address is skipped.
- Echo Show 5 is `ro.product.device` = `checkers`. An emulator is `ro.product.device` starting `generic` or `emu`, or ABI `x86_64`.
- The panel keeps `<RuntimeIdentifiers>android-arm</RuntimeIdentifiers>`.
- Never install on, uninstall from or deploy to the real Show (`192.168.1.111`) without asking Mike first. Use the emulator (`127.0.0.1:5555`, serial `emulator-5554`); don't tap tiles there.
- Close any running debug companion before building it. The installed companion (`%LOCALAPPDATA%\EchoPanelCompanion`) is Mike's walkthrough: don't stop, replace or touch its files.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Nothing is pushed: pushing `main` publishes a release.

## Review Focus

1. **Search pressed again, or the page left, mid-search**: the old search stops, and no row appears twice. (Task 4 test: `Second_search_cancels_the_first`.)
2. **The user never presses Allow**: the install ends with the auth-timeout message, the list stays, and choosing again asks again. (Task 4: emulator check step with a revoked key.)
3. **Add a Show while an update of a paired Show runs**: the install waits for it rather than opening a second adb session. (Task 4 test: `Installs_wait_for_the_session_in_use`.)
4. **A typed address that isn't one** (`192.168.1.`, `show.local` that doesn't resolve, port 70000): a message under the field, nothing attempted. (Task 3 test: `Typed_address_is_checked`.)
5. **A PC on a VPN or a big subnet**: the sweep stays near 254 addresses per adapter, never millions. (Task 3 test: `Big_subnet_is_cut_to_the_24_around_the_pc`.)

---

### Task 1: Quiet probe and the connect banner (Core)

**Files:**
- Modify: `src/EchoPanel.Core/Adb/AdbConnection.cs`
- Create: `src/EchoPanel.Core/Adb/AdbBanner.cs`
- Modify: `tests/EchoPanel.Core.Tests/FakeAdbDevice.cs` (settable `Banner`, default the current one)
- Test: `tests/EchoPanel.Core.Tests/AdbTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record AdbProbeResult(bool Allowed, IReadOnlyDictionary<string, string> Properties);`
  - `public static Task<AdbProbeResult?> AdbConnection.ProbeAsync(Stream transport, RSA key, TimeSpan timeout, CancellationToken ct)`: owns and disposes `transport`; null when it isn't adb.
  - `public static IReadOnlyDictionary<string, string> AdbBanner.Parse(string banner)`: `device::ro.product.name=x;ro.product.model=Echo Show 5;ro.product.device=checkers;features=…` → the `key=value` pairs after `::`.

- [ ] **Step 1: Write the failing tests** in `AdbTests.cs`:
  - `Probe_of_a_device_that_allows_the_key_reads_its_banner`: `FakeAdbDevice { RequireAuth = true, Banner = "device::ro.product.model=Echo Show 5;ro.product.device=checkers;features=cmd" }`, key accepted → `Allowed == true`, `Properties["ro.product.device"] == "checkers"`, `fake.KeyOffers == 0`.
  - `Probe_never_offers_the_key`: `RequireAuth = true`, key not accepted → `Allowed == false`, `Properties` empty, `fake.KeyOffers == 0`.
  - `Probe_of_something_that_isnt_adb_is_null`: a `PipeEnd.Pair()` whose far end writes `"HTTP/1.1 400 Bad Request\r\n\r\n"` → null.
  - `Probe_of_a_silent_listener_is_null`: `NeverAnswersConnect = true`, timeout 200 ms → null within 2 s.
  - `Banner_parse_reads_the_properties`: the banner above → three entries; `"device::"` → empty; `"garbage"` → empty.
- [ ] **Step 2: Run** `dotnet test tests/EchoPanel.Core.Tests --filter AdbTests`. Expected: FAIL, the members don't exist.
- [ ] **Step 3: Implement.** `ProbeAsync` sends CNXN like `HandshakeAsync`. On the first AUTH token it signs once. A CNXN back means allowed, with the banner parsed. A second AUTH token means not allowed. Any `InvalidDataException`, `EndOfStreamException`, `IOException` or timeout means null. It never sends AUTH type 3. Share the CNXN send with `HandshakeAsync` rather than copying it.
- [ ] **Step 4: Run** the same command. Expected: PASS, and the whole suite `dotnet test tests/EchoPanel.Core.Tests` passes.
- [ ] **Step 5: Commit** `Adb: a quiet probe that reads who a device is without asking it to allow this PC`.

### Task 2: Signers and uninstall (Core)

**Files:**
- Create: `src/EchoPanel.Core/Adb/ApkSigner.cs`
- Modify: `src/EchoPanel.Core/Adb/AdbDevice.cs`, including its class summary, which now allows one uninstall, used only by Replace after the user agrees
- Test: `tests/EchoPanel.Core.Tests/AdbTests.cs`

**Interfaces:**
- Produces:
  - `public static uint? ApkSigner.SignerHash(Stream apk)`: the first certificate in the APK's v1 signature block (`META-INF/*.RSA`, `*.DSA` or `*.EC`, a PKCS#7 SignedData read with `AsnReader`), hashed the way Android prints it: Java `Arrays.hashCode` over the certificate's DER bytes (`h = 31*h + (sbyte)b`, starting at 1, 32-bit wrap). Null when the APK has no v1 block.
  - `public async Task<uint?> AdbDevice.GetInstalledSignerAsync(string package, CancellationToken ct)`: from `dumpsys package`, `signatures:\[([0-9a-f]{1,8})` parsed as hex. Android drops leading zeros, so it compares as a number, never a string.
  - `public async Task<bool> AdbDevice.UninstallAsync(string package, CancellationToken ct)`: `shell:pm uninstall {package}`; true when the output says `Success`.

- [ ] **Step 1: Write the failing tests**:
  - `Java_hash_matches_arrays_hashcode`: bytes `[1, 2, 3]` → `30817u`; bytes `[0xFF]` → `30u` (31 + (−1)).
  - `Signer_hash_reads_the_v1_certificate`: build a self-signed cert (`CertificateRequest`), wrap its DER in a minimal PKCS#7 SignedData with `AsnWriter`, zip it as `META-INF/CERT.RSA` → equals the Java hash of `cert.RawData`.
  - `Signer_hash_of_an_apk_without_v1_is_null`: a zip with only `AndroidManifest.xml` → null.
  - `Reads_the_installed_signer`: fake `shell:dumpsys package com.mikehole.echopanel` returning `signatures=PackageSignatures{5fd2022 version:3, signatures:[3d8e88da], past signatures:[]}` → `0x3d8e88da`; one returning `signatures:[8e88da]` → `0x008e88da`; not installed → null.
  - `Uninstall_reports_success`: `shell:pm uninstall com.mikehole.echopanel` → `"Success"` → true; `"Failure [DELETE_FAILED_INTERNAL_ERROR]"` → false.
- [ ] **Step 2: Run** `dotnet test tests/EchoPanel.Core.Tests --filter AdbTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the three members.
- [ ] **Step 4: Run** the whole suite: PASS. Then check against the real release APK with a throwaway console in the scratchpad referencing `EchoPanel.Core`: `ApkSigner.SignerHash` of `scratchpad\rel-1.0.62\EchoPanel-Show-arm.apk` → `0x3d8e88da`, which is what `dumpsys` on the emulator shows for the release-signed build 61.
- [ ] **Step 5: Commit** `Adb: read who signed an APK and the installed app; uninstall, for Replace only`.

### Task 3: What to sweep, what it is, what to do (Core)

**Files:**
- Create: `src/EchoPanel.Core/Updates/ShowInstallPlan.cs`
- Test: `tests/EchoPanel.Core.Tests/UpdatesTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record AdapterInfo(IPAddress Address, int PrefixLength, bool IsUp, bool HasGateway);`
  - `public static IReadOnlyList<IPAddress> ShowInstallPlan.SweepAddresses(IEnumerable<AdapterInfo> adapters)`: IPv4 only, up and with a gateway; a prefix shorter than 24 is treated as 24 around the address; network and broadcast addresses dropped; own addresses skipped; no duplicates.
  - `public enum DeviceKind { EchoShow5, Emulator, Other }` and `public static DeviceKind ShowInstallPlan.Kind(string? device, string? abi)`.
  - `public enum InstallStep { Install, Update, Replace, AlreadyHas }` and `public static InstallStep ShowInstallPlan.Decide(ReleaseVersion target, int? installedBuild, uint? installedSigner, uint? releaseSigner)`. Order: nothing installed → `Install`; both signers known and different → `Replace`; installed below the target → `Update`; otherwise `AlreadyHas`. An unknown signer on either side is treated as the same, and the install result's `SignatureMismatch` catches it later.
  - `public static bool ShowInstallPlan.TryParseTarget(string address, string port, out string host, out int portNumber, out string? problem)`: host is an IPv4 address or a name; port is 1–65535, empty meaning 5555.

- [ ] **Step 1: Write the failing tests** in `UpdatesTests.cs`:
  - `Sweeps_the_24_of_each_adapter`: `192.168.1.20/24` up with a gateway → 253 addresses (`.1`–`.254` minus `.20`).
  - `Big_subnet_is_cut_to_the_24_around_the_pc`: `10.4.7.9/16` → 253 addresses, all `10.4.7.x`. A `100.101.2.3/10` VPN adapter with a gateway → 253 addresses.
  - `Adapters_without_a_gateway_or_down_are_left_out`: `172.24.0.1/20` without a gateway (WSL), and a down adapter → none.
  - `Two_adapters_on_the_same_24_are_swept_once`.
  - `Kind_reads_the_device`: `("checkers", "armeabi-v7a")` → `EchoShow5`; `("generic_x86_64", "x86_64")` → `Emulator`; `(null, "x86_64")` → `Emulator`; `("emu64x", null)` → `Emulator`; `("sailfish", "arm64-v8a")` → `Other`; `(null, null)` → `Other`.
  - `Decide_checks_the_signer_before_the_build`: installed 70, signer A, release signer B, target 63 → `Replace`. Installed none → `Install`. Installed 60, same signer, target 63 → `Update`. Installed 63, same → `AlreadyHas`. Installed 70, same → `AlreadyHas`. Installed 60, signer unknown → `Update`.
  - `Typed_address_is_checked`: `("192.168.1.111", "")` → ok, port 5555. `("192.168.1.", "5555")`, `("", "")` and `("192.168.1.111", "70000")` → not ok, each with a problem message. `("show.local", "5555")` → ok (resolving happens at connect time).
- [ ] **Step 2: Run** `dotnet test tests/EchoPanel.Core.Tests --filter UpdatesTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `ShowInstallPlan`.
- [ ] **Step 4: Run** the whole suite: PASS.
- [ ] **Step 5: Commit** `Updates: which addresses to search, what a device is, and what installing on it means`.

### Task 4: ShowAdb and ShowInstaller (Companion)

**Files:**
- Create: `src/EchoPanel.Companion/ShowAdb.cs`, `src/EchoPanel.Companion/ShowInstaller.cs`
- Modify: `src/EchoPanel.Companion/ShowUpdater.cs` (use `ShowAdb`; remembered ports; the rooted hint), `src/EchoPanel.Companion/CompanionHost.cs` (create `ShowInstaller` beside `ShowUpdates`)
- Test: `tests/EchoPanel.Core.Tests` has no companion tests, so the two Review Focus tests here exercise the pieces moved into Core: `ShowAdb`'s gate is a Core `AdbSessionGate` in `src/EchoPanel.Core/Adb/AdbSessionGate.cs`, and the search's cancel-and-dedupe is a Core `SearchRun` in `src/EchoPanel.Core/Updates/SearchRun.cs`.

**Interfaces:**
- Consumes: Task 1 `ProbeAsync`, `AdbBanner`; Task 2 `SignerHash`, `GetInstalledSignerAsync`, `UninstallAsync`; Task 3 everything; `CompanionUpdates.DownloadShowApkAsync`, `CompanionHost.ShowTargetAsync`.
- Produces (Core):
  - `public sealed class AdbSessionGate { public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, Action onWaiting, CancellationToken ct); }`: one session at a time. `onWaiting` is called when it has to wait.
  - `public sealed class SearchRun<T> { public CancellationToken Start(); public bool Add(string key, T item); public IReadOnlyList<T> Items { get; } }`: `Start` cancels the previous run and clears `Items`; `Add` ignores duplicate keys and adds from a cancelled run.
- Produces (Companion):
  - `static class ShowAdb`: `AdbSessionGate Gate`; `Task<(TcpClient Tcp, AdbConnection Adb)> ConnectAsync(string host, int port, Action onKeyOffered, CancellationToken ct)`, moved from `ShowUpdater` (keepalive, 10 s connect, `AllowTimeout` 2 min, `AdbKeyStore`).
  - `public sealed record FoundDevice(string Address, int Port, DeviceKind Kind, string? Model, bool Allowed, bool PairedAlready);`
  - `public sealed class ShowInstaller`: `IReadOnlyList<FoundDevice> Found`, `bool Searching`, `string? Status`, `bool Busy`, `event Action? Changed`; `Task SearchAsync()`; `Task InstallAsync(string host, int port, Func<string, Task<bool>> confirm, CancellationToken ct)`. `confirm` shows a question and returns the answer; the page supplies it.
  - `ShowUpdater`: `void RememberAdbPort(string address, int port)` (persisted in `show-updates.json` under the key `@{address}`). `AdbPort(panelId)` falls back to the remembered port for the panel's current address. `Record.RootHintShown`: the first successful update of each Show appends the rooted hint.

- [ ] **Step 1: Write the failing Core tests**:
  - `Installs_wait_for_the_session_in_use` (in `AdbTests.cs`): two `RunAsync` calls on one gate; the second's `onWaiting` fires and its work starts only after the first's completes.
  - `Second_search_cancels_the_first` (in `UpdatesTests.cs`): `Start` twice; the first token is cancelled; `Add` with the first run's results is ignored; adding key `192.168.1.111` twice in one run keeps one.
- [ ] **Step 2: Run** `dotnet test tests/EchoPanel.Core.Tests`. Expected: FAIL.
- [ ] **Step 3: Implement** `AdbSessionGate` and `SearchRun`. Then the companion side:
  - `ShowAdb`, with `ShowUpdater` refactored onto it with no change in behaviour.
  - `ShowInstaller.SearchAsync`:
    1. adapters from `NetworkInterface.GetAllNetworkInterfaces()` into `AdapterInfo`;
    2. sweep `ShowInstallPlan.SweepAddresses` with `Parallel.ForEachAsync` (64 at once, 800 ms TCP connect to 5555);
    3. `ProbeAsync` (2 s) on each answer;
    4. `FoundDevice` from the banner: `Allowed`, `Kind` from `ro.product.device`, `Model` from `ro.product.model`, and `PairedAlready` when a paired panel's `Address` equals it;
    5. raise `Changed` as each device is found.
  - `ShowInstaller.InstallAsync` follows the spec's steps 1–7, inside `ShowAdb.Gate`, with the Global Constraints' copy:
    1. connect;
    2. if `Kind` is `Other`, ask `confirm` with the not-a-Show question;
    3. target from `host.ShowTargetAsync`, and the APK from `DownloadShowApkAsync` for `ShowUpdatePlan.AssetFor(abi)`, else *No release…*;
    4. `Decide` with `GetInstalledSignerAsync` against `SignerHash` of the downloaded APK;
    5. on `Replace`, ask `confirm` with the Replace question, then `UninstallAsync`, then install. An install result of `SignatureMismatch` also leads to the Replace question;
    6. home screen and start only for `EchoShow5` and `Emulator`. `Other` is started only;
    7. `RememberAdbPort` when the port isn't 5555;
    8. the done message, plus the Replace line when `PairedAlready`, plus the rooted hint for an `EchoShow5`.

    Errors map the way `ShowUpdater`'s do.
- [ ] **Step 4: Run** the suite: PASS. Build: `dotnet build src/EchoPanel.Companion -f net10.0-windows10.0.19041.0`, with 0 errors and no new warnings. Then emulator check with a throwaway console referencing `EchoPanel.Core`: `ProbeAsync` on `127.0.0.1:5555` gives `Allowed`, `generic_x86_64`, and no Allow prompt on the emulator (screenshot).
- [ ] **Step 5: Commit** `Companion: find Shows on the network and install EchoPanel on one`.

### Task 5: Add a Show in Panels, and Home's pointer (Companion)

**Files:**
- Modify: `src/EchoPanel.Companion/PanelsPage.xaml` and `.xaml.cs`; `src/EchoPanel.Companion/HomePage.xaml` (the `NoShows` text) and `.xaml.cs`

**Interfaces:**
- Consumes: Task 4 `CompanionHost.Instance.ShowInstaller`.
- Produces: `PanelsPage.RequestAddShow` (static bool, like `Requested`), which Home sets before `GoToAsync("//panels")`.

- [ ] **Step 1: Build the view.**
  - An **Add a Show** button under the Shows list, which replaces `PairHint`. The hint's text moves into the view as its last line: *After the install, choose this PC on the Show, then approve the code here.*
  - The right column shows `AddShow` instead of the editor or `NoPanel`. It holds:
    - the intro line;
    - a *Searching your network…* line while `Searching`;
    - one row per `FoundDevice`, with its label per the spec, a second line for not-allowed devices, and **Install**;
    - *Not listed?* with address and port entries (port placeholder 5555) and **Install**, plus a problem label fed by `TryParseTarget`;
    - **Search again**;
    - the status label.
  - `confirm` is `DisplayAlert(title, text, "Install"/"Replace", "Cancel")`. **Install** buttons are disabled while `Busy`.
  - Opening the view starts a search. With no Shows paired, Panels opens on it.
  - Home's `NoShows` gets the Global Constraints text and a button **Add a Show** that sets `PanelsPage.RequestAddShow` and goes to `//panels`.
- [ ] **Step 2: Run** the debug companion (`dotnet run --project src/EchoPanel.Companion`) and screenshot Panels → Add a Show. Expected: the real Show at `192.168.1.111` is listed (*Android device*, as this debug companion's key isn't allowed there), with no prompt on the Show. Leave it alone: no Install on it.
- [ ] **Step 3: Emulator end to end**, typed `127.0.0.1` : `5555`:
  - (a) Emulator on the release-signed build 61, debug companion targeting the latest release (62 or newer): *Installed…*, home is `com.mikehole.echopanel/.MainActivity`, the app is running.
  - (b) Emulator on a debug-signed build (`./emulator.ps1`): the Replace question appears; **Cancel** leaves it untouched (`dumpsys` versionCode unchanged); **Replace** installs the release.
  - (c) Revoke the debug companion's key on the emulator (`adb -s emulator-5554 shell rm /data/misc/adb/adb_keys` needs root; otherwise use Settings → Developer options → Revoke). Install shows *Accept on the Show…*; let it time out. The timeout message appears and the list stays.
- [ ] **Step 4: Run** the suite: PASS. Close the debug companion.
- [ ] **Step 5: Commit** `Companion: Add a Show in Panels, and Home points to it`.

### Task 6: Docs

**Files:**
- Modify: `docs/setup.md` (stages 4 and 5, and the line 9 overview), `README.md` (quick start), `site/src/pages/index.astro` (*What you need* and step 3), `.claude/skills/echopanel/SKILL.md`, `.claude/skills/echopanel/references/codebase.md`

- [ ] **Step 1: Write the failing check**: `scratchpad\check-install-docs.ps1` exits 1 unless all of these hold:
  - `docs/setup.md` contains `Add a Show` and `Rooted debugging` within its `### adb over Wi-Fi` section, plus `Revoke USB debugging authorizations` and `guest`;
  - stage 5 has a `Without the companion` heading;
  - `README.md` contains `Add a Show`;
  - `index.astro` no longer says `adb install` in step 3;
  - `codebase.md` names `ShowInstaller.cs`, `ShowAdb.cs`, `ApkSigner.cs` and `ShowInstallPlan.cs`.
- [ ] **Step 2: Run** it. Expected: FAIL, listing each missing item.
- [ ] **Step 3: Write the docs.**
  - Stage 4 *adb over Wi-Fi*: after the restart, turn **Rooted debugging** off. The note says the connection isn't encrypted, that allowed keys don't expire (**Revoke USB debugging authorizations** clears them), and to keep the Show off guest or shared networks.
  - Stage 5: install the companion, then **Panels → Add a Show**, the Allow prompt, then pairing. The current adb commands go under *Without the companion*.
  - README: the quick start uses Add a Show.
  - Site: platform tools are needed for stage 4; the companion installs the Show app.
  - SKILL.md and codebase.md: the new files, and that a search never offers the key.
- [ ] **Step 4: Run** the check: PASS. Run `cd site; npm run build; npm run check`: PASS.
- [ ] **Step 5: Commit** `Docs: the companion installs EchoPanel on a Show`.

## After the tasks

Final whole-branch review, then hand back to Mike. Nothing is pushed. The branch still has the site commits, and `30007d3` must go to `main` on its own first; pushing all of it publishes a release and deploys the site. Mike decides when, and installs on the real Show himself through the released companion.
