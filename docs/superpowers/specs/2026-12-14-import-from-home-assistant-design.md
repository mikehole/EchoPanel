# Import from Home Assistant: design

**Status:** awaiting Mike's approval. **Date:** 2026-12-14.

## Why

A new companion now starts with an empty catalog: the sample layout's made-up tiles used to become
widgets and actions tied to nothing, which had to be deleted one by one. The catalog still has to be
filled, and today that means adding each widget or action by hand on **Actions and widgets**, then
searching for its entity. Mike wants the companion to read his Home Assistant entities, show only the
kinds worth having on a Show, let him tick the ones he wants, and make the widgets and actions for him.

## Goals

- One screen, opened from **Actions and widgets**, that lists Home Assistant entities of chosen kinds,
  narrowed by kind, room and search, with a tick per entity and one **Import** button.
- Each ticked entity becomes one widget or one action, named, iconed and wired from what Home Assistant
  says, so most need no editing.
- Running it again offers only what isn't in the catalog yet.
- A new install finds it: on **Actions and widgets**, while the catalog has no widgets or actions and
  Home Assistant is connected, one line points to it.

## Non-goals

- Putting tiles on the layout. The import fills the catalog only; tiles are still placed under
  **Layout**. (A later "add to a new page" step may come; nothing here should rule it out.)
- Keeping imported items in step with Home Assistant afterwards (renames, deleted entities).
- Importing without being asked, for example on first connecting to Home Assistant.
- Kinds of entity beyond the table below.

## Anti-goals (a failure even if it works)

- **Clutter again.** Nothing is imported that wasn't ticked, nothing is pre-ticked that most people
  wouldn't want, and Home Assistant's own housekeeping entities never appear (see *Which entities*).
- **Duplicates.** An entity the catalog already has can't be imported a second time.
- **A stalled screen** on a big install: Home Assistant installs with a few thousand entities must
  open, filter and search without hanging.

## Approaches considered

- **A. One screen opened from Actions and widgets** (chosen). Kinds, room and search filter one ticked
  list; Import adds the ticked ones. Everything is visible at once, and running it again is just
  opening it again.
- **B. A step-by-step wizard** (kinds, then entities, then review). Friendlier to a first-timer, but
  three screens for what A shows on one, and changing the kinds means going back.
- **C. Import everything of the chosen kinds on first connecting.** Fastest, but it recreates the
  long list to delete from, which is the problem this replaces.

Mike chose A.

## What each kind becomes

| Kind (domain) | Becomes | Tap / service | Ticked by default |
|---|---|---|---|
| `light` | widget | Toggle | yes |
| `switch` | widget | Toggle | yes |
| `fan` | widget | Toggle | yes |
| `cover` | widget | Toggle | yes |
| `input_boolean` | widget | Toggle | no |
| `lock` | widget | Nothing (shows locked / unlocked) | no |
| `sensor` | widget | Nothing (shows its reading) | no |
| `binary_sensor` | widget | Nothing (shows its state) | no |
| `scene` | action | `scene.turn_on` | yes |
| `script` | action | `script.turn_on` | yes |
| `button` | action | `button.press` | no |

"Ticked by default" is the kind's tick at the top of the screen: an unticked kind's entities aren't
listed until its kind is ticked. Within a listed kind, entities start **unticked**; a **Tick all shown**
control ticks every entity the current filters show. (So the default screen lists lights, switches,
fans, covers, scenes and scripts, and imports nothing until something is ticked.)

Toggle widgets use the catalog's existing `WidgetTap.Toggle` (Home Assistant's `homeassistant.toggle`).
Locks show only, because `homeassistant.toggle` doesn't lock or unlock.

## Which entities

Listed: entities of a ticked kind, from the companion's current state list, **except**:

- entities Home Assistant marks as hidden or disabled in its entity registry;
- entities with an entity category (`config` or `diagnostic`): firmware switches, restart buttons,
  signal sensors and the like.

- entities Home Assistant keeps only as leftovers of something removed (state attribute
  `restored: true`).
- entities of Home Assistant's own services, such as Backup, Sun and forecasts (their device's
  `entry_type` is `service`). Added 2026-12-14 after the live check listed backup sensors.

Entities that are `unavailable` or `unknown` are still listed (a light switched off at the wall is
unavailable), with that state shown in their row. *(Claude's call.)*

An entity is **Already added** when the catalog already has what the import would make of it: a widget
showing it, for a widget kind; an action on it, for an action kind. So an action that turns
`light.kitchen` on doesn't stop importing a Kitchen toggle widget. Already-added entities can't be
ticked and don't count toward Tick all or the kind counts. *(Claude's call.)*

## What an imported item gets

- **Name:** the entity's friendly name, else its entity id.
- **Entity:** the entity id. Actions also get the service from the table.
- **Icon:** the entity's own `icon` attribute (`mdi:ceiling-light` → `ceiling-light`) when the
  companion's icon set has it; otherwise one for its device class where it has one (a temperature
  sensor a thermometer, a door sensor a door, a blind a blind: a table in the core, for sensors, binary
  sensors and covers); otherwise a default for the kind. The table and the defaults are the builder's,
  from the icon set. *(Claude's call: most entities have no `icon` attribute, and one icon per kind
  would leave every sensor looking the same.)*
- **Accent:** the catalog's defaults for a widget or an action.
- **Id:** a new catalog id, as Actions and widgets makes them.

## Rooms

The room filter lists Home Assistant's areas. An entity's room is its own area in the entity
registry, else its device's area; an entity with neither is under **No room**. Rooms and the
hidden / disabled / category facts come from Home Assistant's registries (`config/area_registry/list`,
`config/device_registry/list`, `config/entity_registry/list`, over the websocket, which the companion
doesn't use for this yet). If they can't be read, the screen still works from the state list: no room
filter, and no hidden / category exclusions, with a one-line note saying so.

## The screen

Opened by an **Import from Home Assistant** button on **Actions and widgets**, enabled while Home
Assistant is connected (otherwise it says to connect it on the **Home Assistant** page).

```
Import from Home Assistant
[x] Lights (12)  [x] Switches (5)  [x] Fans (1)  [x] Covers (2)  [x] Scenes (8)  [x] Scripts (3)
[ ] Helpers (4)  [ ] Locks (1)  [ ] Sensors (64)  [ ] Binary sensors (20)  [ ] Buttons (6)
Room: [All ▾]   Search: [________]                      [Tick all shown]
[x] Kitchen light       light.kitchen        Kitchen   → widget, toggles
[x] Movie night         scene.movie_night    Lounge    → action, runs it
[ ] Hall motion         binary_sensor.hall   Hall      Already added
                                              [Cancel]  [Import 25]
```

- Counts beside each kind are what that kind would list (not counting already-added).
- Search matches name and entity id.
- Ticks belong to the screen, not the filters: changing the room or the search keeps them, even for
  rows it hides. Unticking a kind clears that kind's ticks (so nothing of a kind that isn't shown is
  imported). *(Claude's call.)*
- **Import** shows how many are ticked in all and is disabled at 0. It adds them, saves the catalog the same
  way the page's own edits do, closes the screen, and the page says what was added
  ("Added 18 widgets and 7 actions").
- Cancel adds nothing.

The empty-catalog pointer on **Actions and widgets**: "Nothing here yet. **Import from Home
Assistant**, or add one with +." Shown only while the catalog has no widgets and no actions and Home
Assistant is connected.

## Where it lives

- **Core** (tested): the kind table, the device-class icon table; turning the state list plus registry facts plus the current
  catalog into the listed candidates (kind, room, already added, excluded); and adding chosen
  candidates to a catalog. No UI, no network.
- **Companion:** reading the three registries over the websocket (as `PromptReply` already reads the entity registry for prompts), and the screen.

## Left to the builder

- The screen's exact look, as long as it matches the companion's other pages and the sketch above.
- Default icons per kind, picked from the companion's icon set.
- How the screen opens (its own page, or the right-hand column of Actions and widgets).
- When the registries are read (on opening the screen is fine).
