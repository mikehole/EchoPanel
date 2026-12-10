# Prompt buttons Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A catalog item, "Prompt", whose tile asks first, sends a stored prompt to the OpenClaw agent through Home Assistant without waiting, and shows the agent's answer on the Show that sent it when the agent calls back through a Home Assistant script.

**Architecture:** The prompt lives in the companion's catalog and reaches the panel inside the resolved tile (`TileDefinition.Prompt`). The panel calls `conversation.process` over its existing Home Assistant websocket with the prompt plus a reply instruction naming its panel id and the tile id, and subscribes to the `echopanel_reply` event, which the `script.echopanel_reply` script fires. The companion creates that script in Home Assistant when it is missing. Pure logic (catalog, message text, script config, event parsing, job states) is in `EchoPanel.Core` with xunit tests; the MAUI parts are thin.

**Tech Stack:** .NET 10, MAUI (Android panel, Windows companion), xunit, Home Assistant websocket + REST APIs.

**Spec:** `docs/superpowers/specs/2026-12-10-agent-prompt-buttons-design.md`

## Global Constraints

- Public repository: never name the owner, the agent's name, LAN addresses, host names or tokens in code, docs or commits. Say "the OpenClaw agent".
- Script id `echopanel_reply`, event type `echopanel_reply`, fields `panel`, `tile`, `message` — exactly these.
- No answer within **5 minutes** → tile reads "No answer yet"; a later answer still turns it into Done.
- A prompt is never sent without a yes on the confirm sheet.
- An older panel ignores `TileDefinition.Prompt` and draws a tile that does nothing (the existing pattern for `Voice`, `GoToPage`).
- Develop and verify on the `EchoShow5` emulator with the debug companion (`./emulator.ps1`, `dotnet run --project src/EchoPanel.Companion`). Deploying to the emulator needs no say-so; **tapping a prompt tile, or pressing Test, needs the owner's say-so** (skill rule 4). Never deploy to the real Show in this plan.
- Start the debug companion with the terminal tool (`run_in_terminal`), not the Bash tool: the Claude desktop app virtualises `%LOCALAPPDATA%`, so a companion started from Bash reads and writes a private copy.
- Test command: `dotnet test tests/EchoPanel.Core.Tests`. Build commands: `dotnet build src/EchoPanel.Companion -f net10.0-windows10.0.19041.0` and `dotnet build src/EchoPanel.Panel -f net10.0-android -p:ForEmulator=true`.
- Commit messages in the repository's style (a sentence saying what is now true), ending with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Commit on branch `claude/prompt-buttons` only; never push.

## Review Focus

1. **A reply for another panel or tile** (the emulator and the Show share Home Assistant): ignored unless `panel` matches this panel id; a reply naming a tile no longer on the layout still shows its answer card. Pinned in Task 2 (`Read`) and Task 6.
2. **The agent's message rendered by Home Assistant's template engine** comes through as a number, a list or empty: numbers and other scalars are read as text, an empty or missing message is ignored. Pinned in Task 2.
3. **`conversation.process` running past the websocket's 30 s answer wait** (the integration holds the call up to its 10 s grace, longer if the agent streams): counts as sent, not as "Couldn't send". Pinned in Task 6.
4. **A layout pushed while a job is working** rebuilds every `TileState`: job states are re-applied by tile id after `Draw`. Pinned in Task 6.
5. **A prompt with quotes, new lines or 2,000 characters**: sent verbatim, never inside a template or a shell; the confirm question shortens it for display only. Pinned in Task 1 (length cap) and Task 2 (verbatim message).

---

### Task 1: Prompts in the catalog

**Files:**
- Modify: `src/EchoPanel.Core/TileCatalog.cs`
- Modify: `src/EchoPanel.Core/Layout.cs` (`TileDefinition`)
- Test: `tests/EchoPanel.Core.Tests/TileCatalogTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record PromptDefinition { required string Id; required string Name; string? Text; string Icon = "message-processing-outline"; string Accent = Accents.Violet; public const int MaxTextLength = 2000; }` in `TileCatalog.cs`.
  - `TileCatalog.Prompts : IReadOnlyList<PromptDefinition>` (default `[]`, absent in older catalogs), `AddPrompt(string name, out string id)` (ids `prompt…` via `LayoutRules.NewId("prompt", Ids)`), `FindPrompt(string? id)`, `Replace(PromptDefinition)` (unique non-blank name as the others; `Text` trimmed and cut to `MaxTextLength`), and `Prompts` included in `Ids`, `IsEmpty`, `Contains`, `NameOf`, `UniqueName`, `Delete`.
  - `TileDefinition.Prompt : string?` — the text a tap sends; doc comment says an older panel ignores it.
  - `Resolve` for a prompt: `Kind = TileKind.Action`, `Confirm = true`, `Prompt = text` (null when blank), `OffText = "No prompt yet"` when blank else null, `TapService/TapEntityId/EntityId = null`, `RunsOnPc = false`. `Resolve` clears `Prompt` on entry as it clears `Voice`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public void A_prompt_is_drawn_as_an_action_that_asks_first_and_carries_its_text()
{
    var catalog = new TileCatalog().AddPrompt("Joke", out var id);
    catalog = catalog.Replace(catalog.FindPrompt(id)! with { Text = "  Tell me a joke  " });
    var drawn = catalog.Resolve(Using("t1", id))!;
    Assert.Equal((TileKind.Action, true, "Tell me a joke", (string?)null), (drawn.Kind, drawn.Confirm, drawn.Prompt, drawn.TapService));
}

[Fact]
public void A_prompt_with_no_text_says_so_and_sends_nothing()
{
    var catalog = new TileCatalog().AddPrompt("Empty", out var id);
    var drawn = catalog.Resolve(Using("t1", id))!;
    Assert.Null(drawn.Prompt);
    Assert.Equal("No prompt yet", drawn.OffText);
}

[Fact]
public void Only_a_prompt_tile_carries_a_prompt()
{
    var catalog = new TileCatalog().AddAction("Lamp", out var id);
    Assert.Null(catalog.Resolve(Using("t1", id) with { Prompt = "stale" })!.Prompt);
}

[Fact]
public void A_prompt_is_capped_and_its_name_kept_unique()
{
    var catalog = new TileCatalog().AddAction("Joke", out _).AddPrompt("joke", out var id);
    catalog = catalog.Replace(catalog.FindPrompt(id)! with { Text = new string('x', 2500) });
    Assert.Equal("joke 2", catalog.NameOf(id));
    Assert.Equal(PromptDefinition.MaxTextLength, catalog.FindPrompt(id)!.Text!.Length);
    Assert.False(catalog.IsEmpty);
    Assert.Null(catalog.Delete(id).FindPrompt(id));
}
```

Add a round-trip assertion to the existing catalog store test (or a new one) that a catalog with a prompt saves and loads through `TileCatalogStore` with `Text` intact, and that a catalog JSON without `prompts` loads with `Prompts` empty.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/EchoPanel.Core.Tests --filter "FullyQualifiedName~TileCatalogTests"`
Expected: build errors — `AddPrompt`, `FindPrompt`, `Prompt` not defined.

- [ ] **Step 3: Implement as in Interfaces**

- [ ] **Step 4: Run the whole suite**

Run: `dotnet test tests/EchoPanel.Core.Tests`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/EchoPanel.Core/TileCatalog.cs src/EchoPanel.Core/Layout.cs tests/EchoPanel.Core.Tests/TileCatalogTests.cs
git commit -m "The catalog has prompts: a tile that asks first and carries text for the OpenClaw agent"
```

---

### Task 2: The message, the reply script and the reply event

**Files:**
- Create: `src/EchoPanel.Core/Prompts/PromptReply.cs`
- Test: `tests/EchoPanel.Core.Tests/PromptTests.cs`

**Interfaces:**
- Produces (namespace `EchoPanel.Core.Prompts`):
  - `public static class PromptReply` with `const string ScriptId = "echopanel_reply"`, `const string Service = "script.echopanel_reply"`, `const string EventType = "echopanel_reply"`.
  - `static string Message(string prompt, string panelId, string tileId)` — the prompt verbatim, a blank line, then this instruction (exact copy):
    `When you have finished, send your result to the panel by calling the Home Assistant script script.echopanel_reply with panel "{panelId}", tile "{tileId}" and message set to your result, written to be read on a small screen. Do not reply any other way.`
  - `static JsonObject ScriptConfig()` — `alias` "EchoPanel reply", a `description` saying the OpenClaw agent calls it to answer a prompt tile, `mode` "parallel", `max` 20, `fields` `panel`, `tile` (text selectors, required) and `message` (multiline text selector, required), and `sequence` of one `{ "event": "echopanel_reply", "event_data": { "panel": "{{ panel }}", "tile": "{{ tile }}", "message": "{{ message }}" } }`.
  - `static PromptAnswer? Read(JsonElement eventMessage, string panelId)` — takes the websocket event object (`{ "event_type": ..., "data": {...} }`); null unless `event_type` is `EventType`, `data.panel` equals `panelId` (ordinal), `data.tile` is a non-empty string and `data.message` is non-empty after reading strings as-is and numbers/booleans via `GetRawText()`.
  - `public sealed record PromptAnswer(string TileId, string Message)`.
  - `public static class PromptAgent` with `const string Fallback = "conversation.openclaw"` and `static string Find(JsonElement registryList)` — the first entry of a `config/entity_registry/list` result whose `platform` is `"openclaw"` and whose `entity_id` starts `conversation.` and has no `disabled_by`; `Fallback` when none.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public void The_message_is_the_prompt_verbatim_then_how_to_reply()
{
    var text = PromptReply.Message("Say \"hi\"\nthen {{ stop }}", "p1", "t9");
    Assert.StartsWith("Say \"hi\"\nthen {{ stop }}\n\n", text);
    Assert.Contains("script.echopanel_reply with panel \"p1\", tile \"t9\"", text);
}

[Fact]
public void The_script_fires_the_reply_event_with_its_three_fields()
{
    var config = PromptReply.ScriptConfig();
    var step = config["sequence"]![0]!;
    Assert.Equal("echopanel_reply", (string?)step["event"]);
    Assert.Equal("{{ message }}", (string?)step["event_data"]!["message"]);
    Assert.Equal(["panel", "tile", "message"], config["fields"]!.AsObject().Select(f => f.Key));
    Assert.Equal("parallel", (string?)config["mode"]);
}

[Theory]
[InlineData("""{"event_type":"echopanel_reply","data":{"panel":"p1","tile":"t9","message":"Why did…"}}""", "t9", "Why did…")]
[InlineData("""{"event_type":"echopanel_reply","data":{"panel":"p1","tile":"t9","message":42}}""", "t9", "42")]
public void A_reply_for_this_panel_is_read(string json, string tile, string message) =>
    Assert.Equal(new PromptAnswer(tile, message), PromptReply.Read(JsonDocument.Parse(json).RootElement, "p1"));

[Theory]
[InlineData("""{"event_type":"echopanel_reply","data":{"panel":"p2","tile":"t9","message":"x"}}""")]
[InlineData("""{"event_type":"echopanel_reply","data":{"panel":"p1","tile":"t9","message":""}}""")]
[InlineData("""{"event_type":"echopanel_reply","data":{"panel":"p1","message":"x"}}""")]
[InlineData("""{"event_type":"state_changed","data":{"panel":"p1","tile":"t9","message":"x"}}""")]
public void Anything_else_is_not_a_reply(string json) =>
    Assert.Null(PromptReply.Read(JsonDocument.Parse(json).RootElement, "p1"));

[Fact]
public void The_agent_is_found_by_its_integration_and_falls_back_to_the_usual_id()
{
    var list = JsonDocument.Parse("""
        [{"entity_id":"conversation.home_assistant","platform":"conversation"},
         {"entity_id":"conversation.openclaw_2","platform":"openclaw","disabled_by":"user"},
         {"entity_id":"conversation.openclaw","platform":"openclaw","disabled_by":null}]
        """).RootElement;
    Assert.Equal("conversation.openclaw", PromptAgent.Find(list));
    Assert.Equal(PromptAgent.Fallback, PromptAgent.Find(JsonDocument.Parse("[]").RootElement));
}
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/EchoPanel.Core.Tests --filter "FullyQualifiedName~PromptTests"`
Expected: build errors — `PromptReply` not defined.

- [ ] **Step 3: Implement as in Interfaces**

- [ ] **Step 4: Run the whole suite**

Run: `dotnet test tests/EchoPanel.Core.Tests`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/EchoPanel.Core/Prompts/PromptReply.cs tests/EchoPanel.Core.Tests/PromptTests.cs
git commit -m "Prompt text, the echopanel_reply script and reading its event"
```

---

### Task 3: Job states

**Files:**
- Create: `src/EchoPanel.Core/Prompts/PromptJobs.cs`
- Test: `tests/EchoPanel.Core.Tests/PromptTests.cs`

**Interfaces:**
- Produces:
  - `public enum PromptJobState { Sending, Working, Done, NoAnswer, Failed }`
  - `public sealed record PromptJob(string TileId, PromptJobState State, DateTime Started, string? Answer = null)` with `bool Lit => State is Sending or Working or Done` and `string Text` = "Sending…", "Working…", "Answer ready", "No answer yet", "Couldn't send".
  - `public sealed class PromptJobs` with `static readonly TimeSpan AnswerWait = TimeSpan.FromMinutes(5)`; `PromptJob? Of(string tileId)`; `void Sending(string tileId, DateTime now)`; `void Sent(string tileId, bool ok)` (Sending → Working or Failed; no-op otherwise); `PromptJob Answered(PromptAnswer answer, DateTime now)` (any state, or none, becomes Done with the answer); `IReadOnlyList<string> Expire(DateTime now)` (Working older than `AnswerWait` → NoAnswer; returns those tile ids); `void Seen(string tileId)` (removes a Done or Failed job, so the tile is Ready).

- [ ] **Step 1: Write the failing tests**

```csharp
static readonly DateTime T0 = new(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);

[Fact]
public void A_job_goes_sending_working_done()
{
    var jobs = new PromptJobs();
    jobs.Sending("t1", T0);
    Assert.Equal(("Sending…", true), (jobs.Of("t1")!.Text, jobs.Of("t1")!.Lit));
    jobs.Sent("t1", ok: true);
    Assert.Equal(PromptJobState.Working, jobs.Of("t1")!.State);
    jobs.Answered(new PromptAnswer("t1", "A joke"), T0.AddSeconds(20));
    Assert.Equal((PromptJobState.Done, "A joke", "Answer ready"), (jobs.Of("t1")!.State, jobs.Of("t1")!.Answer, jobs.Of("t1")!.Text));
    jobs.Seen("t1");
    Assert.Null(jobs.Of("t1"));
}

[Fact]
public void After_five_minutes_it_says_no_answer_yet_and_a_late_answer_still_lands()
{
    var jobs = new PromptJobs();
    jobs.Sending("t1", T0);
    jobs.Sent("t1", ok: true);
    Assert.Empty(jobs.Expire(T0.AddMinutes(4.9)));
    Assert.Equal(["t1"], jobs.Expire(T0.AddMinutes(5)));
    Assert.Equal(("No answer yet", false), (jobs.Of("t1")!.Text, jobs.Of("t1")!.Lit));
    jobs.Answered(new PromptAnswer("t1", "Late"), T0.AddMinutes(30));
    Assert.Equal(PromptJobState.Done, jobs.Of("t1")!.State);
}

[Fact]
public void A_send_that_fails_says_so()
{
    var jobs = new PromptJobs();
    jobs.Sending("t1", T0);
    jobs.Sent("t1", ok: false);
    Assert.Equal("Couldn't send", jobs.Of("t1")!.Text);
    Assert.Empty(jobs.Expire(T0.AddHours(1)));
}

[Fact]
public void An_answer_with_no_job_is_still_kept()
{
    var jobs = new PromptJobs();
    Assert.Equal(PromptJobState.Done, jobs.Answered(new PromptAnswer("t7", "Hello"), T0).State);
}
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/EchoPanel.Core.Tests --filter "FullyQualifiedName~PromptTests"`
Expected: build errors — `PromptJobs` not defined.

- [ ] **Step 3: Implement as in Interfaces**

- [ ] **Step 4: Run the whole suite**

Run: `dotnet test tests/EchoPanel.Core.Tests`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/EchoPanel.Core/Prompts/PromptJobs.cs tests/EchoPanel.Core.Tests/PromptTests.cs
git commit -m "Prompt jobs: sending, working, done, and no answer yet after five minutes"
```

---

### Task 4: The companion makes the reply script

**Files:**
- Modify: `src/EchoPanel.Core/HomeAssistant/HaApi.cs`
- Modify: `src/EchoPanel.Companion/HomeAssistantLink.cs`
- Modify: `src/EchoPanel.Companion/CompanionHost.cs`
- Test: `tests/EchoPanel.Core.Tests/HomeAssistantTests.cs`

**Interfaces:**
- Consumes: `PromptReply.ScriptId`, `PromptReply.ScriptConfig()` (Task 2); `TileCatalog.Prompts` (Task 1).
- Produces:
  - `HaApi.HasScript(string accessToken, string scriptId, CancellationToken ct = default) : Task<bool>` — `GET api/config/script/config/{scriptId}`; true on 200, false on 404, `HaException` otherwise (the existing `Send` throws on any non-success, so check 404 before it does).
  - `HaApi.SaveScript(string accessToken, string scriptId, JsonObject config, CancellationToken ct = default) : Task` — `POST api/config/script/config/{scriptId}` with the config as JSON.
  - `HomeAssistantLink.EnsureScript(string scriptId, JsonObject config) : Task<bool>` — true if it was created; does nothing (false) when not connected; uses the existing private `Access`.
  - In `CompanionHost`: `Task EnsurePromptScript()` called from `SaveCatalog` and when `HomeAssistant` becomes Connected, only when `Catalog.Prompts.Count > 0`; failures are logged to the companion's status the way other Home Assistant failures are, never thrown.

- [ ] **Step 1: Write the failing tests** with the file's existing `Fake` handler:

```csharp
[Fact]
public async Task A_missing_script_is_found_missing_and_saved_with_its_config()
{
    var seen = new List<(HttpMethod, string, string?)>();
    var fake = new Fake(r =>
    {
        seen.Add((r.Method, r.RequestUri!.AbsolutePath, r.Content?.ReadAsStringAsync().Result));
        return new HttpResponseMessage(r.Method == HttpMethod.Get ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            { Content = new StringContent("{}") };
    });
    var api = new HaApi(new HttpClient(fake), Ha);
    Assert.False(await api.HasScript("token", "echopanel_reply"));
    await api.SaveScript("token", "echopanel_reply", PromptReply.ScriptConfig());
    Assert.Equal("/api/config/script/config/echopanel_reply", seen[1].Item2);
    Assert.Contains("\"echopanel_reply\"", seen[1].Item3);
}

[Fact]
public async Task A_script_that_exists_is_found()
{
    var api = new HaApi(new HttpClient(new Fake(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") })), Ha);
    Assert.True(await api.HasScript("token", "echopanel_reply"));
}
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/EchoPanel.Core.Tests --filter "FullyQualifiedName~HomeAssistantTests"`
Expected: build errors — `HasScript` not defined.

- [ ] **Step 3: Implement `HasScript` and `SaveScript`**, then run the suite: all pass.

- [ ] **Step 4: Implement `EnsureScript` and `EnsurePromptScript` as in Interfaces**

- [ ] **Step 5: Build the companion**

Run: `dotnet build src/EchoPanel.Companion -f net10.0-windows10.0.19041.0`
Expected: Build succeeded, 0 errors. (Close a running debug companion first: it locks its output.)

- [ ] **Step 6: Commit**

```bash
git add src/EchoPanel.Core/HomeAssistant/HaApi.cs src/EchoPanel.Companion/HomeAssistantLink.cs src/EchoPanel.Companion/CompanionHost.cs tests/EchoPanel.Core.Tests/HomeAssistantTests.cs
git commit -m "The companion makes script.echopanel_reply in Home Assistant once a prompt exists"
```

---

### Task 5: Prompts on the companion's Actions page

**Files:**
- Modify: `src/EchoPanel.Companion/ActionsPage.xaml`
- Modify: `src/EchoPanel.Companion/ActionsPage.xaml.cs`

**Interfaces:**
- Consumes: `AddPrompt`, `FindPrompt`, `Replace(PromptDefinition)`, `PromptDefinition.MaxTextLength` (Task 1).
- Produces: UI only.

The page follows the shortcut pattern:
- A `PromptsBranch = "ha.prompts"` branch titled "Prompts" under Home Assistant, after Actions: one leaf per prompt (subtitle: the prompt's first line cut to 40 characters, or "No prompt yet"), and `Adder("+ Prompt", 2, AddPrompt)` where `AddPrompt()` adds "New prompt".
- `Prompt` property (`Catalog.FindPrompt(selectedId)`), `Reveal` opening the branch, `KindLine` "Prompt: the Show asks first, sends this to your OpenClaw agent through Home Assistant, and shows the answer when the agent sends it back".
- A `PromptFields` stack in the XAML: a label "What to ask", a multi-line `Editor` `PromptEntry` (`MaxLength` = `PromptDefinition.MaxTextLength`, about six lines tall, `AutoSize="TextChanges"` off), and a note: "The agent answers by calling the Home Assistant script echopanel_reply, which the companion adds to Home Assistant for you. If the agent can only use what is exposed to Assist, expose that script to it." `OnPromptChanged` saves with `soon: true`, as names do.
- Name, icon and colour use the existing `NameField` and `LooksFields` paths (add `Prompt` to `OnNameChanged`, the accent handler, `OnChooseIcon` and the `LooksFields.IsVisible` / swatch / icon lines). Delete works through the existing `OnDelete` once `TileCatalog.Delete` removes prompts.
- No Test button for a prompt.

- [ ] **Step 1: Make the changes above**

- [ ] **Step 2: Build the companion**

Run: `dotnet build src/EchoPanel.Companion -f net10.0-windows10.0.19041.0`
Expected: Build succeeded, 0 errors.

- [ ] **Step 3: Look at it**

Start the debug companion with the terminal tool, open Actions, add a prompt named "Joke" with the text "Tell me a joke", and screenshot the page. Expected: the branch, the leaf, the editor, the preview tile reading "Tap to run". Check that `script.echopanel_reply` now exists in Home Assistant (Settings → Automations & scenes → Scripts, or `HasScript`), and tell the owner it was created.

- [ ] **Step 4: Commit**

```bash
git add src/EchoPanel.Companion/ActionsPage.xaml src/EchoPanel.Companion/ActionsPage.xaml.cs
git commit -m "The Actions page makes and edits prompts"
```

---

### Task 6: The panel sends prompts and shows answers

**Files:**
- Modify: `src/EchoPanel.Panel/HomeAssistantConnection.cs`
- Modify: `src/EchoPanel.Panel/CompanionLink.cs` (make `PanelId` `internal static`)
- Modify: `src/EchoPanel.UI/TileState.cs`
- Modify: `src/EchoPanel.Panel/ConfirmSheet.cs`
- Create: `src/EchoPanel.Panel/AnswerSheet.cs`
- Modify: `src/EchoPanel.Panel/MainPage.xaml`, `src/EchoPanel.Panel/MainPage.xaml.cs`

**Interfaces:**
- Consumes: `TileDefinition.Prompt` (Task 1); `PromptReply.Message`, `PromptReply.EventType`, `PromptReply.Read`, `PromptAgent.Find`, `PromptAnswer` (Task 2); `PromptJobs`, `PromptJob` (Task 3).
- Produces:
  - `HomeAssistantConnection(string panelId)` constructor; `event Action<PromptAnswer>? PromptAnswered` (main thread); `Task<bool> Ask(string prompt, string tileId)`.
    - In `Follow`, subscribe to `PromptReply.EventType` as well as `state_changed`, and route each event by its `event_type`: `PromptReply.Read(e, panelId)` for replies.
    - `Ask`: false without a socket. Finds the agent once per connection with `config/entity_registry/list` → `PromptAgent.Find` (fallback on any error), then `CallService("conversation.process", null, { agent_id, text = PromptReply.Message(prompt, panelId, tileId) })`. `HaException` whose message is the socket's own timeout ("didn't answer in time") counts as **sent** (true); any other `HaException` is false. Logs like `Run` does.
  - `TileState.ShowJob(string? text, bool lit)` — sets `LiveText` and `IsOn`; `ShowJob(null, false)` forgets.
  - `ConfirmSheet.Open` asks `Send “{prompt}”?` for a tile with `Definition.Prompt`, the prompt cut to 80 characters with "…", and the yes button reads "Send".
  - `AnswerSheet : ContentView` — a card over the dimmed page, as `ConfirmSheet` is drawn: the tile's label, the answer (scrollable, word-wrapped), the time it came (`HH:mm`), and a Dismiss button. `void Show(string title, string message, DateTime at)`; answers that come while one is open queue and show in turn on Dismiss. It never closes on its own. `event Action<string>? Dismissed` carries the tile id.
  - `MainPage`:
    - `PromptJobs jobs`; on `Confirmed` for a tile with `Prompt` → `jobs.Sending`, show, `jobs.Sent(id, await homeAssistant.Ask(prompt, id))`, show.
    - On `TileConfirm` for a prompt tile whose job is Done → open its answer in `AnswerSheet` instead of asking, then `jobs.Seen`.
    - `PromptAnswered` → `jobs.Answered`, show the tile, open `AnswerSheet` with the tile's label (or "Answer" if no tile has that id).
    - `Dismissed` → `jobs.Seen` for a Done job and show the tile.
    - The existing 30 s timer also runs `jobs.Expire(DateTime.UtcNow)` and shows the tiles it returns.
    - `ShowStates()` re-applies `jobs.Of(tile.Id)` to every prompt tile (`ShowJob(job?.Text, job?.Lit == true)`), so a pushed layout keeps job states.

- [ ] **Step 1: Make the changes above**

- [ ] **Step 2: Build the panel for the emulator, and run the core tests**

Run: `dotnet build src/EchoPanel.Panel -f net10.0-android -p:ForEmulator=true` then `dotnet test tests/EchoPanel.Core.Tests`
Expected: Build succeeded, 0 errors; all tests pass.

- [ ] **Step 3: Deploy to the emulator and look**

Run `./emulator.ps1` (no say-so needed for the emulator). With the debug companion running and paired, put the "Joke" prompt on a page in the debug companion's Layout and save. Screenshot the emulator: the tile reads "Tap to run".

- [ ] **Step 4: Commit**

```bash
git add src/EchoPanel.Panel src/EchoPanel.UI/TileState.cs
git commit -m "The panel sends a prompt after a yes and shows the agent's answer when it comes"
```

---

### Task 7: Try it end to end, and the docs

**Files:**
- Modify: `docs/features.md` (a "Prompts" subsection under "What a tile can do", and one line in "The companion → Actions and widgets")
- Modify: `.claude/skills/echopanel/references/codebase.md` (the `Prompts/` folder in the Core map; `AnswerSheet.cs` in the panel map)

- [ ] **Step 1: Ask the owner for a test tap**

Ask: "May I tap the Joke prompt on the emulator? It sends 'Tell me a joke' to the agent." Wait for a yes.

- [ ] **Step 2: Tap it and watch**

Tap the tile in the emulator, answer Send. Expected, in order: the tile reads "Sending…" then "Working…"; `adb -s emulator-5554 logcat -s EchoPanel:I` shows the `conversation.process` call; within a minute the answer card opens with a joke and the tile reads "Answer ready"; Dismiss returns the tile to "Tap to run". If no answer arrives, check whether the agent can see `script.echopanel_reply` (exposure) before changing code, and report what was found.

- [ ] **Step 3: Write the docs**, user-facing and plain, with no names or addresses: what a prompt does, that the Show asks first, that the answer comes back through the `echopanel_reply` script which the companion adds, the five-minute "No answer yet", and that an answer sent while the Show is offline is lost.

- [ ] **Step 4: Run the privacy check over the branch**

Run the privacy grep from the project's skill over every file the branch changes or adds: the owner's and the agent's names, LAN addresses and host names. Test fixtures that predate the branch don't count.
Expected: `clean`.

- [ ] **Step 5: Commit**

```bash
git add docs/features.md .claude/skills/echopanel/references/codebase.md docs/superpowers
git commit -m "Docs for prompt tiles; the design and plan"
```
