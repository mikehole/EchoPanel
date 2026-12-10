using System.Text.Json;
using EchoPanel.Core.Prompts;

namespace EchoPanel.Core.Tests;

public sealed class PromptTests
{
    // ---- The message and the reply

    [Fact]
    public void The_message_is_the_prompt_verbatim_then_how_to_reply()
    {
        var text = PromptReply.Message("Say \"hi\"\nthen {{ stop }}", "p1", "t9", "Kitchen Show");
        Assert.StartsWith("Say \"hi\"\nthen {{ stop }}\n\n", text);
        Assert.Contains("script.echopanel_reply with panel \"p1\", tile \"t9\"", text);
    }

    [Fact]
    public void The_message_asks_for_the_result_as_an_announcement_on_the_Show_too()
    {
        var text = PromptReply.Message("Tell me a joke", "p1", "t9", "Kitchen Show");
        Assert.Contains("assist_satellite.announce", text);
        Assert.Contains("\"Kitchen Show\"", text);
        Assert.True(text.IndexOf("assist_satellite.announce") > text.IndexOf("script.echopanel_reply"));
    }

    [Theory]
    // Home Assistant reads a rendered template back as a Python literal, so an answer shaped like a list or a
    // dict arrives as JSON: still an answer, shown as text.
    [InlineData("""["Pasta","Curry"]""", "Pasta\nCurry")]
    [InlineData("""{"a":1}""", """{"a":1}""")]
    [InlineData("""[1,true]""", "1\ntrue")]
    public void An_answer_that_arrives_as_a_list_or_object_is_still_shown(string message, string shown)
    {
        using var doc = JsonDocument.Parse("""{"event_type":"echopanel_reply","data":{"panel":"p1","tile":"t9","message":""" + message + "}}");
        Assert.Equal(new PromptAnswer("t9", shown), PromptReply.Read(doc.RootElement, "p1"));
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
    [InlineData("""{"event_type":"echopanel_reply","data":{"panel":"p1","tile":"t9","message":null}}""")]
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

    // ---- Job states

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
        Assert.Equal(T0.AddSeconds(20), jobs.Of("t1")!.AnsweredAt);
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
}
