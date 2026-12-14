using EchoPanel.Core.Updates;

namespace EchoPanel.Core.Tests;

public class UpdateCheckTests
{
    static readonly ReleaseVersion This = new(85);
    static readonly DateTime At = new(2026, 12, 14, 10, 12, 0);

    [Fact]
    public void Not_checked_yet_says_so()
    {
        Assert.Equal("This is EchoPanel 1.0.85. Not checked for updates yet.", UpdateCheck.Line(This, null, null, checking: false, failed: null));
    }

    [Fact]
    public void Checking_says_so()
    {
        Assert.Equal("This is EchoPanel 1.0.85. Checking for updates…", UpdateCheck.Line(This, null, At, checking: true, failed: null));
    }

    [Fact]
    public void Up_to_date_gives_the_time_it_checked()
    {
        Assert.Equal("This is EchoPanel 1.0.85, the newest. Checked at 10:12.", UpdateCheck.Line(This, null, At, checking: false, failed: null));
    }

    [Fact]
    public void A_newer_release_is_named()
    {
        Assert.Equal("This is EchoPanel 1.0.85. EchoPanel 1.0.91 is available: Update, above.",
            UpdateCheck.Line(This, new ReleaseVersion(91), At, checking: false, failed: null));
    }

    [Fact]
    public void A_failed_check_says_why()
    {
        Assert.Equal("This is EchoPanel 1.0.85. Couldn't check for updates at 10:12: No such host is known.",
            UpdateCheck.Line(This, null, At, checking: false, failed: "No such host is known."));
    }
}
