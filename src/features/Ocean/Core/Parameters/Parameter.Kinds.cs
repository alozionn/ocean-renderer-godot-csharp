using System.Globalization;
using System.Numerics;

namespace Ocean;

/// <summary>One factory per <see cref="ParameterKind"/>.</summary>
public sealed partial class Parameter
{
    public static Parameter Float(string id, string label, string group, int order, Func<float> get, Action<float> set,
        double min, double max, double step, bool exp = false, ApplyMode mode = ApplyMode.Live) =>
        new(id, label, group, order, ParameterKind.Float, () => get(),
            v => set(Convert.ToSingle(v, CultureInfo.InvariantCulture)))
        { Min = min, Max = max, Step = step, Exp = exp, Mode = mode };

    public static Parameter Int(string id, string label, string group, int order, Func<int> get, Action<int> set,
        int min, int max, ApplyMode mode = ApplyMode.Live) =>
        new(id, label, group, order, ParameterKind.Int, () => get(),
            v => set(Convert.ToInt32(v, CultureInfo.InvariantCulture)))
        { Min = min, Max = max, Step = 1, Mode = mode };

    public static Parameter Bool(string id, string label, string group, int order, Func<bool> get, Action<bool> set) =>
        new(id, label, group, order, ParameterKind.Bool, () => get(), v => set((bool)v));

    public static Parameter Enum(string id, string label, string group, int order, IReadOnlyList<string> options,
        Func<string> get, Action<string> set, ApplyMode mode = ApplyMode.Live) =>
        new(id, label, group, order, ParameterKind.Enum, () => get(), v => set((string)v))
        { Options = options, Mode = mode };

    public static Parameter Color(string id, string label, string group, int order, Func<Vector3> get,
        Action<Vector3> set) =>
        new(id, label, group, order, ParameterKind.Color, () => get(), v => set((Vector3)v));

    public static Parameter Action(string id, string label, string group, int order, Action run) =>
        new(id, label, group, order, ParameterKind.Action, () => null, _ => run());

    public static Parameter Readout(string id, string label, string group, int order, Func<string> get) =>
        new(id, label, group, order, ParameterKind.Readout, () => get(), _ => { });
}
