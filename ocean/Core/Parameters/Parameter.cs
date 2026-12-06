using System.Globalization;

namespace Ocean;

/// <summary>The closed set of parameter kinds a presenter has to support.</summary>
public enum ParameterKind { Float, Int, Bool, Enum, Color, Action, Readout }

/// <summary>
/// Live: every change applies. OnRelease: changes apply only on commit (e.g. when a slider drag ends).
/// </summary>
public enum ApplyMode { Live, OnRelease }

/// <summary>
/// One live knob. The parameter is the single source of truth: presenters never cache values, they listen to
/// <see cref="Changed"/>, which code changes, preset loads and UI edits all raise. Values are float, int, bool,
/// string (enum option), Vector3 (colour) or string (readout). The factories for each kind are in Parameter.Kinds.cs.
/// </summary>
public sealed partial class Parameter
{
    readonly Func<object> _get;
    readonly Action<object> _set;
    object _last;
    object _pending;

    Parameter(string id, string label, string group, int order, ParameterKind kind, Func<object> get,
        Action<object> set)
    {
        Id = id;
        Label = label;
        Group = group;
        Order = order;
        Kind = kind;
        _get = get;
        _set = set;
        _last = get?.Invoke();
    }

    public string Id { get; }
    public string Label { get; }
    public string Group { get; }
    public int Order { get; }
    public ParameterKind Kind { get; }
    public ApplyMode Mode { get; private init; }
    public double Min { get; private init; }
    public double Max { get; private init; }
    public double Step { get; private init; }
    public bool Exp { get; private init; }
    public IReadOnlyList<string> Options { get; private init; } = [];

    public event Action Changed;

    /// <summary>The current value; while an OnRelease edit is pending, the pending value.</summary>
    public object Value => _pending ?? _get?.Invoke();

    /// <summary>Sets the value. OnRelease parameters only stage it unless <paramref name="commit"/> is true.</summary>
    public void Set(object value, bool commit = true)
    {
        if (Kind is ParameterKind.Action or ParameterKind.Readout) return;
        if (Mode == ApplyMode.OnRelease && !commit)
        {
            _pending = value;
            return;
        }
        _pending = null;
        value = Kind switch
        {
            ParameterKind.Float => Convert.ToSingle(value, CultureInfo.InvariantCulture),
            ParameterKind.Int => Convert.ToInt32(value, CultureInfo.InvariantCulture),
            _ => value,
        };
        if (Equals(value, _get())) return;
        _set(value);
        _last = _get();
        Changed?.Invoke();
    }

    /// <summary>Applies a staged OnRelease value.</summary>
    public void Commit()
    {
        if (_pending != null) Set(_pending);
    }

    /// <summary>Runs an Action parameter.</summary>
    public void Invoke()
    {
        if (Kind == ParameterKind.Action) _set(null);
    }

    /// <summary>
    /// Raises <see cref="Changed"/> if the underlying value changed behind the parameter's back (code, preset load).
    /// </summary>
    public void Refresh()
    {
        if (_get == null) return;
        var now = _get();
        if (Equals(now, _last)) return;
        _last = now;
        Changed?.Invoke();
    }
}

/// <summary>A titled, ordered list of parameters. Nothing else.</summary>
public sealed class ParameterSet(string title, IReadOnlyList<Parameter> parameters)
{
    public string Title { get; } = title;
    public IReadOnlyList<Parameter> Parameters { get; } = parameters;
}
