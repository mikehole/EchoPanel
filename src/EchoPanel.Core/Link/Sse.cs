using System.Text;

namespace EchoPanel.Core.Link;

public sealed record SseEvent(string Event, string Data);

/// <summary>
/// Reads a server-sent event stream line by line, as the WHATWG HTML standard's "event stream
/// interpretation" says: a blank line dispatches; a line starting with a colon is a comment;
/// "field: value" with one optional space after the colon; several data lines join with a line
/// feed; an event with no data is not dispatched; "id" and "retry" are not used here and ignored.
/// Line endings (CRLF, LF or CR) are the line reader's business: StreamReader.ReadLine takes all three.
/// </summary>
public sealed class SseParser
{
    string eventType = "";
    readonly StringBuilder data = new();
    bool hasData;

    public SseEvent? Line(string line)
    {
        if (line.Length == 0)
        {
            if (!hasData) { eventType = ""; return null; }
            var e = new SseEvent(eventType.Length == 0 ? "message" : eventType, data.ToString());
            eventType = "";
            data.Clear();
            hasData = false;
            return e;
        }
        if (line[0] == ':') return null;

        var colon = line.IndexOf(':');
        var field = colon < 0 ? line : line[..colon];
        var value = colon < 0 ? "" : line[(colon + 1)..];
        if (value.StartsWith(' ')) value = value[1..];

        switch (field)
        {
            case "event":
                eventType = value;
                break;
            case "data":
                if (hasData) data.Append('\n');
                data.Append(value);
                hasData = true;
                break;
        }
        return null;
    }

    /// <summary>One event as it goes on the wire; a value with line feeds becomes several data lines.</summary>
    public static string Frame(string eventType, string value)
    {
        var sb = new StringBuilder("event: ").Append(eventType).Append('\n');
        foreach (var line in value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            sb.Append("data: ").Append(line).Append('\n');
        return sb.Append('\n').ToString();
    }

    public const string PingFrame = ": ping\n\n";
}
