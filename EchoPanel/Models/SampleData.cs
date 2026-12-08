namespace EchoPanel.Models;

/// <summary>
/// Placeholder pages until the layout and the Home Assistant connection exist. Taps change only
/// what is drawn here; nothing is sent anywhere.
/// </summary>
public static class SampleData
{
    public static IReadOnlyList<PanelPage> Pages() =>
    [
        new PanelPage
        {
            Title = "Home",
            IsHome = true,
            Tiles =
            [
                new Tile { Label = "Lounge", Icon = "lightbulb", IsOn = true, OnText = "On · 80%" },
                new Tile { Label = "Kitchen", Icon = "lightbulb" },
                new Tile { Label = "Heating", Icon = "thermometer", Accent = Theme.Coral, Kind = TileKind.Sensor, OnText = "20.5°" },
                new Tile { Label = "Music", Icon = "music", Accent = Theme.Blue, OnText = "Playing", OffText = "Paused" },
                new Tile { Label = "Front door", Icon = "lock", Accent = Theme.Teal, IsOn = true, OnText = "Locked", OffText = "Unlocked" },
                new Tile { Label = "Bedtime", Icon = "weather-night", Accent = Theme.Violet, Kind = TileKind.Action, OnText = "Running", OffText = "Scene" },
            ],
        },
        new PanelPage
        {
            Title = "Lights",
            Tiles =
            [
                new Tile { Label = "Lounge", Icon = "sofa", IsOn = true, OnText = "On · 80%" },
                new Tile { Label = "Kitchen", Icon = "silverware-fork-knife" },
                new Tile { Label = "Hallway", Icon = "lightbulb-outline" },
                new Tile { Label = "Landing", Icon = "stairs" },
                new Tile { Label = "Bedroom", Icon = "bed" },
                new Tile { Label = "Office", Icon = "desk-lamp", IsOn = true, OnText = "On · 100%" },
                new Tile { Label = "Garden", Icon = "flower" },
                new Tile { Label = "All off", Icon = "lightbulb-group-off", Accent = Theme.Violet, Kind = TileKind.Action, OnText = "Done", OffText = "Scene" },
            ],
        },
        new PanelPage
        {
            Title = "Media",
            Tiles =
            [
                new Tile { Label = "TV", Icon = "television", Accent = Theme.Blue },
                new Tile { Label = "Music", Icon = "music", Accent = Theme.Blue, OnText = "Playing", OffText = "Paused" },
                new Tile { Label = "Desk speaker", Icon = "speaker", Accent = Theme.Blue, IsOn = true, OnText = "Idle" },
                new Tile { Label = "Bedroom speaker", Icon = "speaker", Accent = Theme.Blue },
                new Tile { Label = "Radio", Icon = "radio", Accent = Theme.Pink, Kind = TileKind.Action, OnText = "Starting", OffText = "Start" },
                new Tile { Label = "Podcasts", Icon = "podcast", Accent = Theme.Pink, Kind = TileKind.Action, OnText = "Starting", OffText = "Start" },
                new Tile { Label = "Pause all", Icon = "pause-circle", Accent = Theme.Violet, Kind = TileKind.Action, OnText = "Done", OffText = "Action" },
                new Tile { Label = "Movie time", Icon = "movie-open", Accent = Theme.Violet, Kind = TileKind.Action, OnText = "Running", OffText = "Scene" },
            ],
        },
        new PanelPage
        {
            Title = "Climate and security",
            Tiles =
            [
                new Tile { Label = "Heating", Icon = "radiator", Accent = Theme.Coral, IsOn = true, OnText = "Heating · 20.5°", OffText = "Off" },
                new Tile { Label = "Hot water", Icon = "water-boiler", Accent = Theme.Coral },
                new Tile { Label = "Outside", Icon = "thermometer", Accent = Theme.Coral, Kind = TileKind.Sensor, OnText = "7°" },
                new Tile { Label = "Humidity", Icon = "water-percent", Accent = Theme.Blue, Kind = TileKind.Sensor, OnText = "54%" },
                new Tile { Label = "Front door", Icon = "door", Accent = Theme.Teal, IsOn = true, OnText = "Locked", OffText = "Unlocked" },
                new Tile { Label = "Back door", Icon = "door", Accent = Theme.Teal, IsOn = true, OnText = "Locked", OffText = "Unlocked" },
                new Tile { Label = "Garage", Icon = "garage", Accent = Theme.Teal, IsOn = true, OnText = "Closed", OffText = "Open" },
                new Tile { Label = "Alarm", Icon = "shield-home", Accent = Theme.Teal, OnText = "Armed", OffText = "Disarmed" },
            ],
        },
    ];
}
