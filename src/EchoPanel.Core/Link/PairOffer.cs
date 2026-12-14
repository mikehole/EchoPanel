using System.Text.RegularExpressions;

namespace EchoPanel.Core.Link;

public enum PairOfferStep { Ignore, PairNow, Ask }

/// <summary>
/// A companion asking a Show to pair with it, sent over adb by Add a Show after it installs or
/// updates EchoPanel on a Show that isn't paired with it:
/// <c>am start -n com.mikehole.echopanel/com.mikehole.echopanel.MainActivity --es echopanel.pair &lt;companion id&gt;</c>.
/// The pairing itself still needs its code approved at the PC.
/// </summary>
public static partial class PairOffer
{
    public const string Extra = "echopanel.pair";

    /// <summary>A companion's id, as it advertises it (<c>Guid.ToString("N")</c>), and nothing else.</summary>
    public static bool IsCompanionId(string? id) => id is not null && CompanionId().IsMatch(id);

    /// <summary>
    /// Already paired with it, or in the middle of pairing (Install pressed twice, or a PC already
    /// tapped on the Show): nothing to do, so a code being checked isn't replaced. Not paired: pair
    /// straight away. Paired with another PC: ask on the Show first, as pairing replaces that one.
    /// </summary>
    public static PairOfferStep Decide(string offeredId, string? pairedId, bool pairing = false) =>
        pairedId == offeredId || pairing ? PairOfferStep.Ignore
        : string.IsNullOrEmpty(pairedId) ? PairOfferStep.PairNow
        : PairOfferStep.Ask;

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex CompanionId();
}
