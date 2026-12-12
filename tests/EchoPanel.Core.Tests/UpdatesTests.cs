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
}
