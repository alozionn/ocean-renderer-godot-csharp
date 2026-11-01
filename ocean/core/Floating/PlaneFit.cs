#nullable disable
using System;
using System.Numerics;

namespace Ocean.Core.Floating;

/// <summary>
/// How a floating thing sits: heave (world y of its origin's water), pitch and roll (radians, as Godot's Euler x and z with
/// the bow at −z), and how fast each changes.
/// </summary>
public readonly record struct FloatPose(Vector3 Pose, Vector3 Rate)
{
    public float Heave => Pose.X;
    public float Pitch => Pose.Y;
    public float Roll => Pose.Z;
}

/// <summary>
/// Least-squares plane through water heights under points of a floating thing, in its own frame (x to starboard, z aft):
/// h = a + b·x + c·z. Any points: one gives heave only, points on a line tilt only along it.
/// </summary>
public static class PlaneFit
{
    /// <summary>
    /// The plane through <paramref name="heights"/> at <paramref name="points"/>, and its rate of change from
    /// <paramref name="rises"/> (how fast the water rises under each point as the thing moves).
    /// </summary>
    public static FloatPose Fit(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> heights, ReadOnlySpan<float> rises)
    {
        var (a, b, c) = Solve(points, heights);
        var (da, db, dc) = Solve(points, rises);
        // pitch = atan(−c), roll = atan(b); their rates by the chain rule.
        return new FloatPose(
            new Vector3(a, MathF.Atan(-c), MathF.Atan(b)),
            new Vector3(da, -dc / (1f + c * c), db / (1f + b * b)));
    }

    /// <summary>Plane coefficients (a at the origin, b per metre of x, c per metre of z) through values at points.</summary>
    static (float A, float B, float C) Solve(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> values)
    {
        int n = points.Length;
        if (n == 0) return default;
        Vector2 mean = default;
        float mv = 0f;
        for (int i = 0; i < n; i++)
        {
            mean += points[i];
            mv += values[i];
        }
        mean /= n;
        mv /= n;
        float xx = 0f, zz = 0f, xz = 0f, xv = 0f, zv = 0f;
        for (int i = 0; i < n; i++)
        {
            var d = points[i] - mean;
            float v = values[i] - mv;
            xx += d.X * d.X;
            zz += d.Y * d.Y;
            xz += d.X * d.Y;
            xv += d.X * v;
            zv += d.Y * v;
        }
        float b = 0f, c = 0f, spread = xx + zz;
        float det = xx * zz - xz * xz;
        if (det > 1e-6f * spread * spread)
        {
            b = (zz * xv - xz * zv) / det;
            c = (xx * zv - xz * xv) / det;
        }
        else if (spread > 1e-6f)
        {
            // On a line: the slope along it, none across.
            float angle = 0.5f * MathF.Atan2(2f * xz, xx - zz);
            var u = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            float along = u.X * u.X * xx + 2f * u.X * u.Y * xz + u.Y * u.Y * zz;
            float slope = (u.X * xv + u.Y * zv) / along;
            b = slope * u.X;
            c = slope * u.Y;
        }
        return (mv - b * mean.X - c * mean.Y, b, c);
    }

    /// <summary>
    /// Points for a footprint of <paramref name="size"/> (x by z, metres) centred at <paramref name="centre"/>: the
    /// corners just inside it, collapsing to two along a thin axis and one for something small.
    /// </summary>
    public static Vector2[] Footprint(Vector2 centre, Vector2 size, float smallest = 1.5f)
    {
        float hx = size.X > smallest ? 0.4f * size.X : 0f, hz = size.Y > smallest ? 0.4f * size.Y : 0f;
        if (hx == 0f && hz == 0f) return new[] { centre };
        if (hx == 0f) return new[] { centre + new Vector2(0f, -hz), centre + new Vector2(0f, hz) };
        if (hz == 0f) return new[] { centre + new Vector2(-hx, 0f), centre + new Vector2(hx, 0f) };
        return new[]
        {
            centre + new Vector2(-hx, -hz), centre + new Vector2(hx, -hz),
            centre + new Vector2(-hx, hz), centre + new Vector2(hx, hz),
        };
    }
}
