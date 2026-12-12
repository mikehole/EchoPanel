namespace EchoPanel.Core.Updates;

public enum ShowAction
{
    /// <summary>The Show has this build or a newer one: never install an older build over a newer one.</summary>
    UpToDate,
    Install,
    /// <summary>There is no release of the target version to install from.</summary>
    NoRelease,
    /// <summary>The Show's app was signed with another key; only an uninstall would get past it, which the companion never does.</summary>
    SignatureMismatch,
}

/// <summary>What the companion does with one Show, and which of a release's Show apps it needs.</summary>
public static class ShowUpdatePlan
{
    public const string ArmAsset = "EchoPanel-Show-arm.apk";
    public const string X64Asset = "EchoPanel-Show-x64.apk";

    /// <summary>
    /// Whether to try a Show at all. One whose app was signed elsewhere is never tried automatically (only an
    /// uninstall would get past it), but Update pressed by hand tries it again: a release key put right since,
    /// or the app reinstalled by hand, would let it through.
    /// </summary>
    public static bool WorthTrying(bool signedElsewhere, bool byHand) => byHand || !signedElsewhere;

    public static ShowAction Decide(ReleaseVersion target, bool releaseExists, int? installedVersionCode, string? abi, bool hadSignatureMismatch)
    {
        if (hadSignatureMismatch) return ShowAction.SignatureMismatch;
        if (installedVersionCode is { } installed && installed >= target.Build) return ShowAction.UpToDate;
        return releaseExists ? ShowAction.Install : ShowAction.NoRelease;
    }

    /// <summary>
    /// The release asset for a Show's processor: the x86_64 build for an emulator, otherwise the 32-bit
    /// ARM build, which the Echo Show 5 needs (its kernel is 64-bit, its userspace 32-bit) and any ARM
    /// device can run.
    /// </summary>
    public static string AssetFor(string? abi) => abi?.Trim() == "x86_64" ? X64Asset : ArmAsset;
}
