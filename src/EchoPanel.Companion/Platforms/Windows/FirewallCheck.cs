namespace EchoPanel.Companion.Platforms.Windows;

public enum FirewallVerdict { Unknown, Off, Open, PublicNetwork, Closed }

/// <summary>
/// Whether Windows Firewall lets a Show reach the companion's port on the network the PC is on now,
/// read from the firewall's own rules (HNetCfg.FwPolicy2, which needs no admin rights to read). A
/// rule may scope itself in ways this doesn't follow (addresses, interfaces), so it is a guide: a
/// Show that is connected is the proof.
/// </summary>
public static class FirewallCheck
{
    const int Inbound = 1, Allow = 1, Tcp = 6, AnyProtocol = 256;
    static readonly int[] Profiles = [1, 2, 4]; // domain, private, public
    const int PublicProfile = 4;

    public static (FirewallVerdict Verdict, string? Problem) Check(int port)
    {
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type) return (FirewallVerdict.Unknown, null);
            dynamic policy = Activator.CreateInstance(type)!;
            int current = policy.CurrentProfileTypes;

            var active = 0;
            foreach (var profile in Profiles)
                if ((current & profile) != 0 && (bool)policy.FirewallEnabled[profile]) active |= profile;
            if (active == 0) return (FirewallVerdict.Off, null);

            var exe = Environment.ProcessPath ?? "";
            int allowed = 0, blocked = 0;
            foreach (dynamic rule in policy.Rules)
            {
                try
                {
                    if (!(bool)rule.Enabled || (int)rule.Direction != Inbound) continue;
                    if (!string.IsNullOrEmpty((string?)rule.serviceName)) continue;
                    int protocol = rule.Protocol;
                    if (protocol != Tcp && protocol != AnyProtocol) continue;
                    string? app = rule.ApplicationName;
                    if (!string.IsNullOrEmpty(app) &&
                        !string.Equals(Environment.ExpandEnvironmentVariables(app), exe, StringComparison.OrdinalIgnoreCase)) continue;
                    if (protocol == Tcp && !Covers((string?)rule.LocalPorts, port)) continue;
                    // Rules for one user account or app package (a sandbox's, say) aren't the companion's.
                    if (!string.IsNullOrEmpty((string?)rule.LocalUserAuthorizedList) ||
                        !string.IsNullOrEmpty((string?)rule.LocalAppPackageId)) continue;
                    int profiles = rule.Profiles;
                    if ((int)rule.Action == Allow) allowed |= profiles; else blocked |= profiles;
                }
                catch (Exception e) when (e is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or System.Runtime.InteropServices.COMException)
                {
                    // A rule of a kind this doesn't read: it can't be ours.
                }
            }

            // A block rule beats an allow rule on the same network.
            if ((blocked & active) != 0)
                return (FirewallVerdict.Closed,
                    "A Windows Firewall rule blocks EchoPanel Companion on this network, so Shows can't reach it. " +
                    "Remove the rule in Windows Defender Firewall, Advanced settings, Inbound Rules.");
            if ((allowed & active) == active) return (FirewallVerdict.Open, null);
            if ((active & PublicProfile) != 0 && allowed != 0)
                return (FirewallVerdict.PublicNetwork,
                    "This network is set to Public, so Windows Firewall keeps the Shows out. " +
                    "Set it to Private in Settings, Network & internet.");
            return (FirewallVerdict.Closed,
                $"Windows Firewall has no rule letting Shows in. Allow TCP port {port} in on private networks.");
        }
        catch (Exception e) when (e is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or System.Runtime.InteropServices.COMException
                                       or InvalidCastException or UnauthorizedAccessException)
        {
            return (FirewallVerdict.Unknown, null);
        }
    }

    /// <summary>Whether a rule's local ports ("*", "80,443", "5000-6000", or a keyword such as "RPC") include a port.</summary>
    public static bool Covers(string? ports, int port)
    {
        if (string.IsNullOrWhiteSpace(ports) || ports.Trim() == "*") return true;
        foreach (var part in ports.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = part.IndexOf('-');
            if (dash < 0)
            {
                if (int.TryParse(part, out var single) && single == port) return true;
            }
            else if (int.TryParse(part[..dash], out var from) && int.TryParse(part[(dash + 1)..], out var to) && from <= port && port <= to)
                return true;
        }
        return false;
    }
}
