namespace EchoPanel.Core.Link;

/// <summary>
/// When a paired Show stops expecting its PC back. A PC that's been out of reach for
/// <see cref="LostAfter"/> may simply be asleep, or its companion may have been reinstalled and no
/// longer know this Show; the Show then says it can't find it, and offers to pair with another PC.
/// </summary>
public sealed class LinkWatch
{
    public static readonly TimeSpan LostAfter = TimeSpan.FromMinutes(2);

    DateTimeOffset? since;

    /// <summary>The PC answered.</summary>
    public void Connected() => since = null;

    /// <summary>The PC didn't answer, or wasn't found; the first time counts until it answers again.</summary>
    public void Disconnected(DateTimeOffset now) => since ??= now;

    /// <summary>Not paired any more, so nothing to wait for.</summary>
    public void Reset() => since = null;

    public bool IsLost(DateTimeOffset now) => since is { } s && now - s >= LostAfter;

    /// <summary>The Show's status line: its own name, or that it can't find its PC.</summary>
    public static string Status(string panelName, string? companionName, bool lost) =>
        lost ? $"Can't find {companionName ?? "your PC"}" : panelName;
}
