using EchoPanel.Core.Link;
using EchoPanel.Core.Pc;

namespace EchoPanel.Core.Tests;

public class PcTests
{
    // ---- Key combinations, against the Windows virtual-key codes (learn.microsoft.com, "Virtual-Key Codes")

    [Theory]
    [InlineData("Win+Shift+S", "Win+Shift+S", new ushort[] { 0x5B, 0x10 }, 0x53)]
    [InlineData("ctrl + alt + t", "Ctrl+Alt+T", new ushort[] { 0x11, 0x12 }, 0x54)]
    [InlineData("Shift+Control+Esc", "Ctrl+Shift+Esc", new ushort[] { 0x11, 0x10 }, 0x1B)]
    [InlineData("Alt+F4", "Alt+F4", new ushort[] { 0x12 }, 0x73)]
    [InlineData("F1", "F1", new ushort[0], 0x70)]
    [InlineData("F24", "F24", new ushort[0], 0x87)]
    [InlineData("Ctrl+0", "Ctrl+0", new ushort[] { 0x11 }, 0x30)]
    [InlineData("Ctrl+Plus", "Ctrl+Plus", new ushort[] { 0x11 }, 0xBB)]
    [InlineData("Ctrl+=", "Ctrl+Plus", new ushort[] { 0x11 }, 0xBB)]
    [InlineData("Ctrl+-", "Ctrl+-", new ushort[] { 0x11 }, 0xBD)]
    [InlineData("Win+.", "Win+.", new ushort[] { 0x5B }, 0xBE)]
    [InlineData("PlayPause", "PlayPause", new ushort[0], 0xB3)]
    [InlineData("volumeup", "VolumeUp", new ushort[0], 0xAF)]
    [InlineData("Win+PgDn", "Win+PageDown", new ushort[] { 0x5B }, 0x22)]
    [InlineData("Numpad7", "Num7", new ushort[0], 0x67)]
    [InlineData("Win", "Win", new ushort[0], 0x5B)]
    [InlineData("Shift", "Shift", new ushort[0], 0x10)]
    public void Key_combinations_read_as_windows_virtual_keys(string written, string shown, ushort[] modifiers, ushort key)
    {
        var combo = KeyCombo.Parse(written, out var problem);
        Assert.Null(problem);
        Assert.Equal((shown, key), (combo!.Text, combo.Key));
        Assert.Equal(modifiers, combo.Modifiers);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("Ctrl+")]
    [InlineData("+A")]
    [InlineData("Ctrl++")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+Banana")]
    [InlineData("F25")]
    [InlineData("Hyper+A")]
    public void Anything_else_is_refused_with_a_reason(string? written)
    {
        Assert.Null(KeyCombo.Parse(written, out var problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    [Theory]
    [InlineData(0x25, true)]  // Left
    [InlineData(0x2E, true)]  // Delete
    [InlineData(0x5B, true)]  // Win
    [InlineData(0xB3, true)]  // Play/pause
    [InlineData(0x41, false)] // A
    [InlineData(0x10, false)] // Shift
    [InlineData(0x0D, false)] // Enter
    public void The_navigation_windows_and_media_keys_are_sent_as_extended(ushort vk, bool extended) =>
        Assert.Equal(extended, KeyCombo.IsExtended(vk));

    // ---- Readings

    static TileCatalog AllOn() => PcParts.All.Aggregate(new TileCatalog(), (c, p) => c.SwitchPc(p.Part, true));
    static string Id(PcPart part) => PcParts.IdOf(part);

    [Fact]
    public void Media_reads_the_track_and_the_volume()
    {
        var r = PcReadings.For(AllOn(), new PcState { Playing = true, Track = "Song · Band", Volume = 45, Muted = false });
        Assert.Equal(new PcReading { On = true, Text = "Song · Band" }, r[Id(PcPart.PlayPause)]);
        Assert.Equal(new PcReading { On = true, Text = "45%" }, r[Id(PcPart.Volume)]);
        Assert.Equal(new PcReading { Text = "45%" }, r[Id(PcPart.VolumeUp)]);

        r = PcReadings.For(AllOn(), new PcState { Playing = false, Volume = 45, Muted = true });
        Assert.Equal(new PcReading { On = false, Text = "Paused" }, r[Id(PcPart.PlayPause)]);
        Assert.Equal(new PcReading { On = false, Text = "Muted" }, r[Id(PcPart.Volume)]);

        r = PcReadings.For(AllOn(), PcState.Unknown);
        Assert.Equal(new PcReading { Text = "Nothing playing" }, r[Id(PcPart.PlayPause)]);
        Assert.Equal(new PcReading { Text = "Can't tell" }, r[Id(PcPart.Volume)]);
    }

    [Fact]
    public void Power_asks_first_except_lock()
    {
        var catalog = AllOn();
        var r = PcReadings.For(catalog, PcState.Unknown);
        Assert.Null(r[Id(PcPart.Lock)].Confirm);
        Assert.Equal("Shut the PC down?", r[Id(PcPart.ShutDown)].Confirm);
        Assert.Equal("Restart the PC?", r[Id(PcPart.Restart)].Confirm);
        Assert.Equal("Put the PC to sleep?", r[Id(PcPart.Sleep)].Confirm);

        TileDefinition Tile(PcPart part) => catalog.Resolve(new TileDefinition { Id = "t", Label = "", Icon = "x", Uses = Id(part) })!;
        Assert.Equal((true, false, TileKind.Action), (Tile(PcPart.Lock).RunsOnPc, Tile(PcPart.Lock).Confirm, Tile(PcPart.Lock).Kind));
        Assert.Equal((true, true), (Tile(PcPart.ShutDown).RunsOnPc, Tile(PcPart.ShutDown).Confirm));
        Assert.Equal((true, TileKind.Toggle), (Tile(PcPart.Volume).RunsOnPc, Tile(PcPart.Volume).Kind));
        Assert.Equal((false, TileKind.Sensor), (Tile(PcPart.Cpu).RunsOnPc, Tile(PcPart.Cpu).Kind));
    }

    [Fact]
    public void Status_reads_use_idle_and_lock()
    {
        PcReading Activity(PcState s) => PcReadings.For(AllOn(), s)[Id(PcPart.Activity)];
        Assert.Equal(new PcReading { On = true, Text = "In use" }, Activity(new PcState { Idle = TimeSpan.FromSeconds(20) }));
        Assert.Equal(new PcReading { Text = "Idle 12 min" }, Activity(new PcState { Idle = TimeSpan.FromMinutes(12.5) }));
        Assert.Equal(new PcReading { Text = "Locked" }, Activity(new PcState { Idle = TimeSpan.FromSeconds(1), Locked = true }));
        Assert.Equal(new PcReading { Text = "Can't tell" }, Activity(PcState.Unknown));

        var r = PcReadings.For(AllOn(), new PcState { Cpu = 7, Memory = 61, App = "Notepad" });
        Assert.Equal(("7%", "61% in use", "Notepad"), (r[Id(PcPart.Cpu)].Text, r[Id(PcPart.Memory)].Text, r[Id(PcPart.FocusedApp)].Text));
    }

    [Theory]
    [InlineData(5, "5 min")]
    [InlineData(59, "59 min")]
    [InlineData(60, "1 h")]
    [InlineData(80, "1 h 20 min")]
    [InlineData(200, "3 h")]
    public void Idle_time_is_written_short(int minutes, string text) =>
        Assert.Equal(text, PcReadings.Duration(TimeSpan.FromMinutes(minutes)));

    // ---- The catalog

    [Fact]
    public void Parts_switched_off_have_no_tile_and_no_reading()
    {
        var catalog = new TileCatalog().SwitchPc(PcPart.ShutDown, true).SwitchPc(PcPart.Volume, true).SwitchPc(PcPart.Volume, true);
        Assert.Equal([PcPart.Volume, PcPart.ShutDown], catalog.Pc);
        Assert.True(catalog.UsesPc);
        Assert.Equal(2, PcReadings.For(catalog, PcState.Unknown).Count);
        catalog = catalog.SwitchPc(PcPart.Volume, false);
        Assert.Null(catalog.Resolve(new TileDefinition { Id = "t", Label = "", Icon = "x", Uses = Id(PcPart.Volume) }));
        Assert.Equal("Volume", catalog.NameOf(Id(PcPart.Volume)));
    }

    [Fact]
    public void Shortcuts_are_your_own_and_say_when_they_are_not_set_up()
    {
        var catalog = new TileCatalog().AddMeeting("Backup", out _).AddShortcut("Backup", out var id);
        var shortcut = catalog.FindShortcut(id)!;
        Assert.Equal("Backup 2", shortcut.Name);
        Assert.Equal(new PcReading { Available = false, Text = "Not set up" }, PcReadings.For(catalog, PcState.Unknown)[id]);

        catalog = catalog.Replace(shortcut with { Name = "Snip", Does = ShortcutKind.Keys, Target = "Win+Shift+S", Ask = true, Icon = "scissors-cutting" });
        Assert.Equal(new PcReading { Confirm = "Snip?" }, PcReadings.For(catalog, PcState.Unknown)[id]);
        var tile = catalog.Resolve(new TileDefinition { Id = "t", Label = "", Icon = "x", Uses = id })!;
        Assert.Equal(("Snip", "scissors-cutting", TileKind.Action, true, true), (tile.Label, tile.Icon, tile.Kind, tile.RunsOnPc, tile.Confirm));

        Assert.NotNull((shortcut with { Does = ShortcutKind.Keys, Target = "Ctrl+Banana" }).Problem());
        Assert.NotNull((shortcut with { Does = ShortcutKind.Script, Target = " " }).Problem());
        Assert.Null((shortcut with { Does = ShortcutKind.Open, Target = "https://example.com" }).Problem());

        Assert.Empty(catalog.Delete(id).Shortcuts);
    }

    // ---- Apps, by AppUserModelID: a Store app's is Package!App; a desktop app's is its own or one Windows
    // derives from a known folder and path, which may hold spaces and backslashes (learn.microsoft.com,
    // "Application User Model IDs"; Get-StartApps lists both kinds)

    [Theory]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Mozilla Firefox\firefox.exe")]
    [InlineData("Chrome")]
    [InlineData("MSEdge")]
    public void An_app_opens_through_the_applications_folder_and_its_id_comes_back(string appId)
    {
        var target = PcApps.TargetOf(appId);
        Assert.StartsWith(@"shell:AppsFolder\", target);
        Assert.Equal(appId, PcApps.IdOf(target));
        Assert.Equal(appId, PcApps.IdOf(@"SHELL:appsfolder\" + appId));   // the shell reads the folder's name in any case
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"shell:AppsFolder\")]
    [InlineData("notepad")]
    [InlineData(@"C:\Windows\notepad.exe")]
    [InlineData("https://example.com")]
    [InlineData(@"shell:Downloads")]
    public void Anything_else_is_not_an_app(string? target) => Assert.Null(PcApps.IdOf(target));

    [Theory]
    [InlineData(PcPart.Cut, new ushort[] { KeyCombo.Ctrl }, 0x58)]
    [InlineData(PcPart.Copy, new ushort[] { KeyCombo.Ctrl }, 0x43)]
    [InlineData(PcPart.Paste, new ushort[] { KeyCombo.Ctrl }, 0x56)]
    [InlineData(PcPart.Undo, new ushort[] { KeyCombo.Ctrl }, 0x5A)]
    [InlineData(PcPart.Redo, new ushort[] { KeyCombo.Ctrl }, 0x59)]
    [InlineData(PcPart.SelectAll, new ushort[] { KeyCombo.Ctrl }, 0x41)]
    [InlineData(PcPart.Screenshot, new ushort[] { KeyCombo.Win, KeyCombo.Shift }, 0x53)]
    [InlineData(PcPart.ShowDesktop, new ushort[] { KeyCombo.Win }, 0x44)]
    [InlineData(PcPart.SwitchApp, new ushort[] { KeyCombo.Alt }, 0x09)]
    public void Key_press_parts_press_the_windows_keys_for_them(PcPart part, ushort[] modifiers, ushort key)
    {
        var info = PcParts.Of(part);
        var combo = KeyCombo.Parse(info.Keys, out var problem);
        Assert.Null(problem);
        Assert.Equal(modifiers, combo!.Modifiers);
        Assert.Equal(key, combo.Key);
        Assert.True(info.Taps);
        Assert.Null(info.Confirm);   // none asks first: each is undone as easily as it is done
    }

    [Fact]
    public void Only_key_press_parts_have_keys_and_every_part_has_a_group_name()
    {
        var keyed = new[] { PcPart.Cut, PcPart.Copy, PcPart.Paste, PcPart.Undo, PcPart.Redo, PcPart.SelectAll, PcPart.Screenshot, PcPart.ShowDesktop, PcPart.SwitchApp };
        Assert.All(PcParts.All, p => Assert.Equal(keyed.Contains(p.Part), p.Keys is not null));
        Assert.Equal(Enum.GetValues<PcPart>().Length, PcParts.All.Select(p => p.Id).Distinct().Count());
        Assert.All(Enum.GetValues<PcGroup>(), g => Assert.False(string.IsNullOrEmpty(PcParts.GroupName(g))));
        Assert.Equal(["Media", "Editing", "Desktop", "Power", "Status"], Enum.GetValues<PcGroup>().Select(PcParts.GroupName));
    }
}
