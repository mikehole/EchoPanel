using System.Globalization;

namespace EchoPanel.Core.Updates;

/// <summary>The companion's line about its own updates, beside its Check for updates button.</summary>
public static class UpdateCheck
{
    /// <param name="checkedAt">When the last check finished, in local time; null before the first.</param>
    /// <param name="failed">Why the last check failed, or null.</param>
    public static string Line(ReleaseVersion current, ReleaseVersion? available, DateTime? checkedAt, bool checking, string? failed)
    {
        var start = $"This is EchoPanel {current}";
        if (checking) return $"{start}. Checking for updates…";
        if (checkedAt is not { } at) return $"{start}. Not checked for updates yet.";
        var time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (failed is not null) return $"{start}. Couldn't check for updates at {time}: {failed}";
        return available is { } newer
            ? $"{start}. EchoPanel {newer} is available: Update, above."
            : $"{start}, the newest. Checked at {time}.";
    }
}
