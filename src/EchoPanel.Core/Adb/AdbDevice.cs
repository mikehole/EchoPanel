using System.Text.RegularExpressions;

namespace EchoPanel.Core.Adb;

/// <summary>
/// Everything the companion may do on a Show over adb, and nothing else: read a property, the installed
/// version and who signed it, install over the app (<c>-r</c>, keeping its data), read, set and start the
/// home activity, and uninstall. An uninstall loses the Show's pairing and Home Assistant access, so the
/// companion uses it only for Add a Show's <b>Replace it</b>, after the person has agreed to exactly that.
/// There is deliberately no clear, downgrade or file removal. Names that reach a shell are checked against
/// strict patterns first, so nothing can be appended to a command.
/// </summary>
public sealed partial class AdbDevice(AdbConnection connection)
{
    public const string Package = "com.mikehole.echopanel";
    public const string MainActivity = "com.mikehole.echopanel/com.mikehole.echopanel.MainActivity";

    public Task<string> GetPropertyAsync(string name, CancellationToken ct)
    {
        Check(PropertyName(), name, nameof(name));
        return RunAsync($"shell:getprop {name}", ct);
    }

    /// <summary>The package's versionCode, or null when it isn't installed.</summary>
    public async Task<int?> GetInstalledVersionCodeAsync(string package, CancellationToken ct)
    {
        Check(PackageName(), package, nameof(package));
        var m = VersionCode().Match(await connection.RunAsync($"shell:dumpsys package {package}", ct));
        return m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Who signed the installed package, as Android prints it (see <see cref="ApkSigner"/>), or null when it
    /// isn't installed. Android drops leading zeros, so this is compared as a number.
    /// </summary>
    public async Task<uint?> GetInstalledSignerAsync(string package, CancellationToken ct)
    {
        Check(PackageName(), package, nameof(package));
        var m = Signer().Match(await connection.RunAsync($"shell:dumpsys package {package}", ct));
        return m.Success ? uint.Parse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Removes the package and its data: only for Replace, once the person has agreed. True when Android
    /// says it's done.
    /// </summary>
    public async Task<bool> UninstallAsync(string package, CancellationToken ct)
    {
        Check(PackageName(), package, nameof(package));
        var output = await RunAsync($"shell:pm uninstall {package}", ct);
        return output.Split('\n').Any(line => line.Trim() == "Success");
    }

    /// <summary>
    /// Installs <paramref name="length"/> bytes of APK over the installed app, keeping its data. A lost
    /// connection is a failed install: nothing else is sent.
    /// </summary>
    public async Task<InstallResult> InstallAsync(Stream apk, long length, CancellationToken ct)
    {
        string output;
        try { output = (await connection.RunWithInputAsync($"exec:cmd package install -r -S {length}", apk, length, ct)).Trim(); }
        catch (IOException e) { return new InstallResult(InstallOutcome.Failed, e.Message); }

        if (output.Split('\n').Any(line => line.Trim() == "Success")) return new InstallResult(InstallOutcome.Installed, output);
        // Signed with another key than the app on the Show: only an uninstall would get past it, which this never does.
        if (output.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE", StringComparison.Ordinal) ||
            output.Contains("INSTALL_FAILED_SHARED_USER_INCOMPATIBLE", StringComparison.Ordinal))
            return new InstallResult(InstallOutcome.SignatureMismatch, output);
        return new InstallResult(InstallOutcome.Failed, output.Length > 0 ? output : "The Show said nothing about the install.");
    }

    /// <summary>The activity Home opens, as <c>package/.Activity</c>, or null when Android would ask.</summary>
    public async Task<string?> GetHomeActivityAsync(CancellationToken ct)
    {
        var output = await RunAsync("shell:cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.HOME", ct);
        var last = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return last is not null && ComponentName().IsMatch(last) ? last : null;
    }

    public Task SetHomeActivityAsync(string component, CancellationToken ct)
    {
        Check(ComponentName(), component, nameof(component));
        return RunAsync($"shell:cmd package set-home-activity {component}", ct);
    }

    public Task StartActivityAsync(string component, CancellationToken ct)
    {
        Check(ComponentName(), component, nameof(component));
        return RunAsync($"shell:am start -n {component}", ct);
    }

    /// <summary>Opens EchoPanel and asks it to pair with the companion <paramref name="companionId"/> (<see cref="Link.PairOffer"/>).</summary>
    public Task OfferPairingAsync(string companionId, CancellationToken ct)
    {
        if (!Link.PairOffer.IsCompanionId(companionId))
            throw new ArgumentException($"'{companionId}' isn't a companion id.", nameof(companionId));
        return RunAsync($"shell:am start -n {MainActivity} --es {Link.PairOffer.Extra} {companionId}", ct);
    }

    async Task<string> RunAsync(string service, CancellationToken ct) => (await connection.RunAsync(service, ct)).Trim();

    static void Check(Regex pattern, string value, string name)
    {
        if (!pattern.IsMatch(value)) throw new ArgumentException($"'{value}' isn't a name the companion sends to a Show.", name);
    }

    [GeneratedRegex(@"^[a-z0-9._]+$")]
    private static partial Regex PropertyName();

    [GeneratedRegex(@"^[A-Za-z0-9_.]+$")]
    private static partial Regex PackageName();

    [GeneratedRegex(@"^[A-Za-z0-9_.]+/[A-Za-z0-9_.$]+$")]
    private static partial Regex ComponentName();

    [GeneratedRegex(@"versionCode=(\d{1,9})")]
    private static partial Regex VersionCode();

    [GeneratedRegex(@"signatures:\[([0-9a-f]{1,8})")]
    private static partial Regex Signer();
}

public enum InstallOutcome { Installed, SignatureMismatch, Failed }

/// <summary>How an install went, with Android's own words in <see cref="Message"/>.</summary>
public sealed record InstallResult(InstallOutcome Outcome, string Message);
