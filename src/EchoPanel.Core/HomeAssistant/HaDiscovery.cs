namespace EchoPanel.Core.HomeAssistant;

/// <summary>A Home Assistant that announced itself on the network.</summary>
/// <param name="SchemeKnown">
/// False when the address is only the host and port the announcement points at, with http guessed:
/// Home Assistant sends empty URLs when none are configured, and may well serve HTTPS.
/// </param>
public sealed record FoundHomeAssistant(string Name, Uri Address, string? Version, bool SchemeKnown = true);

/// <summary>
/// Home Assistant announces itself over zeroconf as <see cref="ServiceType"/>, with TXT keys that
/// include location_name, version, and the URLs it is set up to be reached at (internal_url,
/// base_url). Its own internal URL is preferred to the host and port the announcement points at,
/// because a certificate names the host in that URL and not the bare address.
/// </summary>
public static class HaDiscovery
{
    public const string ServiceType = "_home-assistant._tcp.local";

    public static IReadOnlyList<FoundHomeAssistant> From(IEnumerable<DnsRecord> records)
    {
        var all = records.ToList();
        var found = new List<FoundHomeAssistant>();
        var instances = all.OfType<PtrRecord>()
            .Where(p => Same(p.Name, ServiceType))
            .Select(p => p.Target)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var instance in instances)
        {
            var txt = all.OfType<TxtRecord>().FirstOrDefault(t => Same(t.Name, instance))?.Values
                      ?? new Dictionary<string, string>();
            var srv = all.OfType<SrvRecord>().FirstOrDefault(s => Same(s.Name, instance));

            Uri? address = null;
            var schemeKnown = true;
            foreach (var key in new[] { "internal_url", "base_url" })
                if (txt.TryGetValue(key, out var url) && HaAddress.TryParse(url, out var parsed, out _))
                {
                    address = parsed;
                    break;
                }
            if (address is null && srv is not null)
            {
                var host = all.OfType<AddressRecord>().FirstOrDefault(a => Same(a.Name, srv.Target))?.Address.ToString()
                           ?? srv.Target.TrimEnd('.');
                if (HaAddress.TryParse($"{(host.Contains(':') ? $"[{host}]" : host)}:{srv.Port}", out var parsed, out _))
                {
                    address = parsed;
                    schemeKnown = false;
                }
            }
            if (address is null || found.Any(f => f.Address == address)) continue;

            var name = txt.GetValueOrDefault("location_name") is { Length: > 0 } location
                ? location
                : instance.Split('.')[0];
            found.Add(new FoundHomeAssistant(name, address, txt.GetValueOrDefault("version"), schemeKnown));
        }
        return found;
    }

    static bool Same(string a, string b) => string.Equals(a.TrimEnd('.'), b.TrimEnd('.'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Asks the network and waits <paramref name="listen"/> for answers, then, for each address whose
    /// scheme was guessed, finds the one that answers (<see cref="HaProbe"/>).
    /// </summary>
    public static async Task<IReadOnlyList<FoundHomeAssistant>> FindAsync(TimeSpan listen, CancellationToken ct = default)
    {
        var found = From(await Mdns.AskAsync(ServiceType, listen, ct));
        return await Task.WhenAll(found.Select(async f =>
            f.SchemeKnown || await HaProbe.FindAsync(f.Address.Host, f.Address.Port, ct) is not { } answers
                ? f
                : f with { Address = answers, SchemeKnown = true }));
    }
}
