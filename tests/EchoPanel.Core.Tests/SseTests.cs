using System.Text;
using EchoPanel.Core.Link;

namespace EchoPanel.Core.Tests;

/// <summary>The parser against the edges of the WHATWG event-stream format, not just what we send.</summary>
public class SseTests
{
    static List<SseEvent> Parse(string wire)
    {
        // StreamReader is what reads the stream on the panel; it splits on CRLF, LF and CR alike.
        using var reader = new StringReader(wire);
        var parser = new SseParser();
        var events = new List<SseEvent>();
        while (reader.ReadLine() is { } line)
            if (parser.Line(line) is { } e) events.Add(e);
        return events;
    }

    [Fact]
    public void Frame_round_trips_through_the_parser()
    {
        var events = Parse(SseParser.Frame("layout", "{\"a\":1}") + SseParser.Frame("layout", "two\nlines"));
        Assert.Equal([new SseEvent("layout", "{\"a\":1}"), new SseEvent("layout", "two\nlines")], events);
    }

    [Fact]
    public void Space_after_the_colon_is_optional_and_only_one_is_removed()
    {
        Assert.Equal("x", Parse("data:x\n\n")[0].Data);
        Assert.Equal(" x", Parse("data:  x\n\n")[0].Data);
    }

    [Fact]
    public void Data_lines_join_with_line_feeds()
    {
        Assert.Equal("a\n\nb", Parse("data: a\ndata\ndata: b\n\n")[0].Data);
    }

    [Fact]
    public void Comments_and_unknown_fields_are_ignored()
    {
        var events = Parse(": ping\n\nid: 7\nretry: 100\nfoo: bar\nevent: layout\ndata: x\n\n");
        Assert.Equal([new SseEvent("layout", "x")], events);
    }

    [Fact]
    public void An_event_with_no_data_is_not_dispatched_and_its_type_does_not_leak()
    {
        var events = Parse("event: layout\n\ndata: x\n\n");
        Assert.Equal([new SseEvent("message", "x")], events);
    }

    [Fact]
    public void Any_line_ending_works()
    {
        var events = Parse("event: layout\r\ndata: a\r\n\r\nevent: layout\rdata: b\r\r");
        Assert.Equal(["a", "b"], events.Select(e => e.Data));
    }

    [Fact]
    public void An_unfinished_event_at_the_end_is_not_dispatched()
    {
        Assert.Empty(Parse("event: layout\ndata: x\n"));
    }

    [Fact]
    public void Utf8_survives()
    {
        var layout = SampleLayout.Create() with { Pages = [new PageDefinition { Id = "p", Title = "Café · 21°" }] };
        var wire = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(SseParser.Frame("layout", LayoutJson.Serialize(layout))));
        Assert.Equal("Café · 21°", LayoutJson.Deserialize(Parse(wire)[0].Data).Pages[0].Title);
    }
}
