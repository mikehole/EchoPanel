using System.Text.Json;
using System.Text.Json.Serialization;

namespace EchoPanel.Core;

/// <summary>
/// The layout as JSON, the form it travels in from the companion to the panel. camelCase names,
/// enums as their names, unknown fields ignored so an older panel can read a newer companion's
/// layout as long as the version matches.
/// </summary>
public static class LayoutJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static string Serialize(PanelLayout layout) => JsonSerializer.Serialize(layout, Options);

    /// <summary>Reads a layout, refusing one whose version this build does not know.</summary>
    public static PanelLayout Deserialize(string json)
    {
        var layout = JsonSerializer.Deserialize<PanelLayout>(json, Options)
            ?? throw new LayoutException("The layout is empty.");
        if (layout.Version != PanelLayout.CurrentVersion)
            throw new LayoutException($"Layout version {layout.Version} is not supported (this build reads {PanelLayout.CurrentVersion}).");
        return layout;
    }
}

public sealed class LayoutException(string message) : Exception(message);
