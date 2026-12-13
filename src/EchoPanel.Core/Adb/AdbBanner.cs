namespace EchoPanel.Core.Adb;

/// <summary>
/// What a device says about itself in its CNXN: <c>device::ro.product.name=…;ro.product.model=…;ro.product.device=…;features=…</c>.
/// </summary>
public static class AdbBanner
{
    /// <summary>The <c>key=value</c> pairs after <c>::</c>; empty when there are none or it isn't a banner.</summary>
    public static IReadOnlyDictionary<string, string> Parse(string banner)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        var start = banner.IndexOf("::", StringComparison.Ordinal);
        if (start < 0) return properties;
        foreach (var part in banner[(start + 2)..].TrimEnd('\0').Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = part.IndexOf('=');
            if (equals > 0) properties[part[..equals]] = part[(equals + 1)..];
        }
        return properties;
    }
}

/// <summary>
/// What a quiet probe learned: whether the device already allows this PC, and if so what it said about
/// itself (its banner's properties; empty when it doesn't).
/// </summary>
public sealed record AdbProbeResult(bool Allowed, IReadOnlyDictionary<string, string> Properties);
