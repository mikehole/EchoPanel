# Releases and Live Updates Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every push to `main` publishes a release of the Show app and the companion (one version), and the companion installs itself with a Velopack `Setup.exe`, updates itself, and then updates its Shows over adb on Wi-Fi.

**Architecture:** Versions come from the git commit count in `Directory.Build.props`. A GitHub Actions workflow builds, signs (Android: this PC's debug key from a secret) and publishes. The companion gains a managed adb client in `EchoPanel.Core/Adb`, Velopack for its own install and updates, and a Show updater that installs the matching release APK on each paired Show.

**Tech Stack:** .NET 10, .NET MAUI (Android panel, unpackaged WinUI companion), xunit 2.9, Velopack (NuGet `Velopack` + `vpk` tool), GitHub Actions on `windows-latest`.

**Spec:** `docs/superpowers/specs/2026-12-12-releases-and-updates-design.md`

## Global Constraints

- Nothing in the companion, scripts or workflow may uninstall EchoPanel from a Show, clear its data, or install with `-d` (downgrade). An install is `cmd package install -r -S <size>` only.
- Installs and updates replace the program only; `%LOCALAPPDATA%\EchoPanel\` (pairings, link certificate, layouts, tiles, Home Assistant, EchoMuse) is never moved, cleared or overwritten.
- Version: `1.0.<n>`, `<n>` = `git rev-list --count HEAD`; `ApplicationVersion` = `<n>`; fallback without git: `1.0.0` / `1`.
- Release assets: `EchoPanel-Show-arm.apk`, `EchoPanel-Show-x64.apk`, `SHA256SUMS.txt` (for the APKs), `EchoPanel-Companion-Setup.exe`, plus Velopack's packages and index under Velopack's names. Tag `v1.0.<n>`.
- Velopack pack id `EchoPanelCompanion`; install folder `%LOCALAPPDATA%\EchoPanelCompanion\` (never `%LOCALAPPDATA%\EchoPanel\`).
- The companion's adb key: RSA 2048, DPAPI-protected at `%LOCALAPPDATA%\EchoPanel\adb-key.protected`, named `EchoPanel Companion on <PC name>`.
- Update checks: at start and every 6 hours; only a Velopack-installed, non-`IsDebug` companion.
- The debug companion never updates itself; it may update its own connected Shows from the latest release.
- Real Show (192.168.1.111:5555): any install on it, by `deploy.ps1` or the companion, only after asking the user in chat. Never tap tiles. Read-only adb (`getprop`, `dumpsys`) is allowed.
- Commits on this branch end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. **Pushing to `main` publishes a release once Task 6 lands: push only when the user says so.**
- Companion files: start the companion with PowerShell `Start-Process`, never via Store Python; close it before building or installing it.

## Review Focus

1. **A Show drops off Wi-Fi mid-install.** Expected: the install fails cleanly, the old EchoPanel stays (Android installs atomically), the Show is marked "Update failed" and retried when it reconnects; no other command is sent. Test in Task 5 (`Install_that_loses_the_connection_reports_failure_and_sends_nothing_else`).
2. **Nobody taps Allow on the Show.** Expected: the connect gives up after the auth timeout with "Accept on the Show", and other Shows still update. Test in Task 4 (`Key_offer_with_no_answer_times_out`).
3. **The Show already has a newer build than the release** (a `deploy.ps1` build ahead of `main`). Expected: left alone, reported "Up to date", never downgraded. Test in Task 8 (`Newer_installed_build_is_left_alone`).
4. **A Show set up from another PC's build** (signature mismatch). Expected: reported once with Android's message, never retried, never uninstalled. Tests in Task 5 (`Signature_mismatch_is_reported_as_such`) and Task 8 (`Signature_mismatch_is_not_retried`).
5. **A downloaded APK doesn't match `SHA256SUMS.txt`** (truncated download, wrong file). Expected: nothing is installed on any Show; the update reports the mismatch. Test in Task 7 (`Wrong_hash_is_refused`).

---

## File Structure

**EchoPanel.Core (testable, platform-neutral)**
- `src/EchoPanel.Core/Updates/ReleaseVersion.cs`: parse/compare `1.0.<n>` and `v1.0.<n>`.
- `src/EchoPanel.Core/Updates/Sha256Sums.cs`: parse `SHA256SUMS.txt`, verify a file.
- `src/EchoPanel.Core/Updates/ShowUpdatePlan.cs`: decide what to do for one Show.
- `src/EchoPanel.Core/Updates/PendingShowUpdate.cs`: the "after restart, update Shows to 1.0.<n>" marker.
- `src/EchoPanel.Core/Updates/LegacyInstall.cs`: remove the pre-Velopack program folder and shortcut.
- `src/EchoPanel.Core/Adb/AdbMessage.cs`: the 24-byte header, commands, checksum.
- `src/EchoPanel.Core/Adb/AdbKey.cs`: Android public-key format, token signing.
- `src/EchoPanel.Core/Adb/AdbConnection.cs`: handshake, streams, flow control.
- `src/EchoPanel.Core/Adb/AdbDevice.cs`: the named operations the companion may use.

**Tests**
- `tests/EchoPanel.Core.Tests/AdbTests.cs`, `tests/EchoPanel.Core.Tests/FakeAdbDevice.cs`, `tests/EchoPanel.Core.Tests/UpdatesTests.cs`, fixtures in `tests/EchoPanel.Core.Tests/Fixtures/adb/` (`test-adbkey`, `test-adbkey.pub`).

**Companion (Windows)**
- `src/EchoPanel.Companion/Platforms/Windows/Program.cs`: custom `Main` that runs Velopack first.
- `src/EchoPanel.Companion/CompanionUpdates.cs`: release check, download, apply, pending marker.
- `src/EchoPanel.Companion/ShowUpdater.cs`: updates Shows over adb, per-Show status.
- `src/EchoPanel.Companion/AdbKeyStore.cs`: creates/loads the DPAPI-protected adb key.
- Modified: `HomePage.xaml(.cs)` (update bar, Update all Shows), `PanelsPage.xaml(.cs)` (per-Show status and Update), `CompanionHost.cs` (owns the two services, triggers on Show connect), `Platforms/Windows/TrayIcon.cs` (one notification per version), `CompanionFiles.cs` (`Version`), `EchoPanel.Companion.csproj`.

**Build and scripts**
- `Directory.Build.props`: version from git.
- `.github/workflows/release.yml`: the release build.
- `deploy.ps1`: downgrade guard.
- `install-companion.ps1`: build, `vpk pack`, run Setup.
- `docs/setup.md`, `README.md`: install from a release.

---

### Task 1: Velopack spike (throwaway gate)

**Files:** none kept. Work in a scratch copy: `git worktree add <scratchpad>\velospike HEAD` (outside the repo's tracked tree), delete it afterwards.

**Interfaces:**
- Produces: a yes/no answer, and if yes, the exact `Main` shape and `vpk pack` arguments that worked, recorded in the ledger for Tasks 6–7.

- [ ] **Step 1:** Install the tool: `dotnet tool install -g vpk`. Expected: `vpk -h` prints usage.
- [ ] **Step 2:** In the scratch copy, add `Velopack` (latest stable, not 1.2.158) to the companion, define `DISABLE_XAML_GENERATED_MAIN`, and add `Platforms/Windows/Program.cs` whose `[STAThread] static void Main(string[] args)` calls `VelopackApp.Build().Run()` first, then `WinRT.ComWrappersSupport.InitializeComWrappers()` and `Microsoft.UI.Xaml.Application.Start(...)` creating `new App()` under a `DispatcherQueueSynchronizationContext`.
- [ ] **Step 3:** Build **Debug** (so `CompanionFiles.IsDebug` keeps the spike on its own data folder and port 8791, away from the user's companion and pairings), self-contained for Windows only: `dotnet build src/EchoPanel.Companion -c Debug -f net10.0-windows10.0.19041.0 -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true -p:CompanionTitle="EchoPanel Spike"`. Expected: builds; output folder has `coreclr.dll`. If it fails on `EchoPanel.UI`'s Android target, try setting those properties only when `TargetFramework` is the Windows one (a conditional `PropertyGroup` in the companion csproj). If neither works, fall back to framework-dependent and `vpk pack --framework net10.0-x64-desktop`; record which.
- [ ] **Step 4:** `vpk pack --packId EchoPanelSpike --packVersion 1.0.1 --packDir <output> --mainExe EchoPanel.Companion.exe --outputDir <scratch>\releases`, run the produced Setup. Expected: the app installs under `%LOCALAPPDATA%\EchoPanelSpike\`, starts, shows its window and tray icon, and appears in Settings → Apps. It's a Debug build, so the user's companion keeps running and `%LOCALAPPDATA%\EchoPanel\` is never touched; quit any `dotnet run` debug companion first (it shares port 8791). Check the Release flags build too (same command with `-c Release`, build only, don't run).
- [ ] **Step 5:** Pack `1.0.2` the same way, and from the running spike call `UpdateManager` with a local `SimpleFileSource` on `<scratch>\releases`: `CheckForUpdatesAsync`, `DownloadUpdatesAsync`, `ApplyUpdatesAndRestart`. Expected: restarts as 1.0.2.
- [ ] **Step 6:** Uninstall the spike from Settings → Apps; remove the scratch worktree. Record in the ledger: works / doesn't, the `Main`, the build flags, the `vpk` arguments. **If MAUI won't start under Velopack: stop the plan and tell the user** (the spec says to come back to the installer choice).

---

### Task 2: Versions from git

**Files:**
- Modify: `Directory.Build.props`, `src/EchoPanel.Panel/EchoPanel.Panel.csproj:22-23`, `src/EchoPanel.Companion/EchoPanel.Companion.csproj:22-23`, `src/EchoPanel.Companion/CompanionFiles.cs`
- Create: `src/EchoPanel.Core/Updates/ReleaseVersion.cs`
- Test: `tests/EchoPanel.Core.Tests/UpdatesTests.cs`

**Interfaces:**
- Produces: MSBuild property `EchoPanelBuildNumber` (overridable with `-p:EchoPanelBuildNumber=N`); `ApplicationVersion=$(EchoPanelBuildNumber)`, `ApplicationDisplayVersion=1.0.$(EchoPanelBuildNumber)`, `Version=1.0.$(EchoPanelBuildNumber)` in both apps.
- Produces: `public readonly record struct ReleaseVersion(int Build) : IComparable<ReleaseVersion>` with `static bool TryParse(string? text, out ReleaseVersion v)` (accepts `1.0.57`, `v1.0.57`, `1.0.57+sha`), `override string ToString()` → `1.0.57`, `string Tag` → `v1.0.57`.
- Produces: `CompanionFiles.Version` (`ReleaseVersion`, from the assembly's informational version).

- [ ] **Step 1: Write the failing tests** in `UpdatesTests.cs`:

```csharp
[Theory]
[InlineData("1.0.57", 57)]
[InlineData("v1.0.57", 57)]
[InlineData("1.0.57+9f86d08", 57)]
public void Parses_release_versions(string text, int build)
{
    Assert.True(ReleaseVersion.TryParse(text, out var v));
    Assert.Equal(build, v.Build);
}

[Theory]
[InlineData("2.0.1")] [InlineData("1.0")] [InlineData("")] [InlineData(null)] [InlineData("v1.0.x")]
public void Refuses_anything_else(string? text) => Assert.False(ReleaseVersion.TryParse(text, out _));

[Fact]
public void Compares_by_build_and_prints_tag()
{
    Assert.True(new ReleaseVersion(58) > new ReleaseVersion(57));
    Assert.Equal("v1.0.57", new ReleaseVersion(57).Tag);
    Assert.Equal("1.0.57", new ReleaseVersion(57).ToString());
}
```

- [ ] **Step 2:** Run `dotnet test tests/EchoPanel.Core.Tests --filter UpdatesTests`. Expected: FAIL, `ReleaseVersion` not defined.
- [ ] **Step 3:** Implement `ReleaseVersion` (comparison operators included).
- [ ] **Step 4:** In `Directory.Build.props`, add a target `EchoPanelVersion` (`BeforeTargets="PrepareForBuild"`) that, unless `EchoPanelBuildNumber` was passed in, runs `git rev-list --count HEAD` (`Exec ConsoleToMSBuild="true" ContinueOnError="true"`) and sets `EchoPanelBuildNumber` (1 when git fails), then `ApplicationVersion`, `ApplicationDisplayVersion`, `Version` and `InformationalVersion` from it. Remove the fixed version lines from both csproj files. Step 5 checks the Android manifest really carries the number. If Android has already read `ApplicationVersion` by then, move the target earlier (before .NET for Android's manifest generation) or, failing that, have `deploy.ps1`, `emulator.ps1`, `install-companion.ps1` and CI pass `-p:EchoPanelBuildNumber`, and record the choice in the ledger.
- [ ] **Step 5:** Run `dotnet test tests/EchoPanel.Core.Tests` (PASS), then build the panel for the emulator and check the manifest: `./emulator.ps1` build, then `aapt2 dump badging <apk>` (from the Android SDK build-tools) shows `versionCode='<git rev-list --count HEAD>' versionName='1.0.<same>'`. Build the companion and check `EchoPanel.Companion.exe`'s file version is `1.0.<n>`.
- [ ] **Step 6: Commit** `Versions: one number for both apps, from the commit count`.

---

### Task 3: `deploy.ps1` refuses a downgrade

**Files:**
- Modify: `deploy.ps1`

**Interfaces:**
- Consumes: `EchoPanelBuildNumber` (Task 2): the script computes it with `git rev-list --count HEAD` and passes `-p:EchoPanelBuildNumber=<n>` so script and build agree.

- [ ] **Step 1:** On the **emulator only**, find out what `-t:Run` does on a downgrade and on a signature mismatch: install a build with `-p:EchoPanelBuildNumber=9999` via `./emulator.ps1`, then run the normal emulator deploy (lower number). Record Android's message and whether anything was uninstalled (`dumpsys package com.mikehole.echopanel | grep firstInstallTime` unchanged, pairing preferences still there). Then reinstall a normal build to leave the emulator as it was. Expected: `INSTALL_FAILED_VERSION_DOWNGRADE` and no uninstall. **If .NET's install target uninstalls and retries, stop and tell the user before going further.**
- [ ] **Step 2:** Add to `deploy.ps1`, after `adb connect`: read the installed versionCode with `adb -s $Device shell dumpsys package com.mikehole.echopanel` (`versionCode=(\d+)`); if it's greater than this build's number, throw `"The Show has EchoPanel build $installed; this checkout is build $n, which would be a downgrade. Update this checkout (git pull) first."`. No app installed: carry on. Pass `-p:EchoPanelBuildNumber=$n` to the build.
- [ ] **Step 3:** Verify on the emulator (emulator.ps1 uses the same guard if it shares the code; otherwise run `deploy.ps1 -Device emulator-5554` against a deliberately newer installed build): Expected: the script stops with the message and the emulator's app is untouched.
- [ ] **Step 4: Commit** `deploy.ps1: refuse to install an older build over a newer one`.

---

### Task 4: adb protocol (`EchoPanel.Core/Adb`)

**Files:**
- Create: `src/EchoPanel.Core/Adb/AdbMessage.cs`, `AdbKey.cs`, `AdbConnection.cs`
- Test: `tests/EchoPanel.Core.Tests/AdbTests.cs`, `tests/EchoPanel.Core.Tests/FakeAdbDevice.cs`, `tests/EchoPanel.Core.Tests/Fixtures/adb/test-adbkey(.pub)`

**Interfaces:**
- Produces: `public static class AdbKey { string AndroidPublicKey(RSA key); byte[] Sign(RSA key, byte[] token); }` (PKCS#1 v1.5 over the token as a SHA-1 digest).
- Produces: `public sealed class AdbConnection : IAsyncDisposable` with `static Task<AdbConnection> ConnectAsync(Stream transport, RSA key, string keyName, TimeSpan authTimeout, Action? onKeyOffered, CancellationToken ct)`, `string Banner`, `int MaxData`, `Task<string> RunAsync(string service, CancellationToken ct)` (open, read all output until close), `Task<string> RunWithInputAsync(string service, Stream input, long length, CancellationToken ct)` (open, write `length` bytes in `MaxData` pieces waiting for OKAY each, then read output until close).
- Produces: `public sealed class AdbAuthTimeoutException : TimeoutException`, `public sealed class AdbRefusedException : IOException` (device sent CLSE to an OPEN).
- Test helper `FakeAdbDevice`: an in-memory device over a two-way in-memory stream (a small pair of connected streams written for the tests), configurable: `RequireAuth`, `AcceptsKey(string androidPublicKey)`, `NeverAnswersKeyOffer`, `Services: Dictionary<string, Func<byte[] input, string output>>`, `SendLateCloseForPreviousStream`, `DropAfterBytes(long)`; records `OpenedServices`.

- [ ] **Step 1: Create the key fixture** with Google's adb (test key only, never the user's): `adb keygen tests/EchoPanel.Core.Tests/Fixtures/adb/test-adbkey`. Mark both files `CopyToOutputDirectory`.
- [ ] **Step 2: Write the failing tests:**

```csharp
[Fact] public void Public_key_matches_adbs_own_format()
// load Fixtures/adb/test-adbkey (PEM), AdbKey.AndroidPublicKey(key) == first field of test-adbkey.pub

[Fact] public void Header_carries_magic_and_byte_sum()
// AdbMessage for OPEN with payload "shell:id\0": bytes 20..23 == OPEN ^ 0xFFFFFFFF; bytes 16..19 == sum of payload bytes

[Fact] public async Task Connects_with_a_signature_the_device_accepts()
// fake RequireAuth, AcceptsKey(fixture key) → ConnectAsync succeeds, onKeyOffered not called, Banner starts "device::"

[Fact] public async Task Offers_the_key_when_the_signature_is_unknown()
// fake RequireAuth, accepts any offered key after offer → onKeyOffered called once, connect succeeds

[Fact] public async Task Key_offer_with_no_answer_times_out()
// fake NeverAnswersKeyOffer, authTimeout 200 ms → throws AdbAuthTimeoutException within 2 s

[Fact] public async Task Runs_a_command_and_returns_its_output()
// Services["shell:echo hi"] = _ => "hi\n" → RunAsync == "hi\n"

[Fact] public async Task Ignores_a_late_close_for_an_earlier_stream()
// SendLateCloseForPreviousStream; RunAsync twice → both outputs returned, no AdbRefusedException

[Fact] public async Task Refused_service_throws()
// unknown service → AdbRefusedException

[Fact] public async Task Streams_input_in_pieces_no_bigger_than_maxdata()
// fake maxdata 4096, 20,000-byte input to "exec:cat" → output == input; every WRTE payload ≤ 4096
```

- [ ] **Step 3:** Run `dotnet test tests/EchoPanel.Core.Tests --filter AdbTests`. Expected: FAIL (types not defined).
- [ ] **Step 4:** Implement from AOSP's protocol (`CNXN` version `0x01000001`, maxdata 256 KiB, `host::features=cmd`); the spike's code in the session scratchpad `adbspike/adb.cs` is a reference, made async and cancellable. Skip messages whose `arg1` isn't the stream being opened. On `AUTH` token: sign first; on a second token: offer the key (`AUTH` type 3, `"<base64> <keyName>\0"`), call `onKeyOffered`, then wait up to `authTimeout` for `CNXN`.
- [ ] **Step 5:** Run the tests. Expected: PASS, and the whole suite still passes.
- [ ] **Step 6: Commit** `Adb: a managed adb client for the companion (protocol, key, streams)`.

---

### Task 5: `AdbDevice`, the only operations allowed

**Files:**
- Create: `src/EchoPanel.Core/Adb/AdbDevice.cs`
- Test: `tests/EchoPanel.Core.Tests/AdbTests.cs` (more tests)

**Interfaces:**
- Consumes: `AdbConnection` (Task 4).
- Produces: `public sealed class AdbDevice(AdbConnection connection)` with:
  - `Task<string> GetPropertyAsync(string name, CancellationToken ct)` (name must match `^[a-z0-9._]+$`, else `ArgumentException`)
  - `Task<int?> GetInstalledVersionCodeAsync(string package, CancellationToken ct)` (null when not installed)
  - `Task<InstallResult> InstallAsync(Stream apk, long length, CancellationToken ct)`; `public sealed record InstallResult(InstallOutcome Outcome, string Message)`; `public enum InstallOutcome { Installed, SignatureMismatch, Failed }`
  - `Task<string?> GetHomeActivityAsync(CancellationToken ct)`, `Task SetHomeActivityAsync(string component, CancellationToken ct)`, `Task StartActivityAsync(string component, CancellationToken ct)` (component must match `^[A-Za-z0-9_.]+/[A-Za-z0-9_.$]+$`)
  - `public const string Package = "com.mikehole.echopanel"`, `public const string MainActivity = "com.mikehole.echopanel/com.mikehole.echopanel.MainActivity"`.
- Services used, exactly: `shell:getprop <name>`, `shell:dumpsys package <package>` (parse `versionCode=(\d+)`), `exec:cmd package install -r -S <length>`, `shell:cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.HOME`, `shell:cmd package set-home-activity <component>`, `shell:am start -n <component>`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public async Task Reads_the_installed_version_code()            // dumpsys output with "versionCode=57 minSdk=30" → 57; empty → null
[Fact] public async Task Install_streams_the_apk_and_reports_success() // "Success\n" → Installed; fake received exactly the APK bytes
[Fact] public async Task Signature_mismatch_is_reported_as_such()     // "Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: ...]" → SignatureMismatch, Message keeps Android's text
[Fact] public async Task Install_that_loses_the_connection_reports_failure_and_sends_nothing_else()
// DropAfterBytes(half) → Failed; OpenedServices has only the install
[Fact] public async Task Never_asks_for_uninstall_clear_or_downgrade()
// drive every public method; no opened service contains "uninstall", " clear", "pm clear", " -d" or "rm "
[Fact] public void Refuses_unsafe_names()                              // GetPropertyAsync("x; reboot") and SetHomeActivityAsync("a b") → ArgumentException
[Fact] public async Task Home_activity_round_trips()                   // resolve-activity output last line "com.mikehole.echopanel/.MainActivity" → returned as is
```

- [ ] **Step 2:** Run `--filter AdbTests`. Expected: FAIL.
- [ ] **Step 3:** Implement `AdbDevice`.
- [ ] **Step 4:** Run the tests. Expected: PASS.
- [ ] **Step 5: Emulator check** (no Show): a throwaway console in the scratchpad referencing `EchoPanel.Core`, connecting to `127.0.0.1:5555`: read `ro.product.cpu.abi` (`x86_64`), the installed versionCode, reinstall the emulator's current Debug APK, confirm home is still `com.mikehole.echopanel/.MainActivity`, start it. Expected: all succeed; emulator left as before.
- [ ] **Step 6: Commit** `Adb: AdbDevice, the handful of operations the companion may run`.

---

### Task 6: Velopack in the companion, and `install-companion.ps1`

**Files:**
- Create: `src/EchoPanel.Companion/Platforms/Windows/Program.cs`, `src/EchoPanel.Core/Updates/LegacyInstall.cs`
- Modify: `src/EchoPanel.Companion/EchoPanel.Companion.csproj`, `src/EchoPanel.Companion/CompanionHost.cs` (call legacy cleanup on start), `install-companion.ps1`
- Test: `tests/EchoPanel.Core.Tests/UpdatesTests.cs`

**Interfaces:**
- Consumes: Task 1's recorded `Main`, build flags and `vpk` arguments; Task 2's version.
- Produces: `public static class LegacyInstall { static bool Remove(string programFolder, string shortcutPath, string runningFrom); }`: deletes the folder and shortcut if they exist and `runningFrom` is not inside `programFolder`; returns whether it removed anything.
- Produces: `CompanionFiles.IsVelopackInstalled` (`bool`, from Velopack's `VelopackLocator`/`UpdateManager.IsInstalled`), false for `IsDebug`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Removes_the_old_program_folder_and_shortcut()      // temp folder + .lnk exist → removed, returns true
[Fact] public void Never_removes_the_folder_it_is_running_from()      // runningFrom inside programFolder → nothing removed, false
[Fact] public void Missing_old_install_is_fine()                      // neither exists → false, no exception
[Fact] public void Never_touches_the_data_folder()                     // a sibling "EchoPanel" data folder with a file survives
```

- [ ] **Step 2:** Run `--filter UpdatesTests`. Expected: FAIL.
- [ ] **Step 3:** Implement `LegacyInstall`; add Velopack, `DISABLE_XAML_GENERATED_MAIN`, `Program.cs` and the Windows-only self-contained properties exactly as Task 1 proved. Call `LegacyInstall.Remove(%LOCALAPPDATA%\Programs\EchoPanel Companion, <Start menu>\EchoPanel Companion.lnk, AppContext.BaseDirectory)` at start when `IsVelopackInstalled`.
- [ ] **Step 4:** Rewrite `install-companion.ps1`: refuse if the companion is running (as now); compute `<n>`; build as Task 1 proved; `vpk pack --packId EchoPanelCompanion --packVersion 1.0.<n> ...` into `artifacts\companion\`; run the produced Setup; print where it installed.
- [ ] **Step 5:** Run the tests (PASS). Then, **with the user's OK in chat** (it replaces their running companion's install; pairings stay in `%LOCALAPPDATA%\EchoPanel\`): quit the companion, run `./install-companion.ps1`. Expected: the companion starts from `%LOCALAPPDATA%\EchoPanelCompanion\current\`, appears in Settings → Apps as 1.0.<n>, the old folder and shortcut are gone, and the Show still shows "connected" with its layout (pairing intact). The debug companion (`dotnet run`) still starts.
- [ ] **Step 6: Commit** `Companion: installs and runs through Velopack; install-companion.ps1 packs and runs its Setup`.

---

### Task 7: Checking for and applying a companion update

**Files:**
- Create: `src/EchoPanel.Core/Updates/Sha256Sums.cs`, `src/EchoPanel.Core/Updates/PendingShowUpdate.cs`, `src/EchoPanel.Companion/CompanionUpdates.cs`
- Modify: `src/EchoPanel.Companion/HomePage.xaml(.cs)`, `src/EchoPanel.Companion/Platforms/Windows/TrayIcon.cs`, `src/EchoPanel.Companion/CompanionHost.cs`
- Test: `tests/EchoPanel.Core.Tests/UpdatesTests.cs`

**Interfaces:**
- Consumes: `ReleaseVersion` (Task 2), `CompanionFiles.IsVelopackInstalled` (Task 6).
- Produces: `public sealed class Sha256Sums { static Sha256Sums Parse(string text); bool Verify(string fileName, Stream content); }` (lines `<64 hex>  <name>`; unknown name → false).
- Produces: `public sealed record PendingShowUpdate(ReleaseVersion Version) { static PendingShowUpdate? Load(string path); void Save(string path); static void Clear(string path); }` at `%LOCALAPPDATA%\EchoPanel\updates\pending.json`.
- Produces: `public sealed class CompanionUpdates` with `ReleaseVersion? Available { get; }`, `string? Notes { get; }`, `event Action? Changed`, `Task CheckAsync(CancellationToken ct)`, `Task<string?> DownloadShowApkAsync(ReleaseVersion v, string abiAsset, CancellationToken ct)` (downloads to `%LOCALAPPDATA%\EchoPanel\updates\<v>\`, verifies against that release's `SHA256SUMS.txt`, returns the path or null), `Task UpdateAsync(IEnumerable<string> abiAssets, CancellationToken ct)` (download APKs and verify, save `PendingShowUpdate`, Velopack download, `ApplyUpdatesAndRestart`).
- Release URLs: `https://github.com/mikehole/EchoPanel/releases/download/<tag>/<asset>`; Velopack source `new GithubSource("https://github.com/mikehole/EchoPanel", null, false)`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Right_hash_is_accepted()       // sums line for "EchoPanel-Show-arm.apk" matching the bytes → true
[Fact] public void Wrong_hash_is_refused()        // one byte changed → false
[Fact] public void Unknown_file_is_refused()      // name not listed → false
[Fact] public void Pending_update_round_trips()   // Save(path) then Load(path) == same version; Clear → Load returns null
```

- [ ] **Step 2:** Run `--filter UpdatesTests`. Expected: FAIL.
- [ ] **Step 3:** Implement `Sha256Sums`, `PendingShowUpdate`, then `CompanionUpdates` (checks only when `IsVelopackInstalled`; at start and every 6 hours; network errors are logged and quiet).
- [ ] **Step 4:** Home page: a bar when `Available` is set: "EchoPanel <version> is available", the notes (collapsed), and **Update**. Tray: one notification per new version (remember the last notified version in `%LOCALAPPDATA%\EchoPanel\updates\notified.txt`).
- [ ] **Step 5:** Run the tests (PASS). Manual check with two local packages (as in Task 1, using a `SimpleFileSource` override available only in a Debug build of `CompanionUpdates`): bar appears, Update restarts into the newer version, `pending.json` exists afterwards.
- [ ] **Step 6: Commit** `Companion: tells you about a new release and updates itself`.

---

### Task 8: Updating Shows

**Files:**
- Create: `src/EchoPanel.Core/Updates/ShowUpdatePlan.cs`, `src/EchoPanel.Companion/ShowUpdater.cs`, `src/EchoPanel.Companion/AdbKeyStore.cs`
- Modify: `src/EchoPanel.Companion/PanelsPage.xaml(.cs)`, `src/EchoPanel.Companion/HomePage.xaml(.cs)` (Update all Shows), `src/EchoPanel.Companion/CompanionHost.cs` (start after a pending update; retry when a Show connects)
- Test: `tests/EchoPanel.Core.Tests/UpdatesTests.cs`

**Interfaces:**
- Consumes: `AdbConnection`, `AdbDevice` (Tasks 4–5), `CompanionUpdates.DownloadShowApkAsync`, `PendingShowUpdate` (Task 7), `ReleaseVersion` (Task 2), `PanelInfo.Address` (existing).
- Produces: `public static class ShowUpdatePlan { static ShowAction Decide(ReleaseVersion target, bool releaseExists, int? installedVersionCode, string? abi, bool hadSignatureMismatch); static string AssetFor(string? abi); }`; `public enum ShowAction { UpToDate, Install, NoRelease, SignatureMismatch }`. `AssetFor("x86_64")` = `EchoPanel-Show-x64.apk`; anything else (`armeabi-v7a`, `arm64-v8a`, null) = `EchoPanel-Show-arm.apk`.
- Produces: `public sealed class ShowUpdater` with `IReadOnlyDictionary<string, ShowUpdateStatus> Status`, `event Action? Changed`, `Task UpdateAsync(string panelId, ReleaseVersion target, CancellationToken ct)`, `Task UpdateAllAsync(ReleaseVersion target, CancellationToken ct)` (one Show at a time); `public sealed record ShowUpdateStatus(string Text, bool Busy)`; per-Show adb port stored in `%LOCALAPPDATA%\EchoPanel\show-updates.json` (default 5555) with the signature-mismatch flag.
- Produces: `public static class AdbKeyStore { static RSA LoadOrCreate(); }` (DPAPI via the existing `Dpapi` helper).

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Older_build_is_installed()                 // target 60, installed 57 → Install
[Fact] public void Same_build_is_up_to_date()                 // 60 vs 60 → UpToDate
[Fact] public void Newer_installed_build_is_left_alone()      // target 60, installed 75 → UpToDate
[Fact] public void Not_installed_is_installed()               // installed null → Install
[Fact] public void No_release_means_nothing_to_install()      // releaseExists false → NoRelease
[Fact] public void Signature_mismatch_is_not_retried()        // hadSignatureMismatch true → SignatureMismatch
[Theory]
[InlineData("x86_64", "EchoPanel-Show-x64.apk")]
[InlineData("armeabi-v7a", "EchoPanel-Show-arm.apk")]
[InlineData("arm64-v8a", "EchoPanel-Show-arm.apk")]
[InlineData(null, "EchoPanel-Show-arm.apk")]
public void Picks_the_apk_for_the_processor(string? abi, string asset) => Assert.Equal(asset, ShowUpdatePlan.AssetFor(abi));
```

- [ ] **Step 2:** Run `--filter UpdatesTests`. Expected: FAIL.
- [ ] **Step 3:** Implement `ShowUpdatePlan`, `AdbKeyStore`, `ShowUpdater`: per Show, connect `TcpClient(<Address>, <port>)` with 2-minute auth timeout (status "Accept on the Show: tick Always allow, then Allow" when the key is offered), read `ro.product.cpu.abi` and versionCode, `Decide`, download the asset, install, check home (set to `AdbDevice.MainActivity` if not), start it. Status texts: "Up to date", "Updating…", "Updated to <v>", "Accept on the Show…", "Can't reach adb on <address>:<port>", "Update failed: <Android message>", "Installed from another PC's build: update it with that PC, or reinstall by hand" (never retried).
- [ ] **Step 4:** Wiring: after start, if `PendingShowUpdate` exists and the companion's version ≥ it, `UpdateAllAsync` and clear it. When a Show connects and a target is pending or the Show was marked failed, retry it. Panels page: status per Show, **Update** when out of date (installed < companion and a release of the companion's version exists), adb port field. Home page: **Update all Shows** when any is out of date. Debug companion: **Update** available for its connected Shows, target = latest release.
- [ ] **Step 5:** Run the tests (PASS). Emulator check: debug companion running, emulator connected to it, a release (or a locally packed equivalent served from the scratchpad through the Debug-only source override) older than the emulator's build → "Up to date"; newer → installs, home kept, app restarted. Expected statuses as listed.
- [ ] **Step 6: Commit** `Companion: updates its Shows over adb, one at a time, keeping EchoPanel as home`.

---

### Task 9: The release workflow

**Files:**
- Create: `.github/workflows/release.yml`

**Interfaces:**
- Consumes: Task 2 (`-p:EchoPanelBuildNumber`), Task 1/6 build flags and `vpk` arguments, asset names from Global Constraints.
- Secrets (names): `ANDROID_SIGNING_KEYSTORE` (base64 of `debug.keystore`), `ANDROID_SIGNING_STORE_PASSWORD`, `ANDROID_SIGNING_KEY_ALIAS`, `ANDROID_SIGNING_KEY_PASSWORD`.

- [ ] **Step 1:** Write `release.yml`: `on: push: branches: [main], paths-ignore: ['docs/**', '**/*.md', '.claude/**']` and `workflow_dispatch`; `permissions: contents: write`; one `windows-latest` job: checkout `fetch-depth: 0`; compute `n`; skip everything if tag `v1.0.<n>` exists; `actions/setup-dotnet` 10.0.x; `dotnet workload install maui-android maui-windows`; `actions/setup-java` microsoft 17; `dotnet test tests/EchoPanel.Core.Tests`; write the keystore to `$RUNNER_TEMP`; build the panel twice (`-c Release -f net10.0-android -p:AndroidPackageFormat=apk -p:AndroidKeyStore=true -p:AndroidSigningKeyStore=... -p:AndroidSigningStorePass=... -p:AndroidSigningKeyAlias=... -p:AndroidSigningKeyPass=... -p:EchoPanelBuildNumber=<n>`, the second with `-p:ForEmulator=true`); copy to the fixed APK names; write `SHA256SUMS.txt`; build the companion and upload its output with `actions/upload-artifact` (the future signing hook); `dotnet tool install -g vpk`; `vpk download github --repoUrl https://github.com/mikehole/EchoPanel --token ${{ secrets.GITHUB_TOKEN }}` (ignore failure on the first release); `vpk pack` as Task 6; copy Velopack's Setup to `EchoPanel-Companion-Setup.exe`; `gh release create v1.0.<n> --generate-notes` with all assets; delete the keystore in an `always()` step.
- [ ] **Step 2:** Validate locally what can be: `actionlint` if available, else a careful read; the `vpk`/build commands were already run in Tasks 1 and 6.
- [ ] **Step 3: Commit** `Releases: build, sign and publish both apps on every push to main`. **Do not push.**

---

### Task 10: Docs, first release and rollout (with the user)

**Files:**
- Modify: `docs/setup.md` (stage 5: install the companion from the latest release's Setup, then the companion installs EchoPanel on the Show; building from source moves to a "Building it yourself" section), `README.md` (a Download line), `.claude/skills/echopanel/SKILL.md` and `references/codebase.md` (Adb, Updates, Velopack, release workflow, "pushing to main publishes a release").

- [ ] **Step 1:** Update the docs; commit `Docs: install from a release; how updates work`.
- [ ] **Step 2: Ask the user** to approve sending the signing key to GitHub. On yes: `gh secret set` the four secrets from `%LOCALAPPDATA%\Xamarin\Mono for Android\debug.keystore` (base64 via PowerShell, never printed) and the known debug values (`android` / `androiddebugkey` / `android`).
- [ ] **Step 3: Ask the user** to approve pushing to `main` (it publishes the first release). On yes: merge/push, watch the run, then check the release has exactly the asset names in Global Constraints, and `SHA256SUMS.txt` matches the downloaded APKs.
- [ ] **Step 4:** Install the release on this PC by running `EchoPanel-Companion-Setup.exe` (**ask first**). Expected: same as Task 6 Step 5, version = the release.
- [ ] **Step 5:** Emulator via the debug companion's **Update** (Task 8's check against the real release).
- [ ] **Step 6: Ask the user**, then press **Update** for the real Show on the Panels page. Expected: the Show prompts once to allow the PC (the user taps), installs, stays home, restarts; afterwards pairing, layout, Home Assistant tiles and EchoMuse connection (`/proc/net/tcp6`, port 2242 hex) are as before; `firstInstallTime` unchanged.
- [ ] **Step 7:** A second push (any small change, with the user's OK) to prove the full loop: bar appears on the installed companion, Update, companion restarts, the Show updates without asking again.

---

### Task 11: Download button on mikehole.com (other repository, after Task 10)

**Files:**
- Modify: `C:\src\mike-hole\mikehole.com\src\pages\echopanel.astro` ("Get one" section)

- [ ] **Step 1:** Add **Download for Windows** linking `https://github.com/mikehole/EchoPanel/releases/latest/download/EchoPanel-Companion-Setup.exe`, with the three lines from spec section 9.
- [ ] **Step 2:** `npx astro build` (PowerShell 7) and preview; screenshot desktop and phone as before.
- [ ] **Step 3:** Commit in mikehole.com; **publish only when the user says so** (pushing its `main` deploys the site).
