using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Ocean;

/// <summary>
/// JSON (de)serialisation of <see cref="OceanConfig"/>: camelCase, indented, unknown fields ignored, missing fields
/// keep defaults.
/// </summary>
public static partial class OceanConfigJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize(OceanConfig config) => JsonSerializer.Serialize(config, Options);

    /// <summary>
    /// Overlays the JSON onto the default config, so every missing field (also inside cascades) keeps its default.
    /// </summary>
    public static OceanConfig Deserialize(string json)
    {
        var merged = JsonSerializer.SerializeToNode(new OceanConfig(), Options) as JsonObject
            ?? throw new JsonException("the default ocean config is not a JSON object");
        var lenient = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        if (JsonNode.Parse(json, null, lenient) is JsonObject src)
            Merge(merged, src);
        return merged.Deserialize<OceanConfig>(Options) ?? throw new JsonException("the ocean config is empty");
    }

    static void Merge(JsonObject dst, JsonObject src)
    {
        foreach (var (key, value) in src.ToArray())
        {
            string name = dst.Select(p => p.Key)
                .FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) ?? key;
            JsonNode? existing = dst[name];
            if (existing is JsonObject eo && value is JsonObject so)
                Merge(eo, so);
            else if (existing is JsonArray ea && value is JsonArray sa && ea.Count > 0 && ea[0] is JsonObject)
                dst[name] = MergeArray(ea, sa);
            else dst[name] = value?.DeepClone();
        }
    }

    /// <summary>An array of objects (the cascades): each item overlays the default at its index, or the last.</summary>
    static JsonArray MergeArray(JsonArray defaults, JsonArray src)
    {
        var result = new JsonArray();
        for (int i = 0; i < src.Count; i++)
        {
            var item = defaults[Math.Min(i, defaults.Count - 1)]?.DeepClone() as JsonObject ?? [];
            if (src[i] is JsonObject si) Merge(item, si);
            result.Add(item);
        }
        return result;
    }
}
