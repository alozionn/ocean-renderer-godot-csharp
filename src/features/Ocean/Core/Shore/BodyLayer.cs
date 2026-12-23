using System.Numerics;

namespace Ocean;

/// <summary>
/// What the shore shader reads at one point: the sea floor texture's channels plus the lee of bodies. Depth is the
/// water over the ground or a body (breaking, contact foam); WaveDepth is the terrain's alone, and calms the
/// waves: a rock or a reef is too small to calm a swell, it breaks it.
/// </summary>
public readonly record struct ShorePoint(float Depth, float Distance, float Open, float Shelter)
{
    /// <summary>Deep open sea: what the shader reports without a sea floor or bodies.</summary>
    public static readonly ShorePoint Deep = new(1e4f, 1e4f, 1f, 0f);

    /// <summary>Water depth over the terrain alone (m), for the wave calm. Defaults to <see cref="Depth"/>.</summary>
    public float WaveDepth { get; init; } = Depth;
}

/// <summary>
/// Stationary <see cref="WaterBody"/>s folded into the shore data: a sparse set of fine pages (16 m, 0.25 m samples
/// by default) around the bodies, each holding the terrain's sea floor with the bodies merged in (depth, signed
/// distance to the nearest shore or waterline, open sea, lee shelter). The shader looks a page up first and falls back
/// to the coarse sea floor, so islands and props take the same shore path. Rebuilt on its own when bodies change;
/// the terrain's <see cref="SeaFloor"/> is only sampled, never rebuilt. Building it is in BodyLayer.Fold.cs.
/// </summary>
public sealed partial class BodyLayer
{
    public const float DefaultPageSize = 16f;
    public const int DefaultCells = 64;

    /// <summary>Page side in metres.</summary>
    public float PageSize { get; }
    /// <summary>
    /// Cells per page side; a page holds <see cref="Samples"/>² samples, edges shared with its neighbours.
    /// </summary>
    public int Cells { get; }
    public int Samples => Cells + 1;
    /// <summary>World xz of index cell (0, 0)'s corner: a multiple of the page size.</summary>
    public Vector2 Origin { get; }
    public int IndexWidth { get; }
    public int IndexDepth { get; }
    /// <summary>Per index cell (row-major along z): page number + 1, or 0 where no body reaches.</summary>
    public int[] Index { get; }
    public int PageCount { get; }
    public int PagesPerRow { get; }
    public int AtlasWidth => PagesPerRow * Samples;
    public int AtlasHeight => (PageCount + PagesPerRow - 1) / PagesPerRow * Samples;
    /// <summary>RGBA floats per atlas texel: depth, distance, open, shelter.</summary>
    public float[] Atlas { get; }

    BodyLayer(float pageSize, int cells, Vector2 origin, int indexWidth, int indexDepth, int[] index, int pageCount,
        int pagesPerRow, float[] atlas)
    {
        PageSize = pageSize;
        Cells = cells;
        Origin = origin;
        IndexWidth = indexWidth;
        IndexDepth = indexDepth;
        Index = index;
        PageCount = pageCount;
        PagesPerRow = pagesPerRow;
        Atlas = atlas;
    }

    /// <summary>
    /// The page's sample there, bilinear like the shader; false where no page is (the coarse sea floor applies).
    /// </summary>
    public bool TrySample(Vector2 xz, out ShorePoint point)
    {
        point = default;
        var cell = (xz - Origin) / PageSize;
        int cx = (int)MathF.Floor(cell.X), cz = (int)MathF.Floor(cell.Y);
        if (cx < 0 || cz < 0 || cx >= IndexWidth || cz >= IndexDepth) return false;
        int page = Index[cz * IndexWidth + cx] - 1;
        if (page < 0) return false;
        float fx = (cell.X - cx) * Cells, fz = (cell.Y - cz) * Cells;
        int ix = Math.Min((int)fx, Cells - 1), iz = Math.Min((int)fz, Cells - 1);
        float tx = fx - ix, tz = fz - iz;
        int baseX = page % PagesPerRow * Samples + ix, baseZ = page / PagesPerRow * Samples + iz;
        float Channel(int c)
        {
            int a = (baseZ * AtlasWidth + baseX) * 4 + c, b = a + AtlasWidth * 4;
            float top = Atlas[a] + (Atlas[a + 4] - Atlas[a]) * tx, bottom = Atlas[b] + (Atlas[b + 4] - Atlas[b]) * tx;
            return top + (bottom - top) * tz;
        }
        point = new ShorePoint(Channel(0), Channel(1), Channel(2), Channel(3));
        return true;
    }

    /// <summary>
    /// What the shader reads at a world xz: a body page if one is there, else the sea floor, else deep sea. The wave
    /// depth is always the terrain's.
    /// </summary>
    public static ShorePoint Lookup(SeaFloor? floor, BodyLayer? bodies, Vector2 xz)
    {
        var ground = floor?.Sample(xz) ?? ShorePoint.Deep;
        if (bodies != null && bodies.TrySample(xz, out var p)) return p with { WaveDepth = ground.Depth };
        return ground;
    }
}
