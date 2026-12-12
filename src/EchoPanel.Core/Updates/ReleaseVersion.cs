using System.Globalization;
using System.Text.RegularExpressions;

namespace EchoPanel.Core.Updates;

/// <summary>
/// A release of EchoPanel: <c>1.0.&lt;build&gt;</c>, where the build number is the commit count of the
/// release's commit, shared by the Show app (as its Android versionCode) and the companion.
/// Releases are tagged <c>v1.0.&lt;build&gt;</c>.
/// </summary>
public readonly partial record struct ReleaseVersion(int Build) : IComparable<ReleaseVersion>
{
    /// <summary>Reads <c>1.0.57</c>, <c>v1.0.57</c> or <c>1.0.57+&lt;anything&gt;</c> (an informational version).</summary>
    public static bool TryParse(string? text, out ReleaseVersion version)
    {
        version = default;
        if (text is null) return false;
        var m = Pattern().Match(text);
        if (!m.Success || !int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var build)) return false;
        version = new ReleaseVersion(build);
        return true;
    }

    /// <summary>The release's git tag, <c>v1.0.57</c>.</summary>
    public string Tag => "v" + ToString();

    public override string ToString() => $"1.0.{Build}";

    public int CompareTo(ReleaseVersion other) => Build.CompareTo(other.Build);
    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.Build < b.Build;
    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.Build > b.Build;
    public static bool operator <=(ReleaseVersion a, ReleaseVersion b) => a.Build <= b.Build;
    public static bool operator >=(ReleaseVersion a, ReleaseVersion b) => a.Build >= b.Build;

    [GeneratedRegex(@"^v?1\.0\.([0-9]{1,9})(\+.*)?$")]
    private static partial Regex Pattern();
}
