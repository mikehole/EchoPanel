# The companion installs EchoPanel on a Show

## Why

Mike installed the release companion on a clean PC and expected it to find the Show and put EchoPanel
on it. Instead the setup guide (stage 5) sends a new user to a terminal: `adb connect`, `adb install`,
`am start`, `set-home-activity`. Mike doesn't want that to be the install experience. The companion
should do it.

## What exists today

- The companion has its own adb client in managed code (`EchoPanel.Core.Adb`: `AdbConnection`,
  `AdbDevice`, `AdbKey`; the PC's key in `AdbKeyStore`). It needs no platform tools.
- `ShowUpdater` already does everything an install needs, for **paired** Shows: connects to the
  address the Show links from on its adb port (default 5555), waits for the Show to allow the PC
  ("Accept on the Show: tick Always allow, then Allow"), reads `ro.product.cpu.abi` and the installed
  build, downloads the right APK with `CompanionUpdates.DownloadShowApkAsync` (checked against
  `SHA256SUMS.txt`), installs, keeps EchoPanel the home screen and starts it.
- What's missing is a way to reach a Show that **isn't paired**: before EchoPanel is on it, the
  companion has no address for it.
- LineageOS's adbd on port 5555 doesn't announce itself over mDNS (checked on the real Show with
  `adb mdns services`: nothing), so the companion can't listen for it by name.
- `AdbConnection.ConnectAsync` already signs the device's token first and offers its public key
  (which is what makes the Show show **Allow**) only when the signature is refused.

## Goals

1. Panels → **Add a Show** finds Shows on the network and installs EchoPanel on the one the user
   picks, with no terminal.
2. A search never makes any device show the **Allow** prompt. Only the device the user picks does.
3. Typing an address (and port) works for a Show the search misses.
4. After the install, EchoPanel is the Show's home screen and open on **Pair with your PC**;
   pairing carries on exactly as today.
5. The setup guide's stage 5, the README and the website describe this, with the manual adb commands
   kept as a fallback.

## Non-goals

- Stages 1–4 (unlock, LineageOS, turning on adb over Wi-Fi with the USB cable). A new Show still needs
  those once, with platform tools.
- Pairing without the code check: the code is still approved in the companion.
- IPv6, other subnets than the PC's own, Shows reached through a router between networks (typing the
  address covers those).

## Anti-goals (a failure even if it works)

- Any device other than the one the user picked shows **Allow** because of a search.
- EchoPanel installed on something that isn't a Show without the user being told first.
- A Show's existing EchoPanel data (pairing, settings) lost without the user explicitly agreeing.

## Approaches considered

1. **Sweep the PC's subnet on port 5555, then probe each answer quietly** (chosen by Mike). A quiet
   probe runs adb's handshake up to the signature and stops before offering the public key, so no
   prompt appears. A device that already allows this PC answers with its connect banner, which names
   it; any other is listed by address.
2. Sweep and list bare addresses. Simpler, but every entry is an address, even a Show this PC knows.
3. Only the addresses Windows has recently seen (its neighbour table). Fastest, but an idle Show is
   often missing, so the search fails unpredictably.

mDNS was ruled out above.

## Design

### Finding Shows (Core, testable)

- **Addresses to sweep**: for each network adapter that is up, has an IPv4 address and has a default
  gateway (this leaves out Docker, WSL and Hyper-V switches, which have none), the hosts of its
  subnet, minus the PC's own address. A subnet bigger than /24 is cut to the /24 around the PC's
  address. *(My call: keeps a search to ~254 connects; a Show on a /16 elsewhere is typed.)*
- **Sweep**: TCP connect to port 5555 on every address, at most 64 at once, each given 800 ms.
  *(My call.)* An address that accepts goes on to the probe.
- **Quiet probe** (a new `AdbConnection.ProbeAsync`, or equivalent): send CNXN; on AUTH token, sign it
  with the PC's key and send that once. Then:
  - CNXN back → **allowed**; keep the banner's properties (`ro.product.device`, `ro.product.model`).
  - another AUTH token → **not yet allowed**. Close. The public key is never sent.
  - anything else, or nothing within 2 s → not adb; leave it out.
- **Labels**:
  - allowed, `ro.product.device` is `checkers` → *Echo Show 5* plus the address;
  - allowed, an x86_64 emulator → *Android emulator*;
  - allowed, anything else → its model plus *not an Echo Show 5*;
  - not yet allowed → *Android device* plus the address, *asks to allow this PC when chosen*.
  - A Show already paired from that address says *Paired already*; it can still be chosen
    (reinstall or update).
- Results appear as they're found; the search ends when the sweep does (a few seconds).

### Installing on the chosen Show (Companion)

The install reuses `ShowUpdater`'s steps and its one-Show-at-a-time lock, addressed by an address and
port instead of a paired Show.

1. **Connect** with the full handshake. The status line says *Accept on the Show: tick Always allow,
   then Allow*, as an update does. Timeouts and refusals report the way updates do.
2. **Check what it is**: `ro.product.device` and `ro.product.cpu.abi`. Neither `checkers` nor an x86_64
   emulator → ask first: *"This doesn't look like an Echo Show 5 (it says <device>). Install
   anyway?"*
3. **Which build**: the companion's own version when it was released (`OwnReleaseExists`), so Show and
   companion match; otherwise the newest release (a locally built companion); otherwise stop with
   *No release of EchoPanel to install from*.
4. **What's there already** (a small, testable decision in Core). The signer is checked **before**
   the build number: a development build gets its build number from the commit count, just as a
   release does, so a development build made after the latest release counts as newer and would
   otherwise hide its different signer. The companion compares the signing certificate of the
   installed package (read over adb, e.g. from `dumpsys package`) with the release APK's.
   *(My call.)*
   - nothing → install;
   - signed elsewhere, whatever its build → say so, and offer **Replace it**, which confirms first:
     *"EchoPanel on this Show came from another build. Replacing it removes it and its pairing and
     settings, then installs the release. Replace it?"* Only then uninstall and install. *(My call:
     Mike's own Shows had development builds; without this, they'd need adb by hand.)*
   - same signer, an older build → install over it, keeping its data;
   - same signer, the same or newer build → don't install; go straight to step 5 (home screen and
     start). No forced reinstall of the same build. *(My call.)*
5. **Finish**: on a Show (or the emulator), make EchoPanel the home screen (`set-home-activity`), start
   it, and say *Installed. On the Show, choose this PC to pair.* The pairing request then arrives in
   Panels as today. On a device the user chose with **Install anyway**, EchoPanel is installed and
   started as an ordinary app and **not** made its home screen; the *Install anyway?* question says
   so. *(My call: taking over a phone's or TV's home screen is far more than they agreed to.)*
6. **After Replace on a Show already paired with this PC**: the Show forgets its panel id with the
   app, so it pairs again as a new Show. The old entry stays in Panels as *Not connected* for the user
   to **Forget** (that removes its Home Assistant token, as forgetting does today), and the success
   message says so. The companion doesn't forget it on its own or carry its settings over.
   *(My call: forgetting deletes a token and settings, which the user should choose; carrying them
   over needs the pairing to be matched to the old Show, which isn't worth it for a rare case.)*
7. A typed port other than 5555 is remembered for that address, so the Show's adb port is right
   when it pairs and its first update runs. *(My call.)*

### Telling the person about Rooted debugging

Stage 4 has the user turn on **Rooted debugging** so `adb root` can set the adb port. Nothing after
that needs root: installing, `set-home-activity` and `am start` all run as adb's shell user. Left on,
anyone who gets an adb session on the Show gets root, on a device that holds a Home Assistant token.
Mike's decision: this is something to tell the person, not something the companion enforces.

- When an install or update finishes, the message ends with: *"If you turned on Rooted debugging
  during setup, turn it off now: Settings → System → Advanced → Developer options. EchoPanel doesn't
  need it."* Shown once per Show (remembered by the companion), not on every update.
- `docs/setup.md` stage 4, *adb over Wi-Fi*: a step after the restart to turn Rooted debugging off,
  and the existing note on adb over Wi-Fi gains a line that the connection isn't encrypted, that
  allowed keys don't expire (Developer options → **Revoke USB debugging authorizations** clears
  them), and that the Show shouldn't sit on a guest or shared network.
- Moving updates off adb (device owner, updates over the companion's TLS link, adb turned off after
  setup) was considered and set aside for now.

### Where it appears

```
Panels                         | Add a Show
 ┌──────────────────┐          |  Searching your network…
 │ Kitchen Show     │          |   Echo Show 5        192.168.1.111   [Install]
 └──────────────────┘          |   Android device     192.168.1.40    [Install]
 [ Add a Show ]                |     asks to allow this PC when chosen
                               |  Not listed?  [192.168.1.__] : [5555]  [Install]
                               |  [Search again]
                               |  <status of the install in progress>
```

- **Add a Show** sits under the Shows list and replaces the pair hint's role; it opens this view in
  the right-hand column and starts a search.
- With no Shows paired, **Home** points there (*No Shows yet: Panels → Add a Show*), and Panels opens
  on **Add a Show**. *(My call.)*
- The view explains in one line what it needs: *the Show running LineageOS with adb over Wi-Fi turned
  on (setup guide, stage 4).*

### Docs

- `docs/setup.md` stage 5: install the companion, then **Panels → Add a Show** (with the Allow
  prompt), then pairing. The manual adb commands move to a short *Without the companion* note.
- `README.md` quick start and the website (`site/src/pages/index.astro`, *What you need* and step 3)
  say the companion installs the Show app; platform tools are still needed for stage 4.
- `.claude/skills/echopanel` and `references/codebase.md` gain the new files.

## Testing

- Core unit tests: sweep addresses for a few adapter shapes (a /24, a /16 cut to /24, no gateway left
  out, own address skipped); the quiet probe against a fake adb stream (allowed → banner; not allowed
  → **no public key sent**; garbage or silence → not adb); labels from banners; the install decision.
- The typed-address path end to end against the emulator (`127.0.0.1:5555`, adb from the companion).
- On the real Show only after asking: Mike's walkthrough of the release.

## Left to the builder

File and type names, how the probe shares code with `ConnectAsync`, the view's exact layout within
the existing Panels styles, and the wording of messages beyond those quoted here.
