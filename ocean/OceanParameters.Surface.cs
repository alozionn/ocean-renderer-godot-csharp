using System.Globalization;
using Godot;
using Vector3N = System.Numerics.Vector3;

namespace Ocean;

/// <summary>The Surface set: a parameter per hinted uniform of ocean.gdshader, grouped by its group_uniforms.</summary>
internal static partial class OceanParameters
{
    static ParameterSet SurfaceSet(Ocean ocean)
    {
        var list = new List<Parameter>();
        string group = null;
        int order = 0;
        foreach (var entry in ocean.Material.Shader.GetShaderUniformList(true))
        {
            var u = entry.AsGodotDictionary();
            string name = (string)u["name"];
            var usage = (PropertyUsageFlags)(int)u["usage"];
            if (usage.HasFlag(PropertyUsageFlags.Group))
            {
                group = name.Length > 0 ? name : null;
                continue;
            }
            if (usage.HasFlag(PropertyUsageFlags.Subgroup) || group == null) continue;
            var type = (Variant.Type)(int)u["type"];
            var hint = (PropertyHint)(int)u["hint"];
            string hintString = (string)u["hint_string"];
            string id = "surface." + name, label = Label(name);
            if (type == Variant.Type.Float && hint == PropertyHint.Range)
            {
                var r = hintString.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                list.Add(Parameter.Float(id, label, group, order++, () => SurfaceFloat(ocean, name),
                    v => Edit(ocean, c => c.Surface[name] = OceanConfigJson.Number(v)), r[0], r[1],
                    r.Length > 2 ? r[2] : 0.01));
            }
            else if (type == Variant.Type.Bool)
                list.Add(Parameter.Bool(id, label, group, order++,
                    () => ocean.Config.Surface.TryGetValue(name, out var e) && OceanConfigJson.TryBool(e, out bool b)
                        ? b
                        : SurfaceValue(ocean, name).AsBool(),
                    v => Edit(ocean, c => c.Surface[name] = OceanConfigJson.Bool(v))));
            else if (type == Variant.Type.Color)
                list.Add(Parameter.Color(id, label, group, order++, () => SurfaceColor(ocean, name),
                    v => Edit(ocean, c => c.Surface[name] = OceanConfigJson.Color(v))));
            else if (type == Variant.Type.Int && hint == PropertyHint.Enum)
            {
                var options = hintString.Split(',');
                list.Add(Parameter.Enum(id, label, group, order++, options,
                    () => options[Math.Clamp((int)SurfaceFloat(ocean, name), 0, options.Length - 1)],
                    v => Edit(ocean, c => c.Surface[name] = OceanConfigJson.Number(Array.IndexOf(options, v)))));
            }
        }
        return new ParameterSet("Surface", list);
    }

    /// <summary>The material's value, or the shader's default where the material has none.</summary>
    static Variant SurfaceValue(Ocean ocean, string name)
    {
        var v = ocean.Material.GetShaderParameter(name);
        return v.VariantType != Variant.Type.Nil
            ? v
            : RenderingServer.ShaderGetParameterDefault(ocean.Material.Shader.GetRid(), name);
    }

    static float SurfaceFloat(Ocean ocean, string name) =>
        ocean.Config.Surface.TryGetValue(name, out var e) && OceanConfigJson.TryNumber(e, out float f)
            ? f
            : SurfaceValue(ocean, name).AsSingle();

    static Vector3N SurfaceColor(Ocean ocean, string name)
    {
        if (ocean.Config.Surface.TryGetValue(name, out var e) && OceanConfigJson.TryColor(e, out var c)) return c;
        var v = SurfaceValue(ocean, name);
        var col = v.VariantType == Variant.Type.Vector3 ? new Color(v.AsVector3().X, v.AsVector3().Y, v.AsVector3().Z)
            : v.AsColor();
        return new Vector3N(col.R, col.G, col.B);
    }
}
