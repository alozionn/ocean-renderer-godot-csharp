using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.Json;

namespace Ocean;

/// <summary>Single values as JSON: the surface overrides' numbers, colours and flags; field ranges.</summary>
public static partial class OceanConfigJson
{
    public static JsonElement Number(float v) => JsonSerializer.SerializeToElement(Math.Round((double)v, 5));

    public static JsonElement Color(Vector3 c) =>
        JsonSerializer.SerializeToElement(string.Create(CultureInfo.InvariantCulture,
            $"#{ToByte(c.X):x2}{ToByte(c.Y):x2}{ToByte(c.Z):x2}"));

    static int ToByte(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);

    /// <summary>Reads a colour written as "#rrggbb" or [r, g, b] (0..1).</summary>
    public static bool TryColor(JsonElement e, out Vector3 c)
    {
        c = default;
        if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: 7 } s && s[0] == '#'
            && int.TryParse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
        {
            c = new Vector3((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);
            return true;
        }
        if (e.ValueKind == JsonValueKind.Array && e.GetArrayLength() >= 3)
        {
            var a = e.EnumerateArray().Take(3).Select(x => x.GetSingle()).ToArray();
            c = new Vector3(a[0], a[1], a[2]);
            return true;
        }
        return false;
    }

    public static JsonElement Bool(bool v) => JsonSerializer.SerializeToElement(v);

    public static bool TryBool(JsonElement e, out bool v) =>
        (v = e.ValueKind == JsonValueKind.True) || e.ValueKind == JsonValueKind.False;

    public static bool TryNumber(JsonElement e, out float v)
    {
        v = 0;
        if (e.ValueKind != JsonValueKind.Number) return false;
        v = e.GetSingle();
        return true;
    }

    public static RangeAttribute RangeOf(Type type, string property) =>
        type.GetProperty(property)?.GetCustomAttribute<RangeAttribute>() ?? new RangeAttribute(0, 1, 0.01);
}
