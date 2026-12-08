using System.Text.RegularExpressions;

namespace EchoPanel.Core.Zoom;

/// <summary>
/// A Zoom meeting to join, read from what someone pasted: an invitation link such as
/// https://us02web.zoom.us/j/85012345678?pwd=AbC.1, a zoommtg:// link, or a bare meeting ID.
/// The passcode in a link's pwd parameter is Zoom's encoded form of it, which the app takes as is.
/// </summary>
public sealed partial record ZoomMeeting(string Host, string Id, string? Passcode)
{
    /// <summary>Opens the meeting in the Zoom app, passcode and all, without a browser in between.</summary>
    public Uri JoinUri => new(
        $"zoommtg://{Host}/join?action=join&confno={Id}" + (Passcode is { } pwd ? "&pwd=" + Uri.EscapeDataString(pwd) : ""));

    /// <summary>The meeting ID as Zoom writes it: 123 4567 8901.</summary>
    public string DisplayId => Id.Length switch
    {
        9 => $"{Id[..3]} {Id[3..6]} {Id[6..]}",
        10 => $"{Id[..3]} {Id[3..6]} {Id[6..]}",
        _ => $"{Id[..3]} {Id[3..7]} {Id[7..]}",
    };

    /// <summary>The meeting in <paramref name="text"/>, or null with why not.</summary>
    public static ZoomMeeting? Parse(string? text, out string? problem)
    {
        problem = null;
        var s = (text ?? "").Trim();
        if (s.Length == 0) { problem = "Paste the meeting's Zoom link."; return null; }

        // A bare meeting ID, written however Zoom or a person spaced it.
        var digits = DigitsOnly().Replace(s, "");
        if (BareId().IsMatch(s))
        {
            if (digits.Length is < 9 or > 11) { problem = "A Zoom meeting ID has 9 to 11 digits."; return null; }
            return new ZoomMeeting("zoom.us", digits, null);
        }

        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) { problem = "That isn't a link."; return null; }
        var host = uri.IdnHost.ToLowerInvariant();
        if (!IsZoomHost(host)) { problem = "That isn't a Zoom link."; return null; }

        string? id, pwd = Query(uri, "pwd");
        switch (uri.Scheme.ToLowerInvariant())
        {
            case "https" or "http":
                var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 && parts[0].Equals("my", StringComparison.OrdinalIgnoreCase))
                {
                    problem = "Personal links (zoom.us/my/…) can't be joined directly: use the link with the meeting ID in it.";
                    return null;
                }
                // /j/ joins a meeting, /w/ a webinar, /s/ is the host's start link.
                id = parts.Length >= 2 && parts[0].ToLowerInvariant() is "j" or "w" or "s" ? parts[1] : null;
                break;
            case "zoommtg" or "zoomus":
                id = Query(uri, "confno");
                break;
            default:
                problem = "That isn't a Zoom link.";
                return null;
        }

        if (id is null || !AllDigits().IsMatch(id)) { problem = "That Zoom link has no meeting ID in it."; return null; }
        if (id.Length is < 9 or > 11) { problem = "A Zoom meeting ID has 9 to 11 digits."; return null; }
        return new ZoomMeeting(host, id, string.IsNullOrEmpty(pwd) ? null : pwd);
    }

    /// <summary>zoom.us or zoomgov.com, or a name under either: never one that only ends in the same letters.</summary>
    static bool IsZoomHost(string host) =>
        host is "zoom.us" or "zoomgov.com" || host.EndsWith(".zoom.us", StringComparison.Ordinal) || host.EndsWith(".zoomgov.com", StringComparison.Ordinal);

    static string? Query(Uri uri, string name)
    {
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = eq < 0 ? pair : pair[..eq];
            if (key.Equals(name, StringComparison.OrdinalIgnoreCase))
                return eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
        }
        return null;
    }

    [GeneratedRegex(@"^[0-9][0-9 \-]*$")] private static partial Regex BareId();
    [GeneratedRegex(@"[^0-9]")] private static partial Regex DigitsOnly();
    [GeneratedRegex(@"^[0-9]+$")] private static partial Regex AllDigits();
}
