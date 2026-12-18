# Muting the Show's Assistant: design

Approved by the user on 2026-12-18. A small change; short design.

## Intent

Stop the Show listening for the Assistant whenever the person wants, the way the mute on a Dot does.
With the wake word set to "On the controller", the Show sends the room's sound to EchoMuse all the
time; today only the EchoMuse dashboard can stop that.

## Goals

- One tap on the home page mutes; another unmutes.
- While muted the Show's microphone is never opened for the Assistant: no wake stream, no turn.
  Muting during an answer ends it and silences the reply.
- EchoMuse and Home Assistant know: the Show reports `mute_state` as a Dot does, so the controller
  stops expecting a stream, cancels a turn, and Home Assistant's "mic muted" for the Show turns on.
- It is kept across restarts of the panel.

## Non-goals

- Dictate. It listens only when tapped and sends speech to the PC, not to EchoMuse (my call, stated
  to the user; they can overrule it).
- The Show's own mute button. Android doesn't see it (`getevent -lp`: gpio-keys has only volume up
  and down), so it can't be used.
- Muting from Home Assistant or EchoMuse. Mute is the device's, as on a Dot.

## Approaches

1. **A button on the home page's top strip** (picked by the user): always to hand, no space taken
   from the tiles.
2. A tile placed on a page: the user didn't want to spend a tile on it.
3. Switching the wake word to "On this Echo" from the Show: needs the dashboard's admin, and doesn't
   stop a tile press or a follow-up question.

## Design

- **Top strip**: after the status ("Echo Show"), a microphone glyph. Listening: `microphone`, muted
  colour. Muted: `microphone-off` in coral and the word "Muted". Shown only once the Show is an
  EchoMuse device (has its credentials). Tapping it toggles.
- **Satellite** (core, tested): `Muted` and `SetMuted(bool)`, as the Dot's server does
  (`device/cmd/server.go` in EchoMuse):
  - muting closes the microphone, ends any conversation (state Idle), drops queued reply audio, and
    sends `{"type":"mute_state","muted":true}` once admitted;
  - unmuting sends `muted:false` and, if the controller listens for the wake word, opens the stream
    again itself;
  - every `mic_start` is refused while muted;
  - on admission (`ack`) the Show reports its mute state, as a Dot does on every connect.
- **EchoMuseClient**: keeps the mute in Preferences, applies it to each new satellite before it
  connects, and raises a change for the button.
- **Assistant tile while muted**: the sheet says "The microphone is muted. Tap the microphone at the
  top of the home page to unmute." and nothing is sent to EchoMuse.

## Left to the builder

The exact spacing and size of the glyph, the preference key's name, and how the UI model reaches the
home view (a singleton like `PanelName`).
