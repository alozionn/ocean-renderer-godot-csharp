using System;
using Godot;
using Ocean.Core.Floating;
using Vec2 = System.Numerics.Vector2;

namespace Ocean;

/// <summary>
/// Floats whatever is under it: samples the water under a few points, fits heave, pitch and roll to them and follows that
/// pose critically damped. Kinematic: the water sets the pose, nothing pushes back. Owns its height and tilt; move it in
/// xz and turn it with <see cref="Heading"/> freely. The points come from its meshes' footprint unless set. Finds the
/// ocean by itself (the first in <see cref="Ocean.Group"/>) unless given one; without water it holds its height.
/// </summary>
public partial class Floater : Node3D
{
    /// <summary>Origin height above the fitted water surface (m): negative sits the origin below the waterline.</summary>
    [Export] public float Draft { get; set; }
    /// <summary>How firmly it follows the water (rad/s): lower rides over short waves, higher clings to them.</summary>
    [Export] public float FloatFrequency { get; set; } = 3f;
    /// <summary>Sample points in its own frame (x to starboard, z aft; bow at −z). Empty: the meshes' footprint.</summary>
    [Export] public Vector2[] Points { get; set; } = Array.Empty<Vector2>();

    /// <summary>Ride the waves; off, it eases back to level at sea level.</summary>
    public bool Floating { get; set; } = true;
    /// <summary>Yaw (radians). The floater writes its own rotation every frame, so turn it here, not through Rotation.</summary>
    public float Heading { get; set; }
    /// <summary>The ocean to float on; null: the first ocean in the tree, found on the next frame.</summary>
    public Ocean Water { get; set; }

    Vec2[] _points = Array.Empty<Vec2>();
    Vector3[] _world = Array.Empty<Vector3>();
    WaterSample[] _water = Array.Empty<WaterSample>();
    float[] _heights = Array.Empty<float>(), _rises = Array.Empty<float>();
    Vector3 _pose, _poseRate; // heave (m), pitch, roll (rad), and their rates
    Vector3 _last;

    /// <summary>The points in use, in its own frame.</summary>
    public ReadOnlySpan<Vec2> SamplePoints => _points;

    public override void _Ready()
    {
        Heading = GlobalRotation.Y;
        _pose = new Vector3(GlobalPosition.Y, 0f, 0f);
        _last = GlobalPosition;
        SetPoints(Points.Length > 0 ? Array.ConvertAll(Points, p => new Vec2(p.X, p.Y)) : FootprintPoints());
    }

    /// <summary>Replaces the sample points (own frame).</summary>
    public void SetPoints(ReadOnlySpan<Vec2> points)
    {
        _points = points.ToArray();
        _world = new Vector3[_points.Length];
        _water = new WaterSample[_points.Length];
        _heights = new float[_points.Length];
        _rises = new float[_points.Length];
    }

    /// <summary>Moves it (heading in radians) and puts it straight onto the water, for tools.</summary>
    public void Place(Vector3 position, float heading)
    {
        Heading = heading;
        GlobalPosition = position;
        _last = position;
        _poseRate = Vector3.Zero;
        _pose = Fit(Vector3.Zero, out _) ?? new Vector3(position.Y, 0f, 0f);
        Pose();
    }

    public override void _Process(double delta)
    {
        float dt = Mathf.Min((float)delta, 0.1f);
        var p = GlobalPosition;
        var velocity = dt > 0f ? new Vector3(p.X - _last.X, 0f, p.Z - _last.Z) / dt : Vector3.Zero;
        _last = p;
        if (Fit(velocity, out var targetRate) is { } target)
        {
            // Critically damped, fed the water's own rate of change: no lag behind the swell, while the chop the sampler
            // leaves out and the 60 Hz simulation steps are smoothed away.
            float w = FloatFrequency;
            _poseRate += (w * w * (target - _pose) + 2f * w * (targetRate - _poseRate)) * dt;
            _pose += _poseRate * dt;
        }
        Pose();
    }

    void Pose()
    {
        var p = GlobalPosition;
        GlobalTransform = new Transform3D(Basis.FromEuler(new Vector3(_pose.Y, Heading, _pose.Z)), new Vector3(p.X, _pose.X, p.Z));
    }

    /// <summary>
    /// The plane through the water under the points: heave, pitch and roll, and how fast they change for something moving
    /// at <paramref name="velocity"/>. Level at sea level when not floating; null without water or points.
    /// </summary>
    Vector3? Fit(Vector3 velocity, out Vector3 rate)
    {
        rate = Vector3.Zero;
        Water ??= GetTree().GetFirstNodeInGroup(Ocean.Group) as Ocean;
        if (Water == null || _points.Length == 0) return null;
        if (!Floating) return new Vector3(Water.GlobalPosition.Y + Draft, 0f, 0f);
        var right = new Vector3(Mathf.Cos(Heading), 0f, -Mathf.Sin(Heading));
        var back = new Vector3(Mathf.Sin(Heading), 0f, Mathf.Cos(Heading));
        var origin = GlobalPosition;
        for (int i = 0; i < _points.Length; i++) _world[i] = origin + right * _points[i].X + back * _points[i].Y;
        Water.SampleWater(_world, _water);
        for (int i = 0; i < _points.Length; i++)
        {
            var w = _water[i];
            // Rate of the surface height under a point moving with the floater: the water rises at Velocity.y while
            // its slope slides past at the floater's speed relative to the water's.
            float sx = -w.Normal.X / w.Normal.Y, sz = -w.Normal.Z / w.Normal.Y;
            _heights[i] = w.Height;
            _rises[i] = w.Velocity.Y + sx * (velocity.X - w.Velocity.X) + sz * (velocity.Z - w.Velocity.Z);
        }
        var fit = PlaneFit.Fit(_points, _heights, _rises);
        rate = new Vector3(fit.Rate.X, fit.Rate.Y, fit.Rate.Z);
        return new Vector3(fit.Heave + Draft, fit.Pitch, fit.Roll);
    }

    /// <summary>Points over the waterline footprint of every mesh under it, in its own frame (level, at its heading).</summary>
    Vec2[] FootprintPoints()
    {
        var toLocal = new Transform3D(new Basis(Vector3.Up, GlobalRotation.Y), GlobalPosition).AffineInverse();
        Aabb? box = null;
        foreach (var node in FindChildren("*", nameof(VisualInstance3D), true, false))
        {
            if (node is not VisualInstance3D v) continue;
            var b = toLocal * v.GlobalTransform * v.GetAabb();
            box = box is { } a ? a.Merge(b) : b;
        }
        if (box is not { } f) return new[] { Vec2.Zero };
        var centre = f.GetCenter();
        return PlaneFit.Footprint(new Vec2(centre.X, centre.Z), new Vec2(f.Size.X, f.Size.Z));
    }
}
