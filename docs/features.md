# Features

EchoPanel has two halves. The **panel** is the app on the Show: it draws the layout and talks to
Home Assistant itself. The **companion** is a tray app on a Windows PC: it designs the layouts,
sends them to the Show, and carries out anything the Show asks of the PC.

## On the Show

![The home page: clock, date and weather on the left with a button for each page beside them, light tiles, media buttons and shortcut buttons on the right](images/show-home.png)

### Pages

- **The home page** has the clock and date on the left and room for tiles on the right. The Show's
  name sits in the top corner, and the weather under the clock.
- **Tabs**: the home page can have up to two more grids of tiles beside the same clock. Swipe up
  and down to move between them, or tap a tab's button by the clock.
- **More pages** sit to the right of it: swipe left to get to them. Each has a title and its own
  icon, a grid of tiles, and a back arrow and a home button in the corner. Dots along the bottom show where you are.
- After a while on another page the Show slides back home. How long (or never) is set per Show.

![A Media page with track buttons, a wide play/pause tile showing the track, and app shortcuts](images/show-media.png)

### Tiles

Tiles come in six sizes, measured in grid cells. The home page has 6 × 4 cells beside the clock,
other pages 8 × 4.

| Size | Cells | Good for |
|---|---|---|
| Button | 1 × 1 | An icon alone: a shortcut, a media key |
| Short | 2 × 1 | Icon and a label of up to two lines |
| Tile | 2 × 2 | The usual: icon, name and state |
| Wide | 4 × 2 | Something with a long state line, such as what's playing |
| Tall | 2 × 4 | A narrow column beside wider tiles |
| Large | 4 × 4 | The pages tile, drawn as a grid of page buttons |

A tile is one of three kinds:

- **Toggle**: a light, switch or lock. In its own colour when on, and a dimmer version of it when
  off. Tap to switch it.
- **Action**: a scene, a script, a command on the PC. Always in its own colour, a little stronger
  while it's running.
- **Sensor**: a reading. Always in its own colour; shows its value and does nothing when tapped.

Every tap gives a quick press-in, so you can feel that it registered. Anything that can't be undone
casually (leaving a meeting, shutting the PC down, or any shortcut you mark that way) asks first.

**Hold a dimmable light** to get a brightness bar: drag it, or tap a point on it. The light follows
your finger.

### Getting around

- **Page buttons** beside the clock on the home page, one per page with its icon. A home page with
  tabs has a button for each tab first, the one in view lit, then the page buttons below a short
  line. With more than fit, the last button opens the list of pages. Page buttons can be turned off
  per layout.
- **A page tile** goes to another page when tapped, showing that page's icon.
- **The pages tile** shows every page. As a button it opens a list; at any bigger size it draws the
  pages as buttons itself.
- **The back arrow** in the corner of each page goes back to the page you were on before it, and
  **the home button** beside it goes home.

### Brightness and night

Per Show, set in the companion: screen brightness, a 12- or 24-hour clock, and a dim period at
night with its own brightness (say 15% from 22:00 to 06:30).

### Weather

The home page can show the weather under the clock: the temperature, the conditions, and when they
change in the next twelve hours, such as "7° · Light rain from 15:00" or "4° · Rain until 18:00".
Choose the town and °C or °F per Show in the companion's Panels page. With no town set, there is no
weather line.

The Show fetches the forecast itself from [Open-Meteo](https://open-meteo.com) every 20 minutes, so
it needs neither the PC nor Home Assistant, and no account or key. The request carries the town's
position rounded to about a kilometre. If a new forecast can't be had, the Show keeps showing the
last one for up to three hours, then hides the line rather than show an old reading.

### Without the PC

The Show keeps the last layout it was sent, and Home Assistant tiles talk to Home Assistant
directly. With the PC off, everything but the PC, Zoom and Dictate tiles carries on working, the
weather and the Assistant included. Those show the PC as offline.

## What a tile can do

### Home Assistant

- **Widgets** show one entity: a light, switch, lock, sensor or anything else with a state. A tap
  can do nothing, toggle the entity, or run an action.
- **Actions** call one Home Assistant service on one entity, such as `scene.turn_on` on
  `scene.movie_night`.

- **Prompts** send a request you typed in the companion, such as "Tell me a joke", to an
  [OpenClaw](https://github.com/ddrayne/openclaw-homeassistant) agent through Home Assistant. See
  [Prompts](#prompts) below.

Each Show has its own Home Assistant token, issued by the companion when you connect Home
Assistant, and keeps a live connection to Home Assistant's WebSocket API, so tiles change as soon as
the light does.

### The PC

Built-in parts, each switched on in the companion before it can go on a tile:

| Group | Parts |
|---|---|
| Media | Play/pause (lights up and shows the track while playing), next, previous, volume (shows the level; tap to mute), volume up, volume down |
| Editing | Cut, copy, paste, undo, redo, select all, pressed in whatever app is in front |
| Desktop | Screenshot (Windows' snipping bar), show desktop, switch app |
| Power | Lock, sleep, restart, shut down. All but lock ask first |
| Status | CPU, memory, PC activity (in use, idle for how long, or locked), the app in front |

**Shortcuts** are your own:

- **Open something**: an app, file, folder or web address, as a double-click would. **Choose an
  app…** lists everything in the PC's Start menu, Store apps included. Tick **Switch to it if it's
  already open** and a tap brings the app's window to the front instead of starting another copy.
- **Run a script**: PowerShell for `.ps1`, otherwise whatever Windows opens it with.
- **Press keys**: a combination such as `Win+Shift+S`, pressed in the app in front.
- **Move an app's sound**: switches one app (Spotify, say) between two of the PC's outputs, as
  Windows' Volume mixer does, and leaves everything else where it is. Send Spotify to an Echo Show
  that the PC uses as a Bluetooth speaker and keep calls in your headphones, then tap again to bring
  Spotify back. The tile lights up while the app plays through the first output and names where it
  is playing. It says **not connected** when the output a tap would send it to isn't there (a
  speaker that's off), and that the app **isn't open** when it isn't running. Windows has no public
  way to do this: the companion uses the same audio policy interface as the Volume mixer, on Windows
  10 and 11.
- **Type text**: types what you wrote, such as `TL;DR`, into the app in front, exactly as written (any
  character, any keyboard layout). Tick **Then press Enter** to start a new line or send it. The text
  stays on the PC. Nothing is typed while the PC is locked.

Any shortcut can **ask on the Show first**. What a shortcut opens or runs stays on the PC; the Show
only knows its name and icon, and asks the PC to do it.

![A shortcut in the companion: open Spotify, switching to it if it's already open](images/companion-actions.png)

### Prompts

A prompt tile carries a request for an OpenClaw agent you have set up in Home Assistant. Tap it and
the Show asks first, showing the start of the request, with **Send** and **No**. Send passes it
to the agent through Home Assistant's `conversation.process`, with a note telling the agent how to
answer, and the Show doesn't wait: the tile reads **Working…** while the agent gets on with it, which
may take minutes.

The agent answers by calling the Home Assistant script `script.echopanel_reply`, naming the Show
and the tile. The companion adds that script to Home Assistant the first time you make a prompt; if
your agent can only use what is exposed to Assist, expose the script to it. The answer opens on a
card over the page and stays there until you tap **Dismiss**. The agent is also asked to announce
the answer on the Show's voice assistant (`assist_satellite.announce`), finding it by the Show's
name, so it is spoken too once the [Assistant](#voice) is set up. Answers that come while one is showing
wait their turn.

If nothing has come after five minutes the tile reads **No answer yet**; an answer that comes later
still opens. The Show has to be on and connected to Home Assistant when the answer is sent: one sent
while it is off is lost. If Home Assistant can't be reached, the tile reads **Couldn't send**. Prompts need the companion
signed in to Home Assistant as an administrator: Home Assistant lets only administrators add the
script and hear its answers. Signed in as anyone else, everything else on the Show still works.

### Voice

Two built-in voice tiles use the Show's own microphone, each switched on in the companion's
Actions → Voice. While a tile listens, the page dims and shows what it's doing.

- **Assistant** makes the Show a voice satellite of [EchoMuse](https://github.com/wilbowes/EchoMuse),
  as an Echo Dot is. A tap works like the Dot's action button: it starts a conversation, or ends the
  one going on. It can also answer to a [wake word](#the-wake-word), if you let it stream its
  microphone to your EchoMuse controller. Speak, and the Show stops listening when you stop
  talking. The answer is spoken through the Show's speaker, not shown. When the assistant asks
  something back, the Show listens again without a tap. Because it goes through the same EchoMuse
  controller and Home Assistant Assist pipeline as your Dots, it shares their conversation. It needs
  neither the PC nor the companion once it's set up.
- **Dictate** types what you say on the PC, into whatever app is in front. The Show turns your speech
  into words through Home Assistant's preferred Assist pipeline, shows you what it heard, and types it
  only when you press **Type it**, or **Type it & press Enter** to send a message or run a search
  straight away. Cancel, or 30 seconds without an answer, drops it. It needs the
  Show's Home Assistant link and the PC on.

Setting up the Assistant takes three steps:

1. Switch the Assistant tile on in the companion. The companion adds each paired Show to your
   EchoMuse controller through Home Assistant, as your Home Assistant user, who must be an EchoMuse
   admin. No EchoMuse password is asked for.
2. In the EchoMuse dashboard, approve the Show as you would a new Echo Dot. Its wake word detection
   starts as **On this Echo**, which for a Show means no wake word: it listens only when its tile is
   tapped.
3. In Home Assistant, add the new ESPHome device (named after the Show, "… Voice Assistant") and set
   its **Assistant** to **Preferred**, as your Dots are. Skip its "Set up voice assistant" wizard,
   which asks for a wake word.

#### The wake word

The Show can't listen for a wake word itself, but your EchoMuse controller can listen for it. In the
EchoMuse dashboard, set the Show's **Wake word detection** to **On the controller**. The Show then
streams its microphone to the controller all the time, and the controller listens for the wake word
you chose there, as it would for a Dot set the same way. When it hears it, the Show opens its
listening sheet as if you'd tapped the Assistant tile. The tile still works as before.

- **Privacy.** In this mode the room's sound goes to your controller on your network all the time.
  EchoMuse doesn't keep it unless you switch on its "Save wake-word samples", and its dashboard says
  that the Show is streaming. Set it back to **On this Echo** and the Show stops at once, or mute it.
- **Mute.** Tap the microphone at the top of the home page, after the Show's name. It turns coral and
  reads **Muted**, and the Show stops listening for the Assistant: no wake word stream, and the
  Assistant tile says it's muted instead of listening. Muting while it answers ends the answer. The
  Show tells EchoMuse it's muted, as a Dot does, so the dashboard shows it and Home Assistant's
  **Mic muted** for the Show turns on. It stays muted after a restart; tap again to unmute. Dictate
  isn't affected. The Show's own mute button can't be used: Android doesn't see it.
- **Barge-in.** Switch **Barge-in** off for the Show in the dashboard. It keeps the microphone open
  while the Show speaks, which only works on an Echo that removes its own voice from what it hears,
  and the Show can't.
- **Microphone gain.** The Show's microphones are quiet. If it doesn't hear the word from across the
  room, raise the Show's microphone gain in the dashboard; the Show applies it to the stream.

### Zoom

The companion reads and works the Zoom desktop app on the PC:

- **Microphone** (lights coral while people can hear you), **camera**, **raise hand**, **share**
  (opens Zoom's share picker, or stops sharing) and **leave meeting** (asks first).
- **Meeting** shows whether you're in one, and its name when one of yours started it.
- **Meetings** of your own: paste an invitation link and a tile joins it. The link, passcode and
  all, stays on the PC.

Zoom has no API for its desktop app, so the companion reads the names Zoom gives its controls for
screen readers, about once a second, and presses them the same way. A Zoom update that renames its
controls can break this until EchoPanel catches up.

![The Zoom page on the Show, outside a meeting](images/show-zoom.png)

## Icons

Any tile or page can use:

- **Material Design Icons**, all 7,000-odd, by category or by search, named as Home Assistant names
  them (`mdi:lightbulb`), so an entity's own icon can be used as it is.
- **Brand logos** from Simple Icons, in their own colours.
- **App icons** taken from the PC's Start menu, or from any program, shortcut or picture file. The
  companion sends the picture to the Show with the layout.

![The icon chooser](images/companion-icons.png)

## The companion

The companion is a tray app; click its icon to open the window. Everything is saved as you go and
sent to the Show straight away.

### Layout

![The layout designer: pages on the left, a live preview in the middle, tiles to drag on the right](images/companion-layout.png)

The designer shows the page exactly as the Show will draw it, using the same drawing code.

- **Drag** a tile from the list on the right onto the page, exactly where you want it, or click it
  to add it in the first free space. Drag a tile off the page to remove it.
- Click a tile on the page to resize it or change what it shows.
- Add, remove, reorder and rename pages, and give each an icon and a style (home or grid). The
  home page's page buttons are switched on or off under its style.
- **Add tab** gives the home page another grid beside its clock, up to two. The designer shows one
  tab at a time; pick which from the buttons by the clock.
- Keep **several layouts**, and choose per Show which one it draws. One is the default for new Shows.

### Actions and widgets

Everything tiles are made from, in one tree: Home Assistant widgets and actions, the PC's built-in
parts, your shortcuts, Zoom's parts and your Zoom meetings, and the voice tiles. The Assistant's
entry says how the Shows stand with EchoMuse, with **Join again** to add them afresh (after a Show
was removed in EchoMuse, or the controller moved). Change a name, icon or colour here and
every tile that uses it changes, in every layout. **+ Prompt**, under Home Assistant, makes a
prompt tile: give it a name and type what to ask. **Test** runs a PC action from the companion, so
you can try it without walking over to the Show.

**Import from Home Assistant**, under Home Assistant, makes widgets and actions from Home
Assistant's entities in one go. Tick the kinds to list, pick a room or search, tick the entities,
and **Import**:

| Kind | Becomes | Listed at first |
|---|---|---|
| Lights, switches, fans, covers | a widget that toggles it | yes |
| Helpers (input booleans) | a widget that toggles it | no |
| Locks, sensors, binary sensors | a widget that shows its state | no |
| Scenes, scripts | an action that runs it | yes |
| Buttons | an action that presses it | no |

Each gets the entity's name and its own icon where there is one. Entities hidden or disabled in Home
Assistant, its housekeeping entities (configuration and diagnostics), those of its own services
(Backup, Sun, forecasts), and leftovers of removed devices aren't listed. One you already have a widget (or action) for reads **Already added**.
Rooms are Home Assistant's areas. Nothing is put on a tile: add them under **Layout**.

### Panels

![Per-Show settings: name, layout, return home, clock, brightness, night dimming and the weather's town](images/companion-panels.png)

One entry per paired Show: its name, which layout it draws, when it goes back home, the clock,
brightness and night dimming, and the town and units for its weather (search by name; the results
come from Open-Meteo). **Forget this Show** unpairs it.

### Home Assistant

![The companion's Home Assistant page, connected](images/companion-home-assistant.png)

Finds Home Assistant on your network, signs in through Home Assistant's own login page (or takes a
long-lived token), and shows which Shows have a token of their own.

### Home

![The companion's home page: paired Shows, layouts and the connection](images/companion-home.png)

Your Shows and whether they're connected, your layouts, and whether Shows can reach this PC,
including what Windows Firewall is doing about it.

## Security

- **Pairing** is started on the Show, or by **Add a Show** asking it to, and approved on the PC,
  after checking that both show the same code. A Show paired with another PC asks before replacing
  that pairing. A Show that can't find its PC for two minutes says so on its home page, and a tap
  offers to pair with another (setup guide, *If you reinstall the companion*).
- The link is **TLS**, and each side pins the other's certificate at pairing, so a different machine
  can't stand in for either one later.
- **Each Show gets its own Home Assistant token**, so one can be revoked without touching the others.
- **Each Show gets its own EchoMuse link token**, minted by the controller for that Show and sent to
  it alone. The Show talks to EchoMuse over TLS only, trusting nothing but the controller's own
  certificate authority. It listens only for a turn the controller opens (after a tap, for a
  follow-up question, or when Home Assistant asks it something), and ends the turn itself when you
  stop talking.
- Shortcut targets, scripts and meeting links **never leave the PC**. The Show only names what it
  wants done.

## Not done yet

- **The companion's installer isn't code-signed**, so Windows SmartScreen warns about it. See
  [setup](setup.md#the-companion).
- **The companion is Windows only.** A Mac version (as a menu bar item) is planned; the code builds
  for Mac Catalyst but the PC and Zoom parts are Windows-only.
- **One device.** Only the Echo Show 5 1st gen has been tested. See [Which Echo](device.md).
- **No private wake word.** The Show answers to a wake word only by streaming its microphone to the
  EchoMuse controller ([The wake word](#the-wake-word)). Listening for it on the Show itself, as
  Dots do with "On this Echo", isn't built yet.
- **The Assistant needs EchoMuse as a Home Assistant add-on.** The companion reaches the controller
  through Home Assistant, so a standalone EchoMuse container can't be joined yet.
- **EchoMuse treats the Show as a device it can't maintain.** The Show has no root shell for the
  controller to use, so EchoMuse's firmware updates, maintenance and terminal do nothing for it:
  expect "Update available" against it, failed maintenance attempts in the controller's log, and a
  failed update if you deploy to every device.
