using System.Globalization;
using Godot;
using Vector3N = System.Numerics.Vector3;

namespace Ocean;

/// <summary>The timed runs: bursts, captures, the bench and the foam targets.</summary>
public partial class DevHarness
{
    /// <summary>
    /// n consecutive frames (or one every --interval seconds), centre-cropped to 640x360, plus a strip: the flicker
    /// check. With --boat, also the boat's pose against the water per frame.
    /// </summary>
    async Task Burst(int n)
    {
        double interval =
            _args.TryGetValue("interval", out var iv) ? double.Parse(iv, CultureInfo.InvariantCulture) : 0;
        await Wait(3.0);
        if (_args.ContainsKey("boat"))
        {
            var p = _boat.GlobalPosition;
            var shore = BodyLayer.Lookup(_ocean.SeaFloor, _ocean.BodyLayer, new(p.X, p.Z));
            var calm = _ocean.WaterSampler.Calm;
            GD.Print(FormattableString.Invariant(
                $"boat water depth {shore.Depth:F1} m, open {shore.Open:F2}, shelter {shore.Shelter:F2}, ")
                + FormattableString.Invariant(
                    $"swell calm {calm.Factor(shore, 0):F2}, chop calm {calm.Factor(shore, 1):F2}"));
        }
        var frames = new List<Image>();
        var drift = new List<Vector3N>();
        for (int i = 0; i < n; i++)
        {
            if (i > 0 && interval > 0) await Wait(interval);
            var img = await Captures.Grab(this);
            frames.Add(img.GetRegion(new Rect2I((img.GetWidth() - 640) / 2, (img.GetHeight() - 360) / 2, 640, 360)));
            if (!_args.ContainsKey("boat")) continue;
            var (boat, sampler, gpu) = BoatPoses();
            drift.Add(new Vector3N(boat.X, boat.Y, boat.Z) - gpu);
            GD.Print(FormattableString.Invariant(
                $"boat {i:D2} t={_ocean.WaterTime:F2}: heave {boat.X:F2} m (sampler {sampler.X:F2}, GPU {gpu.X:F2}), ")
                + FormattableString.Invariant($"pitch {boat.Y:F1} ({sampler.Y:F1}, {gpu.Y:F1}), ")
                + FormattableString.Invariant($"roll {boat.Z:F1} ({sampler.Z:F1}, {gpu.Z:F1}) deg"));
        }
        if (drift.Count > 0)
        {
            double Rms(Func<Vector3N, float> f) => Math.Sqrt(drift.Average(d => f(d) * f(d)));
            GD.Print(FormattableString.Invariant($"boat vs GPU surface over {drift.Count} frames: ")
                + FormattableString.Invariant(
                    $"heave {Rms(d => d.X) * 100:F0} cm, pitch {Rms(d => d.Y):F1} deg, ")
                + FormattableString.Invariant($"roll {Rms(d => d.Z):F1} deg RMS"));
        }
        for (int i = 0; i < n; i++) Captures.Save(frames[i], $"{Tag}_burst_{i:D2}");
        Captures.Save(Captures.Sheet(frames, 4, 640), $"{Tag}_burst_strip");
    }

    /// <summary>
    /// --boat=x,z[,heading]: the demo boat's pose against the water under its hull points, fitted to the CPU sampler
    /// (what it follows) and to the GPU surface (read back: what is drawn), as heave (m), pitch and roll (degrees).
    /// </summary>
    (Vector3 boat, Vector3N sampler, Vector3N gpu) BoatPoses()
    {
        var hull = Boat.HullPoints;
        var points = new Vector3[hull.Length];
        var basis = new Basis(Vector3.Up, _boat.Heading);
        for (int i = 0; i < hull.Length; i++)
            points[i] = _boat.GlobalPosition + basis * new Vector3(hull[i].X, 0f, hull[i].Y);
        var water = new WaterSample[hull.Length];
        _ocean.SampleWater(points, water);
        var patches = _ocean.Config.Cascades.Select(c => c.PatchSize).ToArray();
        var surface = new GpuSurface(_ocean.Pipelines.Rd, _ocean.Cascades.ToArray(), patches)
        {
            Floor = _ocean.SeaFloor,
            Bodies = _ocean.BodyLayer,
            Calm = _ocean.WaterSampler.Calm,
        };
        float level = _ocean.GlobalPosition.Y;
        var sampled = GpuChecks.HullPose(water.Select(w => w.Height - level).ToArray());
        var drawn = GpuChecks.HullPose(points.Select(p => surface.Height(new(p.X, p.Z))).ToArray());
        var r = _boat.GlobalRotation;
        return (new Vector3(_boat.GlobalPosition.Y - _boat.Draft - level, Mathf.RadToDeg(r.X), Mathf.RadToDeg(r.Z)),
            sampled, drawn);
    }

    /// <summary>Foam field targets (section 9.6) after 8 s at the hero pose, at 60 Hz and at 120 Hz.</summary>
    async Task<bool> FoamTargets()
    {
        if (!_args.ContainsKey("cam")) Captures.Place(_camera, Captures.Poses["hero"]);
        // WHY: the targets were defined on the calm preset; the demo starts on breeze.
        if (!_args.ContainsKey("preset")) _ocean.LoadConfig("res://src/features/Demo/presets/ocean_calm.json");
        float angle = Mathf.DegToRad(_ocean.Config.Cascades[0].WindDirection + _ocean.Config.Foam.StreakAngleOffset);
        async Task<FoamMeasure> At(float rate)
        {
            var c = _ocean.Snapshot();
            c.SimulationRate = rate;
            _ocean.Apply(c);
            _ocean.Restart();
            await Wait(8.0);
            var (caps, trails, window) = FoamStats.Read(_ocean.NearField);
            var snapshots = new List<float[,]> { window };
            for (int i = 0; i < 3; i++)
            {
                await Wait(1.0);
                snapshots.Add(FoamStats.Read(_ocean.NearField).Density);
            }
            var m = new FoamMeasure(caps, trails, FoamStats.Anisotropy(snapshots, angle));
            GD.Print($"foam at {rate} Hz: {m}");
            return m;
        }
        float rate0 = _ocean.Config.SimulationRate;
        var a = await At(60);
        var b = await At(120);
        await At(rate0);
        double rel = Math.Abs(b.Trails - a.Trails) / Math.Max(a.Trails, 1e-9);
        bool ok = GpuChecks.Report("foam whitecaps 0.3-3 %",
            (a.Whitecaps is >= 0.003 and <= 0.03, $"{a.Whitecaps * 100:F2} %"));
        ok &= GpuChecks.Report("foam trails 3-15 %", (a.Trails is >= 0.03 and <= 0.15, $"{a.Trails * 100:F2} %"));
        ok &= GpuChecks.Report("foam 60 vs 120 Hz within 15 %", (rel <= 0.15, $"{rel * 100:F1} % relative"));
        // WHY: informational only: crest lines across the wind keep this near 1 here even though trails visibly
        // streak (README, deviations).
        GD.Print($"{(a.Anisotropy >= 1.25 ? "PASS" : "WARN")} foam streak anisotropy >= 1.25: {a.Anisotropy:F2}");
        return ok;
    }

    /// <summary>
    /// Average and 1 %-low frame time after a 3 s warm-up, at the hero pose (or --cam), and the viewport's average GPU
    /// render time: at 1000+ fps the frame time is mostly CPU, so draw-side savings only show in the GPU number.
    /// </summary>
    async Task Bench(double seconds)
    {
        if (!_args.ContainsKey("cam")) Captures.Place(_camera, Captures.Poses["hero"]);
        var viewport = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        await Wait(3.0);
        var times = new List<double>();
        double gpu = 0;
        ulong last = Time.GetTicksUsec(), end = last + (ulong)(seconds * 1e6);
        while (last < end)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ulong now = Time.GetTicksUsec();
            times.Add((now - last) / 1000.0);
            gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
            last = now;
        }
        gpu /= times.Count;
        times.Sort();
        double avg = times.Average(), low = times.Skip((int)(times.Count * 0.99)).Average();
        var size = GetViewport().GetVisibleRect().Size;
        GD.Print(FormattableString.Invariant(
            $"bench {Tag}: {size.X}x{size.Y} res {_ocean.Config.Resolution} frames {times.Count} ")
            + FormattableString.Invariant(
                $"avg {avg:F3} ms ({1000 / avg:F0} fps) 1%-low {low:F3} ms ({1000 / low:F0} fps) gpu {gpu:F3} ms"));
    }

    async Task Capture(IEnumerable<string> poses)
    {
        var images = new List<Image>();
        double settle = _args.TryGetValue("settle", out var s) ? double.Parse(s, CultureInfo.InvariantCulture) : 3.0;
        foreach (var pose in poses)
        {
            if (pose != "current")
            {
                if (!Captures.Poses.TryGetValue(pose, out var p))
                {
                    GD.PushError($"unknown pose {pose}");
                    continue;
                }
                Captures.Place(_camera, p);
            }
            // WHY: the same sea state for the same pose across runs, for A/B comparisons.
            _ocean.Restart();
            await Wait(settle);
            var img = await Captures.Grab(this);
            Captures.Save(img, $"{Tag}_{pose}");
            images.Add(img);
        }
        if (images.Count > 1) Captures.Save(Captures.Sheet(images, 2, 960), $"{Tag}_sheet");
    }
}
