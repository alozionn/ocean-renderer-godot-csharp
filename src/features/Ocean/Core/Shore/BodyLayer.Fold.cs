using System.Numerics;

namespace Ocean;

/// <summary>Building a <see cref="BodyLayer"/>: which pages the bodies reach, and each body folded into them.</summary>
public sealed partial class BodyLayer
{
    /// <summary>
    /// Folds the stationary bodies over the terrain (null: deep open sea). <paramref name="waveDirection"/> is the way
    /// the swell travels (world xz), for the lee. Null when no stationary body is given.
    /// </summary>
    public static BodyLayer? Build(SeaFloor? terrain, IEnumerable<WaterBody> bodies, Vector2 waveDirection,
        float pageSize = DefaultPageSize, int cells = DefaultCells, int maxIndexCells = 1 << 20)
    {
        if (pageSize <= 0f || cells < 1)
            throw new ArgumentException("Pages need a positive size and at least one cell.");
        waveDirection = waveDirection.LengthSquared() > 1e-12f ? Vector2.Normalize(waveDirection) : Vector2.UnitX;
        var list = new List<(WaterBody Body, Vector2 Min, Vector2 Max)>();
        foreach (var b in bodies)
            if (b.Stationary && b.Length > 0f && b.Beam > 0f)
            {
                var c = b.Clone();
                var (min, max) = Coverage(c, waveDirection);
                list.Add((c, min, max));
            }
        if (list.Count == 0) return null;

        var lo = new Vector2(float.MaxValue);
        var hi = new Vector2(float.MinValue);
        foreach (var (_, min, max) in list)
        {
            lo = Vector2.Min(lo, min);
            hi = Vector2.Max(hi, max);
        }
        int x0 = (int)MathF.Floor(lo.X / pageSize), z0 = (int)MathF.Floor(lo.Y / pageSize);
        int width = (int)MathF.Floor(hi.X / pageSize) - x0 + 1, depth = (int)MathF.Floor(hi.Y / pageSize) - z0 + 1;
        if ((long)width * depth > maxIndexCells)
            throw new ArgumentException(
                $"Bodies spread over {width} x {depth} pages of {pageSize} m; more than {maxIndexCells} index cells.");

        var index = new int[width * depth];
        var pageBodies = new List<List<int>>();
        var pageCells = new List<int>();
        for (int i = 0; i < list.Count; i++)
        {
            var (_, min, max) = list[i];
            int ax = (int)MathF.Floor(min.X / pageSize) - x0, bx = (int)MathF.Floor(max.X / pageSize) - x0;
            int az = (int)MathF.Floor(min.Y / pageSize) - z0, bz = (int)MathF.Floor(max.Y / pageSize) - z0;
            for (int z = az; z <= bz; z++)
            for (int x = ax; x <= bx; x++)
            {
                int cell = z * width + x;
                if (index[cell] == 0)
                {
                    pageBodies.Add([]);
                    pageCells.Add(cell);
                    index[cell] = pageBodies.Count;
                }
                pageBodies[index[cell] - 1].Add(i);
            }
        }

        int count = pageBodies.Count, samples = cells + 1;
        int perRow = (int)MathF.Ceiling(MathF.Sqrt(count));
        int atlasWidth = perRow * samples, atlasHeight = (count + perRow - 1) / perRow * samples;
        var atlas = new float[atlasWidth * atlasHeight * 4];
        var origin = new Vector2(x0 * pageSize, z0 * pageSize);
        float step = pageSize / cells;
        for (int p = 0; p < count; p++)
        {
            var corner = origin + new Vector2(pageCells[p] % width, pageCells[p] / width) * pageSize;
            int tx = p % perRow * samples, tz = p / perRow * samples;
            var near = pageBodies[p];
            for (int j = 0; j < samples; j++)
            for (int i = 0; i < samples; i++)
            {
                var xz = corner + new Vector2(i, j) * step;
                var point = terrain?.Sample(xz) ?? ShorePoint.Deep;
                point = Fold(point, xz, near, list, waveDirection);
                int o = ((tz + j) * atlasWidth + tx + i) * 4;
                atlas[o] = point.Depth;
                atlas[o + 1] = point.Distance;
                atlas[o + 2] = point.Open;
                atlas[o + 3] = point.Shelter;
            }
        }
        return new BodyLayer(pageSize, cells, origin, width, depth, index, count, perRow, atlas);
    }

    /// <summary>Where a body changes anything: its footprint plus reach and skirt, and its lee downwind.</summary>
    static (Vector2 Min, Vector2 Max) Coverage(WaterBody b, Vector2 wave)
    {
        var (_, far) = Blend(b);
        float grow = MathF.Max(far, b.Skirt);
        var half = new Vector2(b.HalfExtent(Vector2.UnitX), b.HalfExtent(Vector2.UnitY)) + new Vector2(grow);
        var min = b.Position - half;
        var max = b.Position + half;
        if (b.Lee > 0f)
        {
            var (along, across, length) = LeeShape(b, wave);
            var side = new Vector2(-wave.Y, wave.X) * (across * 1.2f + 0.5f);
            var end = b.Position + wave * (along + length);
            foreach (var corner in new[] { b.Position + side, b.Position - side, end + side, end - side })
            {
                min = Vector2.Min(min, corner);
                max = Vector2.Max(max, corner);
            }
        }
        return (min, max);
    }

    /// <summary>
    /// The body's distance takes over within its reach and hands back to the terrain's by 1.5 × reach + 1 m.
    /// </summary>
    static (float Near, float Far) Blend(WaterBody b) => (b.EffectiveReach, 1.5f * b.EffectiveReach + 1f);

    /// <summary>Half depth along the waves, half width across them, and lee length.</summary>
    static (float Along, float Across, float Length) LeeShape(WaterBody b, Vector2 wave)
    {
        float across = b.HalfExtent(new Vector2(-wave.Y, wave.X));
        return (b.HalfExtent(wave), across, b.LeeLength * 2f * across);
    }

    /// <summary>
    /// Merges the listed bodies into a ground sample: shallowest depth, nearest waterline, strongest lee.
    /// </summary>
    static ShorePoint Fold(ShorePoint ground, Vector2 xz, List<int> near,
        List<(WaterBody Body, Vector2 Min, Vector2 Max)> all, Vector2 wave)
    {
        float depth = ground.Depth, distance = ground.Distance, open = ground.Open, shelter = ground.Shelter;
        foreach (int i in near)
        {
            var (b, min, max) = all[i];
            if (xz.X < min.X || xz.Y < min.Y || xz.X > max.X || xz.Y > max.Y) continue;
            float s = b.SignedDistance(xz);
            bool grounded = ground.Depth <= b.Draft;
            if (s <= 0f)
            {
                if (grounded)
                {
                    // WHY: land for breaking and foam, but the waves keep running: the body hides the water inside it,
                    // and cutting them here tore the mesh into a wall around it.
                    depth = MathF.Min(depth, -b.Top);
                }
            }
            else if (grounded && b.Skirt > 0f)
                depth = MathF.Min(depth, ground.Depth * MathF.Min(s / b.Skirt, 1f));

            // WHY: only a body that stands out of the water has a waterline; a submerged one only makes it shallow.
            if (b.Top > 0f)
            {
                var (r0, r1) = Blend(b);
                float w = Smoothstep(r0, r1, s);
                distance = MathF.Min(distance, s + (ground.Distance - s) * w);
            }

            if (b.Lee > 0f)
            {
                var (along, across, length) = LeeShape(b, wave);
                var d = xz - b.Position;
                float u = Vector2.Dot(d, wave), v = MathF.Abs(d.X * -wave.Y + d.Y * wave.X);
                float behind = MathF.Max(u - along, 0f);
                // WHY: the shadow narrows downwind as the waves bend back into it, and fades in alongside the body.
                float width = across * (1f - 0.5f * behind / length);
                float lee = b.Lee * (1f - Smoothstep(0.6f * width, 1.2f * width + 0.5f, v))
                    * Math.Clamp((u + along) / (2f * along + 1e-3f), 0f, 1f) * (1f - Smoothstep(0f, length, behind));
                shelter = MathF.Max(shelter, lee);
            }
        }
        return new ShorePoint(depth, distance, open, shelter);
    }

    static float Smoothstep(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
