using EchoPanel.Core.Updates;

namespace EchoPanel.Core.Tests;

public sealed class UpdatesTests
{
    [Theory]
    [InlineData("1.0.57", 57)]
    [InlineData("v1.0.57", 57)]
    [InlineData("1.0.57+9f86d08", 57)]
    public void Parses_release_versions(string text, int build)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var v));
        Assert.Equal(build, v.Build);
    }

    [Theory]
    [InlineData("2.0.1")]
    [InlineData("1.0")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("v1.0.x")]
    public void Refuses_anything_else(string? text) => Assert.False(ReleaseVersion.TryParse(text, out _));

    [Fact]
    public void Compares_by_build_and_prints_tag()
    {
        Assert.True(new ReleaseVersion(58) > new ReleaseVersion(57));
        Assert.Equal("v1.0.57", new ReleaseVersion(57).Tag);
        Assert.Equal("1.0.57", new ReleaseVersion(57).ToString());
    }

    // LegacyInstall: the companion install-companion.ps1 used to copy into %LOCALAPPDATA%\Programs.

    sealed class TempTree : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("echopanel-legacy-").FullName;
        public string Programs => Path.Combine(Root, "Programs", "EchoPanel Companion");
        public string Shortcut => Path.Combine(Root, "Start Menu", "EchoPanel Companion.lnk");
        public string Data => Path.Combine(Root, "EchoPanel");
        public string NewInstall => Path.Combine(Root, "EchoPanelCompanion", "current");

        public void MakeOldInstall()
        {
            Directory.CreateDirectory(Programs);
            File.WriteAllText(Path.Combine(Programs, "EchoPanel.Companion.exe"), "old");
            Directory.CreateDirectory(Path.GetDirectoryName(Shortcut)!);
            File.WriteAllText(Shortcut, "link");
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    [Fact]
    public void Removes_the_old_program_folder_and_shortcut()
    {
        using var t = new TempTree();
        t.MakeOldInstall();

        Assert.True(LegacyInstall.Remove(t.Programs, t.Shortcut, t.NewInstall));

        Assert.False(Directory.Exists(t.Programs));
        Assert.False(File.Exists(t.Shortcut));
    }

    [Fact]
    public void Never_removes_the_folder_it_is_running_from()
    {
        using var t = new TempTree();
        t.MakeOldInstall();

        Assert.False(LegacyInstall.Remove(t.Programs, t.Shortcut, t.Programs + Path.DirectorySeparatorChar));

        Assert.True(Directory.Exists(t.Programs));
        Assert.True(File.Exists(t.Shortcut));
    }

    [Fact]
    public void Missing_old_install_is_fine()
    {
        using var t = new TempTree();

        Assert.False(LegacyInstall.Remove(t.Programs, t.Shortcut, t.NewInstall));
    }

    [Fact]
    public void Never_touches_the_data_folder()
    {
        using var t = new TempTree();
        t.MakeOldInstall();
        Directory.CreateDirectory(t.Data);
        File.WriteAllText(Path.Combine(t.Data, "companion.json"), "{}");

        LegacyInstall.Remove(t.Programs, t.Shortcut, t.NewInstall);

        Assert.True(File.Exists(Path.Combine(t.Data, "companion.json")));
    }

    // Sha256Sums: the release's SHA256SUMS.txt, as sha256sum writes it.

    static readonly byte[] Apk = System.Text.Encoding.ASCII.GetBytes("pretend this is an APK");

    static Sha256Sums SumsFor(string name, byte[] content) =>
        Sha256Sums.Parse($"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content))}  {name}\n" +
                         "0000000000000000000000000000000000000000000000000000000000000000  EchoPanel-Show-x64.apk\n");

    [Fact]
    public void Right_hash_is_accepted() =>
        Assert.True(SumsFor("EchoPanel-Show-arm.apk", Apk).Verify("EchoPanel-Show-arm.apk", new MemoryStream(Apk)));

    [Fact]
    public void Wrong_hash_is_refused()
    {
        var changed = (byte[])Apk.Clone();
        changed[3] ^= 1;
        Assert.False(SumsFor("EchoPanel-Show-arm.apk", Apk).Verify("EchoPanel-Show-arm.apk", new MemoryStream(changed)));
    }

    [Fact]
    public void Unknown_file_is_refused() =>
        Assert.False(SumsFor("EchoPanel-Show-arm.apk", Apk).Verify("EchoPanel-Show-arm64.apk", new MemoryStream(Apk)));

    [Fact]
    public void Binary_mode_marker_is_understood() =>
        Assert.True(Sha256Sums.Parse($"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Apk))} *EchoPanel-Show-arm.apk\r\n")
            .Verify("EchoPanel-Show-arm.apk", new MemoryStream(Apk)));

    // PendingShowUpdate: the Show version the companion promised itself before restarting into an update.

    [Fact]
    public void Pending_update_round_trips()
    {
        var folder = Directory.CreateTempSubdirectory("echopanel-pending-").FullName;
        try
        {
            var path = Path.Combine(folder, "updates", "pending.json");
            new PendingShowUpdate(new ReleaseVersion(57)).Save(path);

            Assert.Equal(new ReleaseVersion(57), PendingShowUpdate.Load(path)?.Version);

            PendingShowUpdate.Clear(path);
            Assert.Null(PendingShowUpdate.Load(path));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Unreadable_pending_update_is_none()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not json");
            Assert.Null(PendingShowUpdate.Load(path));
        }
        finally { File.Delete(path); }
    }

    // ShowUpdatePlan: what to do with one Show, given what's on it and what's released.

    static ShowAction Decide(int target, int? installed, bool releaseExists = true, bool mismatch = false) =>
        ShowUpdatePlan.Decide(new ReleaseVersion(target), releaseExists, installed, "armeabi-v7a", mismatch);

    [Fact] public void Older_build_is_installed() => Assert.Equal(ShowAction.Install, Decide(60, 57));
    [Fact] public void Same_build_is_up_to_date() => Assert.Equal(ShowAction.UpToDate, Decide(60, 60));
    [Fact] public void Newer_installed_build_is_left_alone() => Assert.Equal(ShowAction.UpToDate, Decide(60, 75));
    [Fact] public void Not_installed_is_installed() => Assert.Equal(ShowAction.Install, Decide(60, null));
    [Fact] public void No_release_means_nothing_to_install() => Assert.Equal(ShowAction.NoRelease, Decide(60, 57, releaseExists: false));
    [Fact] public void Signature_mismatch_is_not_retried() => Assert.Equal(ShowAction.SignatureMismatch, Decide(60, 57, mismatch: true));

    // A Show marked signed elsewhere is left alone automatically, but Update pressed by hand tries it again
    // (the release key may have been put right since).
    [Fact] public void Signature_mismatch_is_not_tried_automatically() => Assert.False(ShowUpdatePlan.WorthTrying(signedElsewhere: true, byHand: false));
    [Fact] public void Signature_mismatch_is_tried_again_by_hand() => Assert.True(ShowUpdatePlan.WorthTrying(signedElsewhere: true, byHand: true));
    [Fact] public void Show_not_signed_elsewhere_is_tried() => Assert.True(ShowUpdatePlan.WorthTrying(signedElsewhere: false, byHand: false));

    [Theory]
    [InlineData("x86_64", "EchoPanel-Show-x64.apk")]
    [InlineData("armeabi-v7a", "EchoPanel-Show-arm.apk")]
    [InlineData("arm64-v8a", "EchoPanel-Show-arm.apk")]
    [InlineData(null, "EchoPanel-Show-arm.apk")]
    public void Picks_the_apk_for_the_processor(string? abi, string asset) => Assert.Equal(asset, ShowUpdatePlan.AssetFor(abi));
}
