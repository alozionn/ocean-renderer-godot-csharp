using System.Numerics;

namespace Ocean;

/// <summary>Evaluating the selected waves: phases at a time, then heights, normals and velocities at points.</summary>
public sealed partial class WaveSampler
{
    /// <summary>Sets every cascade's simulation time (s).</summary>
    public void SetTime(double time)
    {
        for (int i = 0; i < _cascades.Length; i++) SetTime(i, time);
    }

    /// <summary>
    /// Sets one cascade's simulation time (its OceanCascade.Time, which already includes the time scale).
    /// </summary>
    public void SetTime(int cascade, double time)
    {
        var c = _cascades[cascade];
        if (c.Time == time) return;
        c.Time = time;
        Span<float> tau = stackalloc float[Lanes];
        for (int b = 0; b < c.Blocks.Length; b++)
        {
            for (int l = 0; l < Lanes; l++)
            {
                int i = b * Lanes + l;
                // WHY: wrapped in double: the phase grows without bound, float would lose it within minutes.
                tau[l] = i < c.Waves.Length
                    ? (float)Math.IEEERemainder(c.Waves[i].Omega * time + c.Waves[i].Phase, 2 * Math.PI)
                    : 0f;
            }
            c.Blocks[b].Tau = new Vector<float>(tau);
        }
    }

    public WaveSample Sample(Vector2 xz, double time)
    {
        SetTime(time);
        return Sample(xz);
    }

    public WaveSample Sample(Vector2 xz)
    {
        WaveSample s = default;
        Sample(new ReadOnlySpan<Vector2>(in xz), new Span<WaveSample>(ref s));
        return s;
    }

    /// <summary>Samples many points at the current time(s).</summary>
    public void Sample(ReadOnlySpan<Vector2> xz, Span<WaveSample> result)
    {
        int nc = _cascades.Length;
        Span<float> lx = stackalloc float[Math.Max(nc, 1)], lz = stackalloc float[Math.Max(nc, 1)];
        Span<float> calm = stackalloc float[Math.Max(nc, 1)];
        for (int i = 0; i < xz.Length; i++)
        {
            var target = xz[i];
            var p = target;
            // WHY: each cascade is periodic in its patch: evaluating it near the origin keeps k·p small in float.
            for (int c = 0; c < nc; c++)
            {
                double size = _cascades[c].PatchSize;
                double x = target.X - _cascades[c].TexelCentre, z = target.Y - _cascades[c].TexelCentre;
                lx[c] = (float)(x - size * Math.Floor(x / size));
                lz[c] = (float)(z - size * Math.Floor(z / size));
            }
            for (int it = 0; it < Iterations; it++)
            {
                CalmAt(p, calm);
                var d = p - target;
                Displacement(lx, lz, d, calm, out var disp, out float jxx, out float jxz, out float jzz);
                // WHY: solves p + D(p) = target: Newton with the displacement's Jacobian, a plain fixed-point step
                // near a fold, where the Jacobian is close to singular.
                var r = p + disp - target;
                float a = 1 + jxx, b = jxz, e = 1 + jzz, det = a * e - b * b;
                p -= det > 0.2f ? new Vector2(e * r.X - b * r.Y, a * r.Y - b * r.X) / det : r;
            }
            CalmAt(p, calm);
            result[i] = Evaluate(lx, lz, p - target, calm);
        }
    }

    void CalmAt(Vector2 p, Span<float> calm)
    {
        var shore = BodyLayer.Lookup(Floor, Bodies, p);
        for (int c = 0; c < calm.Length; c++) calm[c] = Calm.Factor(shore, c);
    }

    void Displacement(ReadOnlySpan<float> lx, ReadOnlySpan<float> lz, Vector2 offset, ReadOnlySpan<float> calm,
        out Vector2 disp, out float jxx, out float jxz, out float jzz)
    {
        float dx = 0, dz = 0;
        jxx = jxz = jzz = 0;
        for (int c = 0; c < _cascades.Length; c++)
        {
            var px = new Vector<float>(lx[c] + offset.X);
            var pz = new Vector<float>(lz[c] + offset.Y);
            Vector<float> sx = default, sz = default, sxx = default, sxz = default, szz = default;
            foreach (ref readonly var b in _cascades[c].Blocks.AsSpan())
            {
                SinCos(b.Kx * px + b.Kz * pz + b.Tau, out var sin, out var cos);
                sx += b.Ax * sin;
                sz += b.Az * sin;
                sxx += b.AxKx * cos;
                sxz += b.AxKz * cos;
                szz += b.AzKz * cos;
            }
            float k = calm[c];
            dx -= k * Vector.Sum(sx);
            dz -= k * Vector.Sum(sz);
            jxx -= k * Vector.Sum(sxx);
            jxz -= k * Vector.Sum(sxz);
            jzz -= k * Vector.Sum(szz);
        }
        disp = new Vector2(dx, dz);
    }

    WaveSample Evaluate(ReadOnlySpan<float> lx, ReadOnlySpan<float> lz, Vector2 offset, ReadOnlySpan<float> calm)
    {
        float y = 0, yx = 0, yz = 0, jxx = 0, jxz = 0, jzz = 0, vx = 0, vy = 0, vz = 0;
        for (int c = 0; c < _cascades.Length; c++)
        {
            var px = new Vector<float>(lx[c] + offset.X);
            var pz = new Vector<float>(lz[c] + offset.Y);
            Vector<float> sy = default, syx = default, syz = default, sxx = default, sxz = default, szz = default;
            Vector<float> svx = default, svy = default, svz = default;
            foreach (ref readonly var b in _cascades[c].Blocks.AsSpan())
            {
                SinCos(b.Kx * px + b.Kz * pz + b.Tau, out var sin, out var cos);
                sy += b.Ah * cos;
                syx += b.AhKx * sin;
                syz += b.AhKz * sin;
                sxx += b.AxKx * cos;
                sxz += b.AxKz * cos;
                szz += b.AzKz * cos;
                svx += b.AxW * cos;
                svy += b.AhW * sin;
                svz += b.AzW * cos;
            }
            float k = calm[c];
            y += k * Vector.Sum(sy);
            yx -= k * Vector.Sum(syx);
            yz -= k * Vector.Sum(syz);
            jxx -= k * Vector.Sum(sxx);
            jxz -= k * Vector.Sum(sxz);
            jzz -= k * Vector.Sum(szz);
            vx -= k * Vector.Sum(svx);
            vy -= k * Vector.Sum(svy);
            vz -= k * Vector.Sum(svz);
        }
        // WHY: the normal is the cross product of the displaced surface's tangents along the undisplaced x and z.
        var tx = new Vector3(1 + jxx, yx, jxz);
        var tz = new Vector3(jxz, yz, 1 + jzz);
        return new WaveSample
        {
            Height = y, Normal = Vector3.Normalize(Vector3.Cross(tz, tx)), Velocity = new Vector3(vx, vy, vz),
        };
    }

    /// <summary>
    /// sin and cos per lane: quadrant reduction to [-π/4, π/4], then Taylor polynomials (error below 4e-7).
    /// </summary>
    internal static void SinCos(Vector<float> x, out Vector<float> sin, out Vector<float> cos)
    {
        var j = Vector.Floor(x * new Vector<float>(2f / MathF.PI) + new Vector<float>(0.5f));
        var r = x - j * new Vector<float>(1.5707963705062866f) - j * new Vector<float>(-4.371139e-8f);
        var r2 = r * r;
        var s = r + r * r2
            * (new Vector<float>(-1f / 6f) + r2 * (new Vector<float>(1f / 120f) + r2 * new Vector<float>(-1f / 5040f)));
        var c = Vector<float>.One + r2 * (new Vector<float>(-0.5f) + r2 * (new Vector<float>(1f / 24f)
            + r2 * (new Vector<float>(-1f / 720f) + r2 * new Vector<float>(1f / 40320f))));
        var q = Vector.ConvertToInt32(j);
        var odd = Vector.Equals(q & Vector<int>.One, Vector<int>.One);
        var two = new Vector<int>(2);
        sin = Vector.AsVectorSingle(
            Vector.AsVectorInt32(Vector.ConditionalSelect(odd, c, s)) ^ Vector.ShiftLeft(q & two, 30));
        cos = Vector.AsVectorSingle(Vector.AsVectorInt32(Vector.ConditionalSelect(odd, s, c))
            ^ Vector.ShiftLeft((q + Vector<int>.One) & two, 30));
    }
}
