using System.Text.Json;

namespace EchoPanel.Core.HomeAssistant;

/// <summary>What Home Assistant's registries say about one entity: its room, and whether to leave it out of an import.</summary>
/// <param name="Room">The area's name: the entity's own area, else its device's; null when it has neither.</param>
/// <param name="Excluded">Hidden, disabled, or housekeeping (an entity category such as diagnostic).</param>
public sealed record HaRegistryEntry(string? Room, bool Excluded);

public static class HaRegistry
{
    /// <summary>
    /// The results of <c>config/entity_registry/list</c>, <c>config/device_registry/list</c> and
    /// <c>config/area_registry/list</c>, read into one entry per entity id. Anything malformed reads as missing.
    /// </summary>
    public static IReadOnlyDictionary<string, HaRegistryEntry> Read(JsonElement entities, JsonElement devices, JsonElement areas)
    {
        var areaNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var area in Items(areas))
            if (Text(area, "area_id") is { } id && Text(area, "name") is { } name) areaNames[id] = name;

        var deviceAreas = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var device in Items(devices))
            if (Text(device, "id") is { } id && Text(device, "area_id") is { } area) deviceAreas[id] = area;

        var read = new Dictionary<string, HaRegistryEntry>(StringComparer.Ordinal);
        foreach (var entity in Items(entities))
        {
            if (Text(entity, "entity_id") is not { } entityId) continue;
            var area = Text(entity, "area_id") ?? (Text(entity, "device_id") is { } device ? deviceAreas.GetValueOrDefault(device) : null);
            var excluded = IsSet(entity, "hidden_by") || IsSet(entity, "disabled_by") || IsSet(entity, "entity_category");
            read[entityId] = new HaRegistryEntry(area is null ? null : areaNames.GetValueOrDefault(area), excluded);
        }
        return read;
    }

    static IEnumerable<JsonElement> Items(JsonElement list) =>
        list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object) : [];

    static string? Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static bool IsSet(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
}
