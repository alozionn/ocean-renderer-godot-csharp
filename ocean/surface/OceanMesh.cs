using Godot;

namespace Ocean;

/// <summary>Builds the camera-centred ring grid as an ArrayMesh.</summary>
internal static class OceanMesh
{
    public const float SnapStep = 0.25f;
    public const int LinearRings = 32;
    /// <summary>
    /// The outermost ring is pushed out this many times further: a skirt of flat, fogged water out to the horizon, so
    /// a high camera sees no strip of sky under it. The waves have faded out long before (fade_swell).
    /// </summary>
    const float Skirt = 4f;
    /// <summary>Room around the grid for the waves' displacement (m).</summary>
    const float ReachXz = 32f, ReachY = 64f;

    /// <summary>
    /// Linear rings at <see cref="SnapStep"/> spacing out to 8 m, then geometric to
    /// <paramref name="outerHalfSize"/>, then the skirt.
    /// </summary>
    public static ArrayMesh Create(int rings, float outerHalfSize)
    {
        var (positions, indices) = RingLayout.Build(rings, LinearRings, SnapStep, outerHalfSize);
        var vertices = new Vector3[positions.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            var p = positions[i];
            float scale = MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y)) >= outerHalfSize * 0.999f ? Skirt : 1f;
            vertices[i] = new Vector3(p.X * scale, 0, p.Y * scale);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        float xz = outerHalfSize * Skirt + ReachXz;
        var mesh = new ArrayMesh
        {
            CustomAabb = new Aabb(new Vector3(-xz, -ReachY, -xz), new Vector3(2 * xz, 2 * ReachY, 2 * xz)),
        };
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
