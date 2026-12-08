namespace EchoPanel.Core;

/// <summary>
/// A layout to show until the companion has sent a real one. Taps on it change only what is drawn;
/// nothing is sent anywhere.
/// </summary>
public static class SampleLayout
{
    /// <summary>Tiles shown lit when the sample is first drawn, so it doesn't open all dark.</summary>
    public static readonly IReadOnlySet<string> InitiallyOn = new HashSet<string>
    {
        "home.lounge", "home.door", "lights.lounge", "lights.office", "media.desk",
        "climate.heating", "climate.front", "climate.back", "climate.garage",
    };

    public static PanelLayout Create() => new()
    {
        Pages =
        [
            new PageDefinition
            {
                Id = "home", Title = "Home", Style = PageStyle.Home,
                Tiles =
                [
                    new() { Id = "home.lounge", Label = "Lounge", Icon = "lightbulb", OnText = "On · 80%" },
                    new() { Id = "home.kitchen", Label = "Kitchen", Icon = "lightbulb" },
                    new() { Id = "home.heating", Label = "Heating", Icon = "thermometer", Accent = Accents.Coral, Kind = TileKind.Sensor, OnText = "20.5°" },
                    new() { Id = "home.music", Label = "Music", Icon = "music", Accent = Accents.Blue, OnText = "Playing", OffText = "Paused" },
                    new() { Id = "home.door", Label = "Front door", Icon = "lock", Accent = Accents.Teal, OnText = "Locked", OffText = "Unlocked" },
                    new() { Id = "home.bedtime", Label = "Bedtime", Icon = "weather-night", Accent = Accents.Violet, Kind = TileKind.Action, OnText = "Running", OffText = "Scene" },
                ],
            },
            new PageDefinition
            {
                Id = "lights", Title = "Lights",
                Tiles =
                [
                    new() { Id = "lights.lounge", Label = "Lounge", Icon = "sofa", OnText = "On · 80%" },
                    new() { Id = "lights.kitchen", Label = "Kitchen", Icon = "silverware-fork-knife" },
                    new() { Id = "lights.hallway", Label = "Hallway", Icon = "lightbulb-outline" },
                    new() { Id = "lights.landing", Label = "Landing", Icon = "stairs" },
                    new() { Id = "lights.bedroom", Label = "Bedroom", Icon = "bed" },
                    new() { Id = "lights.office", Label = "Office", Icon = "desk-lamp", OnText = "On · 100%" },
                    new() { Id = "lights.garden", Label = "Garden", Icon = "flower" },
                    new() { Id = "lights.alloff", Label = "All off", Icon = "lightbulb-group-off", Accent = Accents.Violet, Kind = TileKind.Action, OnText = "Done", OffText = "Scene" },
                ],
            },
            new PageDefinition
            {
                Id = "media", Title = "Media",
                Tiles =
                [
                    new() { Id = "media.tv", Label = "TV", Icon = "television", Accent = Accents.Blue },
                    new() { Id = "media.music", Label = "Music", Icon = "music", Accent = Accents.Blue, OnText = "Playing", OffText = "Paused" },
                    new() { Id = "media.desk", Label = "Desk speaker", Icon = "speaker", Accent = Accents.Blue, OnText = "Idle" },
                    new() { Id = "media.bedroom", Label = "Bedroom speaker", Icon = "speaker", Accent = Accents.Blue },
                    new() { Id = "media.radio", Label = "Radio", Icon = "radio", Accent = Accents.Pink, Kind = TileKind.Action, OnText = "Starting", OffText = "Start" },
                    new() { Id = "media.podcasts", Label = "Podcasts", Icon = "podcast", Accent = Accents.Pink, Kind = TileKind.Action, OnText = "Starting", OffText = "Start" },
                    new() { Id = "media.pause", Label = "Pause all", Icon = "pause-circle", Accent = Accents.Violet, Kind = TileKind.Action, OnText = "Done", OffText = "Action" },
                    new() { Id = "media.movie", Label = "Movie time", Icon = "movie-open", Accent = Accents.Violet, Kind = TileKind.Action, OnText = "Running", OffText = "Scene" },
                ],
            },
            new PageDefinition
            {
                Id = "climate", Title = "Climate and security",
                Tiles =
                [
                    new() { Id = "climate.heating", Label = "Heating", Icon = "radiator", Accent = Accents.Coral, OnText = "Heating · 20.5°" },
                    new() { Id = "climate.water", Label = "Hot water", Icon = "water-boiler", Accent = Accents.Coral },
                    new() { Id = "climate.outside", Label = "Outside", Icon = "thermometer", Accent = Accents.Coral, Kind = TileKind.Sensor, OnText = "7°" },
                    new() { Id = "climate.humidity", Label = "Humidity", Icon = "water-percent", Accent = Accents.Blue, Kind = TileKind.Sensor, OnText = "54%" },
                    new() { Id = "climate.front", Label = "Front door", Icon = "door", Accent = Accents.Teal, OnText = "Locked", OffText = "Unlocked" },
                    new() { Id = "climate.back", Label = "Back door", Icon = "door", Accent = Accents.Teal, OnText = "Locked", OffText = "Unlocked" },
                    new() { Id = "climate.garage", Label = "Garage", Icon = "garage", Accent = Accents.Teal, OnText = "Closed", OffText = "Open" },
                    new() { Id = "climate.alarm", Label = "Alarm", Icon = "shield-home", Accent = Accents.Teal, OnText = "Armed", OffText = "Disarmed" },
                ],
            },
        ],
    };
}
