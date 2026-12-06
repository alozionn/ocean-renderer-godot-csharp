using System.Globalization;
using Godot;
using OceanNode = Ocean.Ocean;

namespace Ocean;

/// <summary>
/// Entry point of dev/dev_main.tscn. Parses the user args after `--` and runs the requested tool: --cam, --sky,
/// --preset, --set, --boat, --no-float, --capture, --tag, --burst, --interval, --bench, --selftest, --foam-stats,
/// --prepare-assets. The timed runs are in DevHarness.Runs.cs.
/// </summary>
public partial class DevHarness : Node
{
    readonly Dictionary<string, string> _args = [];
    OceanNode _ocean;
    DemoRoot _demo;
    Camera3D _camera;
    Boat _boat;

    public override void _Ready()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            var kv = a.TrimStart('-').Split('=', 2);
            _args[kv[0]] = kv.Length > 1 ? (_args.TryGetValue(kv[0], out var prev) ? prev + ";" + kv[1] : kv[1]) : "";
        }
        if (_args.ContainsKey("prepare-assets"))
        {
            AssetPrep.Run();
            GetTree().Quit();
            return;
        }
        _ocean = Find<OceanNode>(GetTree().Root);
        _camera = GetViewport().GetCamera3D();
        _camera?.SetProcessInput(false);
        if (_args.TryGetValue("cam", out var cam)) Captures.Place(_camera, ParsePose(cam));
        _demo = Find<DemoRoot>(GetTree().Root);
        if (_args.TryGetValue("sky", out var sky)) _demo.Sky.Apply(sky);
        if (_args.TryGetValue("preset", out var preset))
            _ocean.LoadConfig(preset.Contains('/')
                ? preset
                : $"res://src/features/Demo/presets/ocean_{preset.TrimPrefix("ocean_").TrimSuffix(".json")}.json");
        if (_args.TryGetValue("set", out var sets))
            foreach (var s in sets.Split(';')) SetParameter(s);
        _boat = Find<Boat>(GetTree().Root);
        if (_args.TryGetValue("boat", out var boat))
        {
            var b = ParsePose(boat);
            _boat.Place(new Vector3(b[0], _ocean.GlobalPosition.Y, b[1]), Mathf.DegToRad(b.Length > 2 ? b[2] : 0f));
        }
        // WHY: bench A/B: the boat without the water sampler.
        if (_args.ContainsKey("no-float")) _boat.SetPoints(default);
        if (_args.ContainsKey("panels")) ShowPanels(GetTree().Root, true);
        if (_args.ContainsKey("hide-panels")) ShowPanels(GetTree().Root, false);
        // WHY: A/B: the props stay, without their shore effects.
        if (_args.ContainsKey("no-bodies")) _ocean.ClearBodies();
        // WHY: --hide=Island,WaterProps hides demo nodes by name, for cost A/B.
        if (_args.TryGetValue("hide", out var hidden))
            foreach (var name in hidden.Split(','))
                if (GetTree().Root.FindChild(name, true, false) is Node3D n) n.Visible = false;
        _ = RunAsync();
    }

    static T Find<T>(Node n) where T : Node =>
        n as T ?? n.GetChildren().Select(Find<T>).FirstOrDefault(c => c != null);

    /// <summary>--set=id=value: sets any parameter the demo shows, parsed by its kind.</summary>
    void SetParameter(string assignment)
    {
        var kv = assignment.Split('=', 2);
        var p = _demo.AllSets.SelectMany(s => s.Parameters).FirstOrDefault(x => x.Id == kv[0]);
        if (p == null || (kv.Length < 2 && p.Kind != ParameterKind.Action))
        {
            GD.PushError($"--set: unknown parameter {kv[0]}");
            return;
        }
        var inv = CultureInfo.InvariantCulture;
        string v = kv.Length > 1 ? kv[1] : "";
        switch (p.Kind)
        {
            case ParameterKind.Float: p.Set(float.Parse(v, inv)); break;
            case ParameterKind.Int: p.Set(int.Parse(v, inv)); break;
            case ParameterKind.Bool: p.Set(bool.Parse(v)); break;
            case ParameterKind.Enum: p.Set(v); break;
            case ParameterKind.Color:
                var c = v.StartsWith('#')
                    ? Color.FromHtml(v)
                    : new Color(ParsePose(v)[0], ParsePose(v)[1], ParsePose(v)[2]);
                p.Set(new System.Numerics.Vector3(c.R, c.G, c.B));
                break;
            case ParameterKind.Action: p.Invoke(); break;
        }
        GD.Print($"set {p.Id} = {p.Value}");
    }

    /// <summary>
    /// --panels shows every parameter panel with its sections unfolded, for UI captures; --hide-panels hides them, for
    /// clean scene captures.
    /// </summary>
    static void ShowPanels(Node n, bool show)
    {
        if (n is ParameterPanel panel) panel.Visible = show;
        if (show && n is FoldableContainer fold) fold.Folded = false;
        foreach (var c in n.GetChildren()) ShowPanels(c, show);
    }

    static float[] ParsePose(string s) =>
        s.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    async Task RunAsync()
    {
        int exit = 0;
        var inv = CultureInfo.InvariantCulture;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        try
        {
            // WHY: --shore=x,z[;x,z...] prints what the shore shader reads at world points; the bodies fold on a
            // worker from the ocean's next _Process.
            if (_args.TryGetValue("shore", out var probes))
            {
                do await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                while (!_ocean.BodiesFolded);
                foreach (var v in probes.Split(';').Select(ParsePose))
                {
                    var s = BodyLayer.Lookup(_ocean.SeaFloor, _ocean.BodyLayer, new(v[0], v[1]));
                    GD.Print(FormattableString.Invariant($"shore at ({v[0]}, {v[1]}): depth {s.Depth:F2} m, ")
                        + FormattableString.Invariant(
                            $"distance {s.Distance:F2} m, open {s.Open:F2}, shelter {s.Shelter:F2}"));
                }
            }
            if (_args.ContainsKey("selftest"))
                exit = GpuChecks.Run(_ocean.Pipelines)
                    & GpuChecks.Report("water sampler vs GPU swell", GpuChecks.WaterSampler(_ocean))
                    & await FoamTargets() ? 0 : 1;
            else if (_args.ContainsKey("foam-stats")) await FoamTargets();
            else if (_args.TryGetValue("capture", out var poses)) await Capture(poses.Split(','));
            else if (_args.TryGetValue("burst", out var n)) await Burst(int.Parse(n, inv));
            else if (_args.TryGetValue("bench", out var secs)) await Bench(double.Parse(secs, inv));
            else return;
        }
        catch (Exception e)
        {
            GD.PushError(e.ToString());
            exit = 1;
        }
        GetTree().Quit(exit);
    }

    string Tag => _args.TryGetValue("tag", out var t) && t.Length > 0 ? t : "cap";

    async Task Wait(double seconds)
    {
        double end = Time.GetTicksMsec() / 1000.0 + seconds;
        while (Time.GetTicksMsec() / 1000.0 < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
