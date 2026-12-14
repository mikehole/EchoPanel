# Import from Home Assistant Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An **Import from Home Assistant** screen on the companion's **Actions and widgets** page that turns ticked Home Assistant entities, of chosen kinds, into widgets and actions.

**Architecture:** The core (`EchoPanel.Core.HomeAssistant`) learns three more facts per entity from its state, reads Home Assistant's area / device / entity registries into per-entity facts, and decides what each entity lists as and what it becomes (`HaImport`), with tests. The companion reads the registries over its existing websocket (`HomeAssistantLink.WithSocket`), and shows the screen.

**Tech Stack:** .NET 10, MAUI (Windows), xUnit (`tests/EchoPanel.Core.Tests`), System.Text.Json.

**Spec:** `docs/superpowers/specs/2026-12-14-import-from-home-assistant-design.md` (approved 2026-12-14).

## Global Constraints

- Kinds, what each becomes and its tap/service, and which kinds start ticked: exactly the spec's table (`light`, `switch`, `fan`, `cover` → Toggle widgets, ticked; `input_boolean` → Toggle widget, unticked; `lock`, `sensor`, `binary_sensor` → widget, tap Nothing, unticked; `scene` → `scene.turn_on`, `script` → `script.turn_on`, ticked; `button` → `button.press`, unticked).
- Kind labels on the screen: Lights, Switches, Fans, Covers, Scenes, Scripts, Helpers, Locks, Sensors, Binary sensors, Buttons.
- Every entity starts unticked; **Tick all shown** ticks every tickable row the filters show.
- Excluded: registry `hidden_by` or `disabled_by` set; registry `entity_category` set; state attribute `restored: true`. `unavailable` / `unknown` stay listed.
- **Already added** = the catalog already has what the import would make: a widget with that `EntityId` (widget kinds), an action with that `EntityId` (action kinds).
- Ticks survive room and search changes; unticking a kind clears that kind's ticks.
- Copy: button **Import from Home Assistant**; **Import N** (disabled at 0); result "Added W widgets and A actions" (singular "widget"/"action" at 1; omit a zero part, e.g. "Added 3 actions"); empty pointer "Nothing here yet. **Import from Home Assistant**, or add one with +."; registry failure note "Rooms and hidden entities couldn't be read from Home Assistant, so every entity of these kinds is listed."; not connected: "Connect Home Assistant on the Home Assistant page first."
- Names via `TileCatalog.UniqueName`; ids via `AddWidget` / `AddAction`; accents are the definitions' defaults.
- Saving goes through `ActionsPage.Change(next)` → `host.SaveCatalog`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Nothing is pushed.

## Review Focus

1. **A big install** (3,000 entities, 600 sensors ticked visible): opening, ticking a kind, typing in search and Tick all stay responsive; the list doesn't build thousands of views at once. (Task 5: screen built on a `CollectionView`; check by hand with Sensors and Binary sensors ticked.)
2. **Registries unreadable** (older Home Assistant, a refused call, a timeout): the screen still opens from the state list with the note, no room filter. (Task 3 test `Without_registries_everything_of_the_kind_is_listed_with_no_room`.)
3. **An `icon` attribute the icon set lacks** (`hass:lightbulb`, `phu:custom`, `mdi:not-a-real-one`): falls back to device class, then the kind default; never an empty or unknown icon. (Task 3 test `Icon_falls_back_when_the_set_lacks_it`.)
4. **Two entities with the same friendly name** (two "Ceiling light"s in different rooms): both import, with distinct names. (Task 3 test `Same_names_import_as_distinct_names`.)
5. **Home Assistant disconnects or the catalog changes while the screen is open** (an import on another page, a reconnect): Import adds only what still isn't in the catalog at that moment, never a duplicate. (Task 3 test `Apply_skips_what_the_catalog_already_has`.)

---

### Task 1: Commit the empty start

The empty-start change (a new install starts with `LayoutLibrary.Starter()`, one empty home page) is in the working tree, uncommitted, with its tests passing. It ships with this feature.

**Files:** `src/EchoPanel.Core/LayoutLibrary.cs`, `src/EchoPanel.Companion/CompanionHost.cs`, `tests/EchoPanel.Core.Tests/LayoutLibraryTests.cs`, `docs/setup.md`, `.claude/skills/echopanel/references/codebase.md`

- [ ] **Step 1: Run** `dotnet test tests/EchoPanel.Core.Tests`. Expected: PASS, 568.
- [ ] **Step 2: Commit** those five files: `Companion: a new install starts with an empty home page, not the Show's demo`.
- [ ] **Step 3: Commit** the design and this plan: `Docs: design and plan for importing from Home Assistant`.

### Task 2: What an entity's state says about its icon

**Files:**
- Modify: `src/EchoPanel.Core/HomeAssistant/HaApi.cs` (`HaEntity`, `HaEntity.From`)
- Test: `tests/EchoPanel.Core.Tests/HaSocketTests.cs`

**Interfaces:**
- Produces: `HaEntity` gains optional trailing parameters `string? Icon = null, string? DeviceClass = null, bool Restored = false`, read from attributes `icon`, `device_class`, `restored` (string, string, `true` only when JSON `true`).

- [ ] **Step 1: Write the failing test** `State_attributes_give_icon_device_class_and_restored`: `HaEntity.From` of `{"entity_id":"sensor.t","state":"21","attributes":{"icon":"mdi:thermometer","device_class":"temperature","restored":true}}` has `Icon == "mdi:thermometer"`, `DeviceClass == "temperature"`, `Restored`; of one with no attributes, all null / false.
- [ ] **Step 2: Run** `dotnet test tests/EchoPanel.Core.Tests --filter State_attributes_give`. Expected: FAIL (no `Icon`).
- [ ] **Step 3: Implement** the three parameters and their reading in `From`.
- [ ] **Step 4: Run** the filter, then the suite. Expected: PASS.
- [ ] **Step 5: Commit** `Home Assistant: an entity's icon, device class and whether it's a leftover`.

### Task 3: Deciding what to list and what each becomes

**Files:**
- Create: `src/EchoPanel.Core/HomeAssistant/HaRegistry.cs`, `src/EchoPanel.Core/HomeAssistant/HaImport.cs`
- Test: `tests/EchoPanel.Core.Tests/HaImportTests.cs`

**Interfaces:**
- Consumes: `HaEntity` (Task 2); `TileCatalog.AddWidget` / `AddAction` / `UniqueName`; `WidgetTap`.
- Produces:
  - `public sealed record HaRegistryEntry(string? Room, bool Excluded)`
  - `public static class HaRegistry { public static IReadOnlyDictionary<string, HaRegistryEntry> Read(JsonElement entities, JsonElement devices, JsonElement areas); }` — keyed by entity id; `Room` is the entity's `area_id` else its device's `area_id`, mapped to the area's `name`, else null; `Excluded` when `hidden_by`, `disabled_by` or `entity_category` is non-null. Malformed or non-array input reads as empty.
  - `public enum ImportMakes { Widget, Action }`
  - `public sealed record ImportKind(string Domain, string Label, ImportMakes Makes, WidgetTap Tap, string? Service, bool ShownAtFirst, string Icon)`
  - `public sealed record ImportCandidate(HaEntity Entity, ImportKind Kind, string? Room, bool AlreadyAdded, string Icon)`
  - `public static class HaImport`:
    - `IReadOnlyList<ImportKind> Kinds` — the spec's eleven, in the screen's order (Global Constraints).
    - `IReadOnlyList<ImportCandidate> Candidates(IEnumerable<HaEntity> states, IReadOnlyDictionary<string, HaRegistryEntry>? registry, TileCatalog catalog, Func<string, bool> hasIcon)` — every entity of a known kind that isn't excluded (registry, or `Restored`), sorted by name; `registry` null means none could be read (no rooms, no registry exclusions).
    - `string IconFor(HaEntity entity, ImportKind kind, Func<string, bool> hasIcon)` — `icon` attribute with an `mdi:` prefix stripped, if `hasIcon`; else the device-class table's icon for the domain, if `hasIcon`; else `kind.Icon`.
    - `(TileCatalog Catalog, int Widgets, int Actions) Apply(TileCatalog catalog, IEnumerable<ImportCandidate> chosen)` — adds each chosen candidate not already in `catalog` (re-checked here) as a widget (`EntityId`, `Tap`, `Icon`) or an action (`EntityId`, `Service`, `Icon`), named by `UniqueName(entity.Name)`.
    - `string Summary(int widgets, int actions)` — the Global Constraints copy.
- Kind default icons: `lightbulb`, `toggle-switch`, `fan`, `window-shutter`, `toggle-switch-outline`, `lock`, `gauge`, `checkbox-blank-circle-outline`, `palette`, `script-text`, `gesture-tap-button` (in Kinds order). Device-class table (builder extends it from the icon set): sensor `temperature`→`thermometer`, `humidity`→`water-percent`, `power`→`flash`, `battery`→`battery`; binary_sensor `door`→`door`, `window`→`window-closed`, `motion`→`motion-sensor`; cover `blind`→`blinds`, `garage`→`garage`.

- [ ] **Step 1: Write the failing tests** in `HaImportTests.cs` (each builds `HaEntity` values directly and registry JSON with `JsonDocument.Parse`; `hasIcon` is a set of names):
  - `Each_kind_becomes_what_the_spec_says`: `light.a` → Widget, Toggle; `lock.a` → Widget, Nothing; `scene.a` → Action, `scene.turn_on`; `button.a` → Action, `button.press`; `Kinds.Where(k => k.ShownAtFirst).Select(k => k.Domain)` equals `light, switch, fan, cover, scene, script`.
  - `Other_domains_are_not_listed`: `device_tracker.p`, `update.x`, `sun.sun` → no candidates.
  - `Hidden_disabled_and_housekeeping_entities_are_not_listed`: registry entries with `hidden_by: "user"`, `disabled_by: "integration"`, `entity_category: "diagnostic"` → none listed; one with all null → listed.
  - `Leftovers_are_not_listed_but_unavailable_ones_are`: `Restored` → not listed; state `unavailable` → listed.
  - `Room_is_the_entitys_area_else_its_devices`: entity with `area_id: "kitchen"` → "Kitchen"; entity with null area and device in `lounge` → "Lounge"; neither → null.
  - `Without_registries_everything_of_the_kind_is_listed_with_no_room`: `registry: null` → a light listed, `Room == null`.
  - `Already_added_means_the_same_thing_the_import_would_make`: catalog with a widget on `light.k` → `light.k` AlreadyAdded; catalog with an action on `light.k` only → not AlreadyAdded.
  - `Icon_falls_back_when_the_set_lacks_it`: `mdi:ceiling-light` (in set) → `ceiling-light`; `hass:lightbulb`, `mdi:not-real` on a temperature sensor → `thermometer`; same on a sensor with no device class → `gauge`.
  - `Apply_makes_widgets_and_actions_wired_as_listed`: applying `light.k` and `scene.m` → one widget (`EntityId "light.k"`, `Tap Toggle`, name "Kitchen") and one action (`Service "scene.turn_on"`, `EntityId "scene.m"`); returns `(…, 1, 1)`.
  - `Apply_skips_what_the_catalog_already_has`: candidates made from an empty catalog, applied to a catalog that has since gained a widget on `light.k` → `light.k` not added again; counts exclude it.
  - `Same_names_import_as_distinct_names`: two lights both named "Ceiling light" → two widgets with different names.
  - `Summary_reads_naturally`: `(18,7)` → "Added 18 widgets and 7 actions"; `(1,0)` → "Added 1 widget"; `(0,3)` → "Added 3 actions".
- [ ] **Step 2: Run** `dotnet test tests/EchoPanel.Core.Tests --filter HaImportTests`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement** `HaRegistry.cs` and `HaImport.cs` to the Interfaces above.
- [ ] **Step 4: Run** the filter, then the suite. Expected: PASS.
- [ ] **Step 5: Commit** `Home Assistant: what an import lists and what it makes`.

### Task 4: Reading the registries

**Files:** Modify `src/EchoPanel.Companion/HomeAssistantLink.cs`.

**Interfaces:**
- Consumes: `HaRegistry.Read` (Task 3); `WithSocket`.
- Produces: `public async Task<IReadOnlyDictionary<string, HaRegistryEntry>?> RegistryAsync()` — one `WithSocket` doing `config/entity_registry/list`, `config/device_registry/list`, `config/area_registry/list`, then `HaRegistry.Read`; null on any `HaException`, `IOException`, `WebSocketException` or timeout (never throws to the page).

- [ ] **Step 1: Implement** it. (No companion tests exist; Task 5's hand check covers it.)
- [ ] **Step 2: Build** `dotnet build src/EchoPanel.Companion -f net10.0-windows10.0.19041.0`. Expected: 0 errors; only the existing CS0162 / CS0108 warnings.
- [ ] **Step 3: Commit** `Companion: read Home Assistant's rooms and hidden entities`.

### Task 5: The screen

**Files:**
- Create: `src/EchoPanel.Companion/ImportPage.xaml`, `src/EchoPanel.Companion/ImportPage.xaml.cs`
- Modify: `src/EchoPanel.Companion/ActionsPage.xaml`, `src/EchoPanel.Companion/ActionsPage.xaml.cs`

**Interfaces:**
- Consumes: `HaImport`, `ImportCandidate`, `ImportKind` (Task 3); `RegistryAsync` (Task 4); `host.HomeAssistant.States`; `IconChoices.Index.All` (names) for `hasIcon`; `ActionsPage.Change`.
- Produces: `ImportPage(CompanionHost host, Action<TileCatalog, string> imported)` pushed modally from Actions and widgets; on Import it calls `imported(next, HaImport.Summary(w, a))` and closes; ActionsPage's callback does `Change(next)` then shows the summary in `Status`.

- [ ] **Step 1: Build the screen** to the spec's sketch: kind chips with counts (tickable, not already-added, under current room/search) in `HaImport.Kinds` order, `ShownAtFirst` ticked; a room picker ("All rooms", the rooms found, "No room"; hidden when registries are null, with the note shown); a search entry matching name and entity id; **Tick all shown**; a `CollectionView` of rows (tick, name, entity id, room, "→ widget, toggles" / "→ widget, shows its state" / "→ action, runs it" / "→ action, presses it", or "Already added" greyed and untickable, with an unavailable state shown); **Cancel**; **Import N**. Ticks are a `HashSet<string>` of entity ids, kept across room/search, cleared per kind when its chip is unticked. Registries are read when the page opens, with "Reading Home Assistant…" until then.
- [ ] **Step 2: Wire Actions and widgets**: an **Import from Home Assistant** button (enabled while `Ha.Status == Connected`, else the not-connected line beside it); the empty pointer line, shown while the catalog has no widgets and no actions and Home Assistant is connected, whose link opens the screen. `Ha.Changed` refreshes both.
- [ ] **Step 3: Build.** Expected: as Task 4.
- [ ] **Step 4: Check by hand** with the debug companion (`dotnet run --project src/EchoPanel.Companion`). Its Home Assistant sign-in is separate from the installed companion's: Mike signs it in (OAuth consent is his). Then: open the screen; tick Sensors and Binary sensors and type in search (Review Focus 1); pick a room; tick three entities across two rooms, change room, Import → the summary shows 3; open again → those show **Already added**. Screenshot each state. Back up the debug companion's `tiles.json` first and restore it after.
- [ ] **Step 5: Commit** `Companion: Import from Home Assistant on Actions and widgets`.

### Task 6: Docs

**Files:** `docs/features.md` (### Actions and widgets), `docs/setup.md` (### Connect Home Assistant), `.claude/skills/echopanel/references/codebase.md`.

- [ ] **Step 1: Write**: features — the import, its kinds and what each becomes, Already added, rooms; setup — after connecting Home Assistant, **Actions and widgets → Import from Home Assistant**; codebase — `HaRegistry.cs`, `HaImport.cs`, `ImportPage.xaml(.cs)`, and `HaEntity`'s new facts.
- [ ] **Step 2: Run** `dotnet test tests/EchoPanel.Core.Tests`. Expected: PASS.
- [ ] **Step 3: Commit** `Docs: importing widgets and actions from Home Assistant`.
