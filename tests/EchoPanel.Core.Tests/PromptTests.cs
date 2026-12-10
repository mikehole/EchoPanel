using System.Text.Json;
using EchoPanel.Core.Prompts;

namespace EchoPanel.Core.Tests;

public sealed class PromptTests
{
    // ---- The message and the reply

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
}
