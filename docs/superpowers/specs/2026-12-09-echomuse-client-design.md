# EchoPanel as an EchoMuse client — design

Date: 2026-12-09. Status: draft for approval.

## Intent

The Echo Show running EchoPanel should join the house's EchoMuse controller as
one more voice satellite, behaving as much like an Echo Dot as it can, instead
of talking to the OpenClaw agent directly.

Why, in the owner's words: **everything in one place, sharing the Dots'
conversation, plus follow-up and the other things EchoMuse already does.**

- *One place*: the Show is managed in the EchoMuse dashboard and appears in
  Home Assistant as an Assist satellite like the Dots.
- *One conversation*: turns go through Home Assistant's pipeline to the same
  OpenClaw session the Dots use. (Today the Show uses its own session, because
  HA's OpenClaw integration announced replies to Show turns in the main
  session on another speaker.)
- *Follow-up*: when the agent asks something back, the Show listens again
  without a tap, as a Dot does.

EchoMuse itself points Shows this way: EchoMuse issue #36 (the Echo Show 5
port) was closed with "the home for a Show is a client on the EchoMuse SDK".
That SDK has nothing usable yet; this client is built against the written
protocol, `docs/device-controller-interface.md` and `docs/listening.md` in the
EchoMuse repository.

## Goals

1. The voice tile works like a Dot's action button: a tap when idle starts a
   conversation; a tap during one ends it (stops listening or cuts the reply).
2. Follow-up questions reopen the microphone without a tap.
3. Replies are **spoken only**. No transcript or reply text is shown.
4. The Show connects over **TLS with a token** (the dashboard's green
   "wss (TLS)"), like a finished Dot.
5. Announcements and anything else Home Assistant plays to the Show's media
   player come out of its speaker.
6. The direct OpenClaw link is removed.

## Non-goals

- A spoken wake word on the Show (tap only; listed by EchoMuse as `degraded`,
  button only). A later project.
- Showing the transcript or the reply.
- Changing the EchoMuse controller. Its rough edges with a device that has no
  root shell are accepted (see "Accepted controller behaviour").
- LED parity, BLE proxy, Sendspin, `audio_mix`, `output_chain`, stats
  reporting, hold/long-press events, mapping the Show's hardware volume or
  mute buttons.
- Packaging the client as an EchoMuse SDK library. The protocol code is kept
  self-contained so it can be lifted out later.
- Dictate changes. Dictate keeps working exactly as now (Home Assistant
  speech-to-text, then the PC types the words).

## Anti-goals (failure even if it "works")

- **The microphone sending audio outside a turn.** EchoMuse's listening rules
  apply to every client: no audio leaves except after a tap or a follow-up
  request, and it stops at end of speech. The client enforces its own limits so
  no controller fault can leave it streaming. A plain `mic_start` (without
  `lock_mic`) must never start a stream.
- **Reporting anything but the truth.** `listen_state` says what the client is
  doing. The Show must not claim the latest firmware version to dodge an OTA.
- **Touching the speaker chip's mixer.** The app never runs tinymix or changes
  mixer controls (a stuck mixer silenced the Show on 2026-12-09 until a power
  cycle; see EchoMuse PR #36's `checkers-port.md`).
- Making the Dots or the controller behave worse.

## Constraints

- Echo Show 5 (checkers), LineageOS 18.1 / Android 11, 1 GB RAM (about 270 MB
  free). The app has no root. RECORD_AUDIO is declared and already granted.
- EchoPanel is a .NET MAUI app: `EchoPanel.Core` (net10.0, platform-neutral,
  unit-tested), `EchoPanel.UI`, `EchoPanel.Panel` (Android), and the Windows
  companion. Protocol logic belongs in Core with tests; Android audio in Panel.
- The controller runs as a Home Assistant add-on. Its dashboard/API answers on
  the LAN (port 8768) and requires login; device links are on 8767 (plain) and
  8770 (TLS), advertised by mDNS as `_emcontroller._tcp` with a `tls_port` TXT.
- The companion already passes secrets to the Show over its TLS link (the Home
  Assistant token), per panel, kept with DPAPI on the PC and SecureStorage on
  the Show. The same pattern carries the EchoMuse credentials.
- No LAN addresses, hostnames or tokens in anything committed.

## Approaches considered

1. **Native C# client inside EchoPanel (chosen).** The device protocol written
   in C# in Core, beside the existing Home Assistant client, tested against a
   fake controller; the Show supplies microphone, speaker and the voice sheet.
   Trade-off: a second implementation of the protocol beside the Dots' Go
   firmware, kept faithful only by the spec and tests.
2. **Run EchoMuse's Dot firmware on the Show** (PR #36's checkers port).
   Rejected: EchoMuse declined Shows in its firmware; the firmware owns the
   speaker chip and fights Android's audio HAL over the mixer; stopping
   audioserver bootloops LineageOS; needs root; boot persistence unsolved.
3. **A separate C# SDK library.** Deferred: the SDK has no spec or test suite to
   aim at yet. Approach 1 keeps the code separable.

The owner picked 1.

## Decided

- Spoken only; no text on screen.
- Tile = Dot action button (start/end), follow-up without a tap.
- TLS with a token, credentials fetched by the companion with a one-time
  EchoMuse admin sign-in.
- Replace the direct OpenClaw link; Dictate unchanged.
- Ignore deployment and maintenance attempts from the controller (no shell).
- Do not fake the firmware version.

## The design

### What the Show tells the controller

Register on `/control` immediately after it opens:

- `device_id`: `echopanel-` + the panel's existing PanelId (32 hex). Matches the
  controller's practical rules (`[A-Za-z0-9_.-]`, at most 64, unique in its last
  12 characters). Android 11 does not let an app read the device serial. A
  reinstall that loses Preferences makes a new device; accepted.
- `version`: `echopanel-<app version>`. Honest; the dashboard will show
  "Update available" against it, accepted.
- `capabilities`: `mic`, `speaker`, `buttons`, `oww_trigger`, `oww_local_only`.
  - Not `leds`, `led_anim`, `pairing`, `wake_word_off`, `button_hold`,
    `audio_mix`, `output_chain`, `aec_hw_ref`, or the rest.
  - **The one compromise:** `oww_trigger` is announced although the Show cannot
    score a wake word. It is the only route the controller offers to the
    `degraded` (button only) state: without it, `effective_mode` turns "On this
    Echo" into `shadow`, which makes the controller expect a continuous stream
    and score it. With `oww_trigger` + `oww_local_only`, and `listen_state`
    reporting `degraded`, the controller treats the Show as button only and the
    dashboard says why. The honest long-term fix is a controller change
    (button-only without `oww_trigger`); out of scope.
- `base_os`: omitted (sending "unknown" is stored and switches off the emOS
  console-password control on a fleet without emOS; never send "emos").
- `board`: `checkers` (informational; the controller does not read it).
- No boot/eMMC health fields.

After every `ack` and on any change, send
`{"type":"listen_state","state":"degraded","reason":"no wake word on this device — button only"}`.

### Connections

- The controller's address is the one it reports for devices (`/api/system/status`
  → `link.ip` and `link.tls_port`), fetched by the companion with the
  credentials and sent with them. No mDNS on the Show (changed in the build:
  the address comes with the credentials, so discovery adds nothing; if the
  controller moves, "Join again" in the companion fetches it again).
- With credentials present, dial **wss only** (never plain, never send the token
  on plain). Without credentials, do not dial at all: the Show is not an
  EchoMuse device until the companion has set it up.
- Open `/control`, then `/data` from the same address (the controller admits
  `/data` only from the control connection's address and scheme). `/data` first
  sends `{"type":"identify","device_id":…}` within 10 s.
- Every dial carries `X-EM-Token`. TLS trusts only the controller's CA (custom
  root trust) and checks the server name `echomuse-controller`, never the IP.
- Keep a receive loop running on both sockets at all times: the controller pings
  every 20 s and drops a connection after 30 s without a pong, and .NET answers
  pings only while a receive is pending. Answer JSON `ping {id}` with
  `pong {id, mono}` (monotonic milliseconds).
- Redial with backoff on loss. Losing either connection ends any turn
  immediately (stop the microphone, flush playback).
- `shell_open` and anything else unknown is ignored.

### A conversation

1. **Tap** (tile, or anywhere on the open voice sheet): send
   `{"type":"button","clickType":138,"down":false}`. The controller decides
   whether that starts a turn or cancels one; the Show does not.
2. **`mic_start` with `lock_mic:true`** (from a tap or a follow-up): open the
   microphone and stream to `/data` as `[0x01][seq u16 BE][PCM]`, PCM mono
   S16_LE 16 kHz in 1280-sample (80 ms) frames. Frames shorter than 640 samples
   never open the controller's speech gate.
   - Apply `micGainDb` from the config push as a software gain with clipping
     (speech arrives at about −55 dBFS on this microphone).
   - Device-side limits, enforced by the Show itself: no speech within 5 s →
     send the no-speech sentinel (a mic frame whose payload is one byte, `[0x01][seq u16 BE][0x05]`) and stop; speech then
     silence → send `[0x01][seq u16 BE][0x04]` and stop; a hard cap (30 s) → stop.
     End of speech is primarily the controller's and HA's call; these limits
     exist so a lost message cannot leave the microphone open.
3. **`mic_stop`**: stop sending at once. The sheet shows "Thinking…".
4. **Reply**: `0x02` frames (mono S16_LE 48 kHz, 4096 bytes each, paced up to
   4 s ahead) play through an AudioTrack with at least 5.5 s of buffer; `0x03`
   ends it. When the buffer has drained after `0x03`, send
   `{"type":"playback_stats","periods":N,"underruns":M}`. Without it the
   controller holds the turn for about twice the audio length plus 12 s.
   - `speaker_flush`: drop buffered audio and discard `0x02` until the next
     `0x03` (still report `playback_stats` for it).
5. **Next**: the controller either sends `mic_start` with `lock_mic:true` again
   (follow-up; back to step 2) or `mic_stop` then a plain `mic_start` (the
   conversation is over; a plain `mic_start` means "listen locally", which for
   this device means do nothing).

Plain `mic_start` at any time (after connect, after a turn) never opens the
microphone.

### Other controller messages

- `volume_set {level}` (0–127, 0.5 dB per step, 127 = unity): the gain of
  EchoPanel's own playback. The Show's Android volume is not touched. No
  `volume_state` is sent (nothing on the Show changes this level).
- `config`: read `micGainDb`; ignore everything else.
- `leds`, `led_anim`, `duck`, `beam_lock`, `play_cue`, `wifi_*`,
  `shell_open/close`, and unknown types: ignored. (The controller sends LED
  frames regardless of capability, about 12 a second during a turn; they are
  read and dropped.)
- Audio that arrives outside a conversation (announcements, media from HA's
  media player): played the same way, `playback_stats` reported, no sheet.

### What the screen shows

The existing voice sheet, without words:

- Opens on `mic_start` with `lock_mic:true`, whether from a tap or a follow-up.
- "Listening…" with the moving level while the microphone streams;
  "Thinking…" after `mic_stop`; "Speaking…" while reply audio plays.
- Closes when the conversation ends (the plain `mic_start`), or if the link
  drops. A tap anywhere on it is the button.
- Problems in words, as now: not set up for EchoMuse, controller not reachable,
  not approved yet, microphone not allowed.

### Setting it up (credentials)

**Changed in the build.** The plan was an EchoMuse admin login typed into the
companion. The controller here runs as a Home Assistant add-on, which answers
only through Home Assistant's ingress (`INGRESS_ONLY`: a direct request from the
LAN gets "Home Assistant Ingress is required"), and under the add-on local
EchoMuse accounts are unreachable. So the companion goes through Home Assistant
as its own, already signed-in Home Assistant user, and needs no EchoMuse
password at all (`EchoMuseProvisioning`):

1. Over Home Assistant's websocket (`supervisor/api`, admin only): list the
   add-ons and pick the running EchoMuse one (GA before Early Access), read its
   `ingress_url`, and open an ingress session. Home Assistant attaches the
   user's id to the session (checked in its source,
   `components/hassio/websocket_api.py`), and Supervisor forwards that user to
   the add-on.
2. Through ingress (`<ha>/api/hassio_ingress/<token>/…`, cookie
   `ingress_session`): `POST /api/auth/ingress` → session token and role;
   refuse unless the role is admin.
3. `GET /api/system/status` for the device link's address and TLS port; refuse
   if TLS isn't running (the Show only dials wss).
4. `POST /api/provision/tls_credentials {device_id}` → CA and token (the
   controller mints the token and adds the Show as pending if it is new).
5. `POST /api/auth/logout`.

This runs for every Show paired over the secure link while the Assistant tile
is switched on, whenever Home Assistant connects or a Show pairs. The companion
keeps each Show's credentials (`echomuse.json`, token under DPAPI) and sends a
Show only its own, over the secure link, as a per-panel `echomuse` event after
the Home Assistant access. The Show keeps them in SecureStorage, and forgets
them when sent null (tile switched off) or unpaired. "Join again" forgets and
fetches them all again, for a Show removed in EchoMuse or a moved controller.

The owner then approves the Show in the EchoMuse dashboard (it appears as
pending), sets its listening to "On this Echo" if the fleet is set to "On the
controller", and adds the new ESPHome device in Home Assistant ("<label> Voice
Assistant"). Until HA is connected to it the controller stands a press down and
the Show hears nothing back. Its **Assistant** select must be **Preferred**:
found on the first run, where turns came back "Sorry, I couldn't understand
that" until it was (2026-12-09). Its "Set up voice assistant" wizard asks for
the wake word, which a button-only Show cannot give.

The voice tile is switched on in the companion's Actions → Voice as now.

### What is removed

- Core: `OpenClaw/` (client, identity, protocol), the BouncyCastle dependency,
  `HaSpeech`'s text-to-speech half if nothing else uses it.
- Companion: `OpenClawLink`, the gateway address/token fields, the OpenClaw
  link event (replaced by the per-panel `echomuse` event).
- Panel: `VoiceAssistant`'s OpenClaw path and its SecureStorage keys (identity,
  device token).
- The voice part keeps its stored id (`voice.openclaw`) and its saved enum name
  (`"openClaw"`, in catalogs and layouts) so placed tiles survive; it is now
  `VoicePart.Assistant`, labelled "Assistant".
- The owner removes the Show's device from the OpenClaw gateway (`openclaw devices`).

### Accepted controller behaviour

With no root shell the controller, unchanged, will:

- try maintenance on connect (start script, controller address, debloat): about
  45 s of failed attempts in its log, at most every 15 minutes, never blocking
  voice;
- include the Show in "Deploy to all": the Show's row shows an update failure
  and the rest of the fleet's update waits about 15 s;
- offer Pair, Debloat and Terminal for the Show, which do nothing useful;
- show "Update available" against the Show's version.

## Left to the builder

- Class structure in Core and Panel, state machine shape, threading, and how
  the fake controller for tests is built.
- AudioRecord/AudioTrack buffer sizes beyond the minimums above; resampling if
  the hardware won't give 16 kHz/48 kHz directly.
- Backoff timings, exact wording of on-screen states and errors.
- The companion screen layout for the EchoMuse settings.
- Whether `micGainDb`'s default suits the Show (measure; the checkers port
  found 12 dB right on the raw path, and Android's path may differ).
