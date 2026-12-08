using System.Text.Json;
using EchoPanel.Core.Link;

namespace EchoPanel.Core.Tests;

public class PanelSettingsTests
{
    [Fact]
    public void Defaults_match_how_the_panel_behaved_before_settings()
    {
        var s = new PanelSettings();
        Assert.Equal(TimeSpan.FromMinutes(2), s.ReturnHomeAfter);
        Assert.Equal(100, s.BrightnessAt(new TimeOnly(3, 0)));
        Assert.True(s.Clock24Hour);
        Assert.Equal(s, s.Normalised());
    }

    [Theory]
    [InlineData(21, 59, false)]
    [InlineData(22, 0, true)]   // from is inclusive
    [InlineData(23, 30, true)]
    [InlineData(0, 0, true)]
    [InlineData(6, 59, true)]
    [InlineData(7, 0, false)]   // to is exclusive
    [InlineData(12, 0, false)]
    public void Night_runs_past_midnight(int h, int m, bool night)
    {
        var s = new PanelSettings { NightDimming = true, NightFrom = new(22, 0), NightTo = new(7, 0), NightBrightness = 10 };
        Assert.Equal(night, s.IsNight(new TimeOnly(h, m)));
        Assert.Equal(night ? 10 : 100, s.BrightnessAt(new TimeOnly(h, m)));
    }

    [Fact]
    public void Night_within_one_day_and_the_degenerate_cases()
    {
        var day = new PanelSettings { NightDimming = true, NightFrom = new(13, 0), NightTo = new(15, 0) };
        Assert.True(day.IsNight(new TimeOnly(14, 0)));
        Assert.False(day.IsNight(new TimeOnly(16, 0)));
        Assert.False((day with { NightTo = new(13, 0) }).IsNight(new TimeOnly(13, 0))); // an empty window
        Assert.False((day with { NightDimming = false }).IsNight(new TimeOnly(14, 0)));
    }

    [Fact]
    public void Normalised_puts_every_value_in_range()
    {
        var s = new PanelSettings
        {
            Name = "\u0007" + new string('x', 60), ReturnHomeSeconds = -5, Brightness = 500, NightBrightness = 0,
        }.Normalised();
        Assert.Equal(PanelSettings.MaxNameLength, s.Name.Length);
        Assert.DoesNotContain('\u0007', s.Name);
        Assert.Equal(0, s.ReturnHomeSeconds);
        Assert.Null(s.ReturnHomeAfter);
        Assert.Equal(100, s.Brightness);
        Assert.Equal(1, s.NightBrightness);
        Assert.Equal(PanelSettings.DefaultName, (s with { Name = "   " }).Normalised().Name);
    }

    [Fact]
    public void Settings_round_trip_as_json()
    {
        var s = new PanelSettings { Name = "Bedroom", NightDimming = true, NightFrom = new(21, 30), Clock24Hour = false };
        Assert.Equal(s, JsonSerializer.Deserialize<PanelSettings>(JsonSerializer.Serialize(s, LayoutJson.Options), LayoutJson.Options));
    }

    [Fact]
    public void A_panel_paired_before_settings_existed_keeps_its_name()
    {
        var old = JsonSerializer.Deserialize<PairedPanel>("""{"id":"p","name":"Echo Show","tokenHash":"x"}""", LayoutJson.Options)!;
        Assert.Null(old.Settings);
        Assert.Equal("Echo Show", old.EffectiveSettings.Name);
    }
}
