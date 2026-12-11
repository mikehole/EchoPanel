# A spoken wake word on the Show (draft, for discussion)

Status: draft written overnight, 2026-12-11, from the EchoMuse source (github.com/wilbowes/EchoMuse,
origin/main at 44b95d6, 2026-12-10) and a read-only look at the Show. Mike chose **Option A** the same
morning; it is built (below). The other questions at the end are still open.

## What was built (Option A)

- `Config.OwwOnDevice` is read from every config push. Anything but "on" means the controller listens
  (as the controller's own `normalise_mode` reads it). The Show reports `listen_state: stream` then,
  `degraded` otherwise, after the ack and on every change.
- An unlocked `mic_start` streams every 80 ms frame from seq 0 until `mic_stop`, with the controller's
  `micGainDb` applied, and no limits or sentinels: the controller ends wake turns. A repeated one while
  streaming changes nothing (the controller sends one "defensively" after every turn). A locked
  `mic_start` while streaming takes the microphone for a bounded turn, as before.
- **How the Show knows a wake turn started and ended:** not from `beam_lock` (the controller sends it
  in button turns too, and whenever it hears speech), but from the light ring. A Show announces no
  `led_anim`, so the controller sends it plain `leds` frames for every turn: the listening ring
  (`listening: true`) at the start, the thinking spinner through thinking and the reply, and all off at
  the end (`em_turn.run_voice_locked`, `em_leds`). While the controller listens, the Show maps those to
  Listening, Thinking and the end of the conversation. That covers wake turns, follow-up questions
  (which on a streaming Echo are a plain `mic_start` and the listening ring, not a bounded turn) and
  barge-in. A button-only Show ignores the ring, as before.
- The voice sheet closes 0.7 s after a turn ends rather than at once, so a follow-up (ring off, then
  listening straight away) doesn't blink.
- `SatelliteAudio` now gives each recording its own stop signal and lets the last one release the
  microphone before the next opens: the stream hands over to a turn and back.

Not done: a chime on the wake (the controller only asks a device that announces `wake_cue`), a mute,
and an indicator on the Show that it's streaming. Things to check on a real Show: microphone level,
false wakes, and whether Dictate still hears anything while the stream holds the microphone (Android
may give a second recorder silence).

## Where we are

The Show is a button-only EchoMuse satellite (`2026-12-09-echomuse-client-design.md`): it announces
`mic`, `speaker`, `buttons`, `oww_trigger`, `oww_local_only`, reports `listen_state: degraded`, and
opens the microphone only for a bounded turn after a tap. The dashboard shows it as "button only".

## What the Show can and can't do

Read from the Show (192.168.1.111), not changed:

- **CPU:** MT8163, four Cortex-A53 at 1.3 GHz, 32-bit userspace. Idle it runs on one core (the others
  are hot-plugged off). About 1 GB of RAM, around 60 MB free with the panel running.
- **Microphones:** two (Amazon's own `AFE.cfg` says "Num Mics: 2"). Android offers them mono or stereo
  at 16 kHz. The panel already knows they give speech about 25 dB quieter than a recogniser wants.
- **No echo cancelling:** the AOSP software AEC/NS block in `audio_effects.xml` is commented out, and
  Amazon's front end (beamformer + AEC, configured in `/vendor/etc/audio-algorithms`) needs a library
  that isn't on LineageOS. So the Show hears its own replies at full strength.
- **No wake-word hardware:** no sound-trigger HAL, so Android's own hotword route is out.

## Two ways EchoMuse already does wake words

EchoMuse has both, chosen per device in the dashboard (Config → Wake word → "Wake word detection"):

| | **"On the controller"** (`owwOnDevice: off`) | **"On this Echo"** (`owwOnDevice: on`) |
|---|---|---|
| Who listens for the word | the controller, with openWakeWord | the device, with the same openWakeWord models |
| Audio leaving the Show | **all the time**, ~32 KB/s on the LAN | only after the word, for one turn |
| Work on the Show | almost none: stream the mic | run three ONNX models continuously |
| Work on the controller | ~13% of an HA box's CPU per streaming device (journal: 25.9% for two) | none until a wake |
| Dashboard says | "Now: streaming continuously to the controller" | "Now: listening privately…" |
| Size of the panel change | small | large |

Words available either way: `hey_jarvis` (default), `alexa`, `hey_mycroft`, `hey_rhasspy`, or any
custom openWakeWord model (EchoMuse's `oww_forge` makes them; upload in the dashboard).

## Option A: "On the controller"

The panel streams its microphone all the time, and the controller listens for the word. On a wake the
controller just starts sending the frames that are already arriving into the turn: there's no "wake"
message and no round trip, so it's as quick as a Dot.

What the panel would do (all in `Satellite` and the mic path; no new capability):

1. Read `owwOnDevice` from the `config` push (at connect and live). When it's `off`, report
   `listen_state: stream`; when it goes back to `on`, report `degraded` again as now.
2. On a `mic_start` **without** `lock_mic` (today ignored as "listen locally"), start streaming:
   `[0x01][seq u16 BE][2560 bytes]`, one 80 ms frame per seq step, silence included, no speech
   detection, seq from 0 per stream. The controller's timing assumes exactly 80 ms per seq.
3. Keep streaming until `mic_stop`; start again on the next unlocked `mic_start` (the controller sends
   one after every turn). A tap still works: the controller stops the stream, runs a locked turn, and
   restarts it.
4. Treat `beam_lock` as "the word was heard": open the voice sheet in Listening, so the Show reacts like
   it does for a tap. Play a short local chime (the Show has no LEDs; `wake_cue` exists if we'd rather
   the controller ask for it).
5. Turn barge-in off for the Show (a per-device setting; the controller defaults it on). Barge-in keeps
   the mic open during the reply and assumes the device cancels its own echo, which the Show can't.
6. Send `mute_state` if we add a mute, so the controller's "dead stream" watchdog doesn't keep
   restarting a stream that's muted on purpose.

Things to find out on the real Show, not on paper:

- **Microphone level.** EchoMuse wants the stream raw (no gain control), but the Show's mics are about
  25 dB quiet. We may need the fixed gain the controller already sends (`config.micGainDb`) applied to
  the stream as well as to turns, or the word won't cross the threshold from across the room.
- **Stereo.** Two mics could be mixed (or the better one picked) for a little more level.
- **False wakes** from TV or the PC's speakers. The controller has a sensitivity slider, a 1.28 s
  warm-up after every reset and a near-miss counter in the dashboard (which only works in this mode),
  so this mode is also the best way to tune it.

Costs: the room is streamed to the controller on the LAN all the time. EchoMuse doesn't store it
(unless "Save wake-word samples" is switched on), and the dashboard says it's streaming, but it's the
mode the EchoMuse project itself treats as the less private one.

## Option B: "On this Echo"

The Show runs openWakeWord itself and sends nothing until it hears the word, exactly as the Dots do.

- **Runtime:** the Dots use `libonnxruntime.so` from Microsoft's onnxruntime-android 1.19.2 AAR
  (armeabi-v7a), one thread with XNNPACK, at about 36% of one Echo core. A MAUI app can use the same
  AAR through its Java API (or its .NET package), so the Show's 32-bit userspace is fine.
- **Models:** `melspectrogram.onnx`, `embedding_model.onnx` and the word's classifier, the same files
  the controller uses. The Dots get them over a root shell, which the Show doesn't offer. The
  controller also serves them on `/api/provision/oww_assets` (dashboard authentication), so the
  companion could fetch them through Home Assistant the way it fetches the Show's credentials, and send
  them on.
- **Pipeline:** has to match openWakeWord exactly (80 ms chunks, the mel transform, 16 embeddings
  before the first score, a 1.5 s refractory, a stricter bar while the speaker plays). The Dots' Go code
  (`device/internal/wakeword/`) is a precise reference.
- **Protocol:** a private-listening session: announce the session capability, send `oww_wake` with the
  score, stream the turn as `[0x07][session u32][seq u16][PCM]` from a 2 s ring buffer, and honour
  `listen_ack`/`listen_close`/`listen_end` and their timeouts. The Dots' per-wake end finder (#1173)
  is optional.
- **Load on the Show:** a third of a core all the time, on a box that already sits at a load average
  around 3.5, and tens of MB more memory (the runtime plus three models) where there's ~60 MB free. It
  probably fits; it needs measuring.

## Recommendation

Do **A first**, then decide on **B**.

- A is a small, contained change to code we already have, and it answers the questions that decide
  whether a wake word is any good on this hardware at all: is the Show's microphone loud enough, how
  often does it wake by mistake, and how badly does it hear itself. The controller's near-miss counter
  and sample capture only work in A, so it's also how to pick a word and a sensitivity.
- Everything A needs (continuous capture, gain, the Listening sheet on a wake, no barge-in) is reused
  by B, so none of it is thrown away.
- If streaming the room all the time is acceptable to you, A may simply be the answer. If it isn't, B
  is the private version, built once A has shown the Show can hear the word.

## Questions for Mike

1. Is the Show streaming the room to your own controller all the time acceptable, at least while we
   try it? (If not, it's straight to B, which is several times the work.)
2. Which word? `hey_jarvis` is the controller's default; `alexa` is available and would make the Show
   feel like an Echo again; a custom word means a model from `oww_forge`.
3. What should the Show do when it hears the word: open the voice sheet as for a tap (proposed), and
   chime or not?
4. Should the Show get a way to stop listening: a mute tile, and/or its hardware mute button (which
   EchoPanel doesn't use yet)?
5. Which controller version is on 192.168.1.108? This is written against EchoMuse main of 2026-12-10;
   the wake-word modes are old, but it's worth checking before building.
