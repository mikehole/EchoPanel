# Pair again without help — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Show whose paired companion is gone (reinstalled, data removed) can be paired again by the person, from the Show or from the companion's Add a Show, with no adb commands.

**Architecture:** Two small pure pieces in `EchoPanel.Core.Link` decide things (`LinkWatch`: when the PC counts as lost and what the status line says; `PairOffer`: what the Show does when a companion offers to pair). The panel uses them: its home status line turns into "Can't find *PC*" and a tap offers pairing with another PC; an intent extra sent over adb asks it to pair with a given companion. The companion's Add a Show sends that intent after an install or update when the Show isn't paired with it.

**Tech Stack:** .NET 10, MAUI (Android panel, Windows companion), xUnit.

**Spec:** the short design approved in conversation on 2026-12-14 (quoted here):
1. On the Show: after about 2 minutes without its PC, the top-left status reads "Can't find *PC*"; tapping offers **Pair with another PC** (forgets the pairing, opens Pair with your PC; says this is what to do after reinstalling the companion) or **Keep waiting**.
2. Companion Add a Show: when it installs or updates a Show not paired with this PC, it tells the Show over adb to offer pairing with this PC; the Show asks on its own screen "Pair with *this PC*?", then the normal code approval.
3. Docs: setup guide, "If you reinstall the companion".

## Global Constraints

- Lost after `TimeSpan.FromMinutes(2)` without a connection.
- Intent extra name `echopanel.pair`; its value is a companion id, exactly `^[0-9a-f]{32}$` (`Guid.ToString("N")`); anything else is ignored by the Show and refused by `AdbDevice`.
- Nothing sent over adb may contain uninstall, `pm clear`, `rm` (AdbTests' forbidden list).
- New pairing still needs the code approved at the PC. Replacing an existing pairing always asks on the Show.
- The panel's tests don't exist; only Core is unit tested. Panel and companion UI are checked by hand.

## Review Focus

1. The PC is merely asleep for 3 minutes: the line reads "Can't find", and Keep waiting leaves the pairing intact; it returns to the Show's name once connected.
2. An offer for the companion the Show is already paired with: ignored, no question.
3. An offer arrives while the Show is mid-pairing or the offered companion isn't on mDNS yet: waits up to 30 s for it, then says it couldn't find it, without forgetting the current pairing.
4. An offer arrives before MainPage exists (activity just created by `am start`): it's kept and handled once the page is up.
5. Add a Show on a Show already paired with this PC: no offer, plain start, as today.

---

### Task 1: LinkWatch and PairOffer in Core

**Files:**
- Create: `src/EchoPanel.Core/Link/LinkWatch.cs`, `src/EchoPanel.Core/Link/PairOffer.cs`
- Test: `tests/EchoPanel.Core.Tests/PairAgainTests.cs`

**Interfaces — Produces:**
- `public sealed class LinkWatch { public static readonly TimeSpan LostAfter; void Connected(); void Disconnected(DateTimeOffset now); void Reset(); bool IsLost(DateTimeOffset now); static string Status(string panelName, string? companionName, bool lost); }` — `Disconnected` keeps the earliest time until `Connected`/`Reset`.
- `public enum PairOfferStep { Ignore, PairNow, Ask }`
- `public static class PairOffer { const string Extra = "echopanel.pair"; static bool IsCompanionId(string? id); static PairOfferStep Decide(string offeredId, string? pairedId); }` — same id → Ignore; none paired → PairNow; another → Ask.

- [ ] Tests: `Lost_only_after_two_minutes_without_the_pc` (1:59 false, 2:00 true), `Reconnecting_clears_lost`, `The_first_disconnect_counts` (second Disconnected later doesn't restart the clock), `Status_reads_cant_find_the_pc_when_lost` ("Can't find Legion" / "Can't find your PC" for null / panel name when not lost), `Offer_for_the_paired_companion_is_ignored`, `Offer_to_an_unpaired_show_pairs_now`, `Offer_from_another_companion_asks`, `Only_companion_ids_are_offers` (32 hex true; uppercase, 31 chars, "x; reboot", null false).
- [ ] Run RED (types missing), implement, GREEN; full suite green; commit.

### Task 2: AdbDevice.OfferPairingAsync

**Files:** Modify `src/EchoPanel.Core/Adb/AdbDevice.cs`; Test `tests/EchoPanel.Core.Tests/AdbTests.cs`.

**Interfaces — Produces:** `public Task OfferPairingAsync(string companionId, CancellationToken ct)` → runs `shell:am start -n {MainActivity} --es echopanel.pair {companionId}`; throws `ArgumentException` unless `PairOffer.IsCompanionId`.

- [ ] Tests: add the offer to the existing "sends only safe services" test (fake answers `Starting: Intent`, count 7); add `device.OfferPairingAsync("abc; reboot", ...)` to `Refuses_unsafe_names`.
- [ ] RED, implement, GREEN, suite, commit.

### Task 3: The Show — can't find, pair with another PC, pair offers

**Files:** Modify `src/EchoPanel.Panel/CompanionLink.cs`, `MainPage.xaml.cs`, `ConfirmSheet.cs`, `Platforms/Android/MainActivity.cs`; Create `src/EchoPanel.Panel/Platforms/Android/PairRequests.cs`; Modify `src/EchoPanel.UI/PanelName.cs`, `src/EchoPanel.UI/Views/HomeView.xaml`.

- `CompanionLink`: a `LinkWatch`; `public bool Lost`; `Disconnected(now)` when Follow starts and on each failure/not-found pass, `Connected()` in `SetConnected(true)`; raise `Changed` when `Lost` flips. `public string? PairedCompanionId`; `public FoundCompanion? Find(string id)`; `public void Forget()` (Unpair with no message, cancel nothing else).
- `PanelName`: `Status` (bound by HomeView instead of `Text`), `SetLost(string? companionName, bool lost)`, `event Action? Tapped` + `Tap()`. HomeView's status row gets a TapGestureRecognizer calling `PanelName.Instance.Tap()`.
- `ConfirmSheet`: `public void Ask(string question, string yes, string no, Action onYes)` sharing the card with `Open(TileState)`.
- `PairRequests` (static): `From(Intent?)` reads `echopanel.pair`, removes it, keeps it as `Pending` if `PairOffer.IsCompanionId`, raises `Requested`; `string? Take()`. MainActivity calls it in OnCreate/OnNewIntent next to TestSound.
- `MainPage`: on `PanelName.Tapped` when `link.Lost` → `Confirm.Ask("Can't find {pc}. If EchoPanel Companion was reinstalled, pair with it again.", "Pair with another PC", "Keep waiting", link.Forget)`. On a pair request: `Decide`; Ignore → nothing; otherwise look for the companion (`link.Find`, every second for up to 30 s); not found → the pairing screen's message "Couldn't find the PC that asked to pair."; PairNow → `link.Pair(c)`; Ask → `Confirm.Ask("Pair with {c.Name}? It replaces {old}.", "Pair", "No", () => { link.Forget(); link.Pair(c); })`.
- [ ] Build the panel (`dotnet build src/EchoPanel.Panel -c Release`), 0 errors; commit. Hand check in Task 5.

### Task 4: Add a Show offers pairing

**Files:** Modify `src/EchoPanel.Companion/ShowInstaller.cs`, `CompanionHost.cs`.

- Constructor gains `Func<string?> companionId` (`() => Server?.CompanionId`). After the home activity: not `paired` and an id → `OfferPairingAsync(id)`, else `StartActivityAsync` as today.
- Texts when it offered: Installed → "Installed. On the Show, tap Pair, then approve the code here."; Update/AlreadyHas not paired → "Updated to EchoPanel {target}. On the Show, tap Pair, then approve the code here." / "EchoPanel {installed} was already on it. On the Show, tap Pair, then approve the code here." Paired texts unchanged.
- [ ] Build the companion, 0 errors; commit.

### Task 5: Docs and hand check

**Files:** `docs/setup.md` ("If you reinstall the companion" after the pairing section), `docs/features.md`, `.claude/skills/echopanel/references/codebase.md`, `.claude/skills/echopanel/SKILL.md` troubleshooting row.

- [ ] Hand check on the emulator or debug Show build only with the user's OK; core suite green; commit.
