using Godot;

namespace Ocean;

/// <summary>
/// A boat that rides the swell: W/S throttle, A/D rudder, Shift for more speed. Floats on six points of its hull
/// (<see cref="Floater"/>: kinematic, no rigid body). Only steers while <see cref="Controlled"/>.
/// </summary>
public partial class Boat : Floater
{
    /// <summary>m/s.</summary>
    [Export] public float MaxSpeed { get; set; } = 14f;
    /// <summary>m/s².</summary>
    [Export] public float Acceleration { get; set; } = 4f;
    /// <summary>Speed lost per second when coasting, as a fraction.</summary>
    [Export] public float Drag { get; set; } = 0.35f;
    /// <summary>Degrees per second at full speed.</summary>
    [Export] public float TurnRate { get; set; } = 25f;
    [Export] public float BoostFactor { get; set; } = 3f;

    public bool Controlled { get; set; }
    public float Speed { get; private set; }

    /// <summary>
    /// Hull points in boat space (bow at −z): bow, stern, both sides forward and aft. The Kenney hull at x2.5 is
    /// 12 m wide and 33 m long; the points sit just inside the waterline.
    /// </summary>
    static readonly System.Numerics.Vector2[] Hull =
        [new(0f, -14f), new(0f, 14f), new(-5f, -6f), new(5f, -6f), new(-5.5f, 6f), new(5.5f, 6f)];
    public static ReadOnlySpan<System.Numerics.Vector2> HullPoints => Hull;

    public override void _Ready()
    {
        base._Ready();
        SetPoints(Hull);
    }

    public override void _Process(double delta)
    {
        float dt = Mathf.Min((float)delta, 0.1f);
        float throttle = 0f, rudder = 0f;
        if (Controlled)
        {
            if (Input.IsKeyPressed(Key.W)) throttle += 1f;
            if (Input.IsKeyPressed(Key.S)) throttle -= 0.5f;
            if (Input.IsKeyPressed(Key.A)) rudder += 1f;
            if (Input.IsKeyPressed(Key.D)) rudder -= 1f;
        }
        float max = MaxSpeed * (Controlled && Input.IsKeyPressed(Key.Shift) ? BoostFactor : 1f);

        if (throttle != 0f) Speed = Mathf.Clamp(Speed + throttle * Acceleration * dt, -0.3f * max, max);
        else Speed *= Mathf.Exp(-Drag * dt);
        if (throttle > 0f && Speed > max) Speed = max;

        // WHY: a rudder needs way on: steering scales with speed (and reverses going astern).
        float steer = Mathf.Clamp(Speed / MaxSpeed, -1f, 1f);
        Heading += Mathf.DegToRad(TurnRate * rudder * steer * dt);
        GlobalPosition += new Vector3(-Mathf.Sin(Heading), 0f, -Mathf.Cos(Heading)) * Speed * dt;
        base._Process(delta);
    }
}
