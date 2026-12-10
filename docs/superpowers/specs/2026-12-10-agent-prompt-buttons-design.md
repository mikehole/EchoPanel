# Prompt buttons for the OpenClaw agent — design

Date: 2026-12-10. Status: draft for approval. Size: small project (short design).

## Intent

A tile on the Show that carries a stored prompt. One tap (after a confirm)
sends it to the house's OpenClaw agent; the agent carries it out, and when it
is done its answer appears on the Show that sent it, as a written
notification.

In the owner's words: "I am just after the action." The prompt is written
once, in the companion, when the action is made. Everything between the Show
and the agent goes through Home Assistant.

## Goals

1. In the companion, a new action holds a name, an icon and a **prompt**
   (free text). Test prompt: "Tell me a joke".
2. Tapping it on the Show asks first ("Send *Tell me a joke*?"), as Dictate
   does. Nothing is sent without a yes.
3. The answer lands **on the Show that sent it**, as a notification that
   stays until dismissed.
4. The tile shows where the job is: sending, working, done, or no answer yet.
5. A job can take as long as it takes. An answer that arrives after the tile
   has given up waiting is still shown.

## Non-goals

- Extra words at tap time (no dictation into the prompt). The prompt is fixed.
- Speaking the answer. It is written only.
- Notifying a phone or any device other than the Show that sent it.
- Showing the agent's conversation or its working.

## Anti-goals

- Sending a prompt without the confirm.
- An answer appearing on the wrong Show, or under the wrong tile.
- The Dots changing behaviour because of this.

## Approaches considered

The obstacle: Home Assistant's OpenClaw integration (ddrayne/openclaw-
homeassistant 1.10.1) hands a slow turn to the background after a 10 s grace
period, answers the caller "On it — I'll let you know when it's done", and
delivers the real answer only by announcing it on a voice satellite. A turn
from a script or service call has no satellite, so the late answer is
dropped (`_background_report` logs a warning and returns). A script that
waits for `conversation.process`'s response therefore loses every job slower
than 10 s.

1. **A second OpenClaw integration entry for buttons**, background off,
   timeout 600 s; the script waits for the answer and forwards it. Dots
   untouched, but a hard 10-minute limit and a second entry to keep.
2. **Background off on the existing entry.** One entry, but the Dots change:
   a slow spoken request sits silent instead of saying "On it".
3. **Keep background on and send late answers to the Show's satellite.**
   Spoken only, nothing to read, and the caller never sees the answer.
4. **The agent replies through Home Assistant itself** — chosen. The prompt
   tells the agent how to report back; nobody waits on the call. No time
   limit, nothing new in the integration, Dots untouched. The trade: it
   relies on the agent following the instruction, so the tile has a
   "no answer yet" state. The agent already controls Home Assistant.

## Design

**Sending (Show → agent).** On yes, the Show calls `conversation.process`
over its existing Home Assistant connection with `agent_id` set to the OpenClaw
conversation entity and `text` = the stored prompt followed by a fixed reply
instruction. It does not use the response. The instruction names the reply
script and carries this Show's panel id and the tile's id, along the lines of:

> When you have finished, send your result to the panel by calling the Home
> Assistant script `script.echopanel_reply` with `panel` = "<panel id>",
> `tile` = "<tile id>" and `message` = your result, written to be read on a
> small screen.

The instruction is added by the Show, not typed by the owner, and is not
shown in the companion.

**Replying (agent → Show).** One Home Assistant script, `echopanel_reply`,
with fields `panel`, `tile`, `message`. It fires the event `echopanel_reply`
with those three. The Show subscribes to that event on its existing
connection (its token belongs to the companion's admin user, so a custom
event type may be subscribed) and keeps only events whose `panel` is its own.

**The script comes from the companion.** When the first prompt action is
saved, the companion creates the script in Home Assistant if it is missing,
over its own admin connection, so the owner never edits YAML.

**On the Show.**
- Tile states: *Ready* → (confirm) → *Sending* → *Working* → *Done* when the
  reply event for that tile arrives. *Couldn't send* if the call fails. After
  **5 minutes** with no reply: *No answer yet*, which still turns into *Done*
  if the answer comes later.
- The answer opens as a notification card over the panel: the tile's name,
  the message, the time. It stays until dismissed; several stack. Tapping a
  *Done* tile shows its last answer again, then the tile goes back to
  *Ready*.

## Building and testing

Developed and checked on the `EchoShow5` emulator (`./emulator.ps1`) paired
with the debug companion (`dotnet run --project src/EchoPanel.Companion`,
`%LOCALAPPDATA%\EchoPanel.Debug`, port 8791), not on the Show. The debug
companion has its own Home Assistant sign-in, so it creates the reply script
itself; the installed companion would create the same script, so whichever
runs first wins and the other finds it present. The emulator's panel id
differs from the Show's, so a reply meant for one never shows on the other.
A tap on the emulator still reaches the real agent, which controls the real
house: test taps only with the owner's say-so (skill rule 4), and only with
harmless prompts such as "Tell me a joke".

## Left to the builder

- Where the action sits in the companion's Actions page, and the tile's
  look in each state.
- Finding the OpenClaw conversation entity (by integration, not a fixed id).
- Exact wording of the reply instruction, tuned with real runs.
- How the companion creates the script (Home Assistant's script config API),
  and what it shows if it cannot.

## Known limits

- An answer sent while the Show is disconnected from Home Assistant (app
  restarting, Wi-Fi drop) is lost: events are not stored. Acceptable for now;
  a stored copy (for example a persistent notification the Show reads on
  connect) is a later change if it matters.
- Prompts go to the agent's main session, the same one voice uses, so they
  appear in that conversation's history.
- When a job outlasts the 10 s grace, the integration still tries to announce
  the agent's final spoken reply on its configured report satellite, if one
  is set. None is set today; if one is set later, a short "done" may be
  spoken there too.
