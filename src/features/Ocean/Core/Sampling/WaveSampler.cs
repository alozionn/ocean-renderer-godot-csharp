using System.Numerics;

namespace Ocean;

/// <summary>
/// The water at one world xz: height above sea level, surface normal and the velocity of the surface water.
/// </summary>
public struct WaveSample
{
    public float Height;
    public Vector3 Normal;
    /// <summary>Orbital velocity of the surface water there (m/s); Y is how fast it rises.</summary>
    public Vector3 Velocity;
}

/// <summary>
/// CPU re-evaluation of the strongest waves of the GPU spectrum, for gameplay: floating objects, buoys, splashes.
/// Takes the N largest components of a cascade's initial spectrum (same seed, phases and conventions as
/// spectrum.glsl / fft.glsl) and sums them analytically, so it follows the swell exactly but not the fine chop.
/// Each texel k contributes a(k) cos(k·p + ωt + φ) to the height and −a(k)·λ·(k/|k|) sin(...) to the horizontal
/// displacement, where a = 2|h0(k)| and p is the undisplaced position. The water over a world xz belongs to the p
/// that the choppy displacement moves onto it, found by a few Newton steps. This half selects and packs the waves;
/// WaveSampler.Sampling.cs evaluates them.
/// </summary>
public sealed partial class WaveSampler
{
    /// <summary>One SIMD vector of components; padding lanes have zero amplitude.</summary>
    struct Block
    {
        public Vector<float> Kx, Kz, Tau, Ah, Ax, Az, AhKx, AhKz, AxKx, AxKz, AzKz, AhW, AxW, AzW;
    }

    /// <summary>A selected texel: wave vector, angular frequency, amplitude 2|h0| and phase of h0.</summary>
    internal readonly record struct Wave(float Kx, float Kz, float Omega, float Amplitude, double Phase);

    sealed class Cascade
    {
        public CascadeConfig Spectrum = new();
        public int Resolution, Count;
        public Wave[] Waves = [];
        public float CapturedEnergy;
        public Block[] Blocks = [];
        public double Time = double.NaN;
        public float PatchSize;
        /// <summary>
        /// The shader samples the texture at grid / patch size, so texel i (the FFT at i * size / N) shows at its
        /// centre.
        /// </summary>
        public float TexelCentre;
    }

    static readonly int Lanes = Vector<float>.Count;
    Cascade[] _cascades = [];

    /// <summary>Newton steps that undo the choppy displacement (0: the height at the undisplaced point).</summary>
    public int Iterations { get; set; } = 2;
    /// <summary>The ground under the water; null: deep open sea everywhere.</summary>
    public SeaFloor? Floor { get; set; }
    /// <summary>Stationary bodies folded over the floor (their lee calms the waves); null: none.</summary>
    public BodyLayer? Bodies { get; set; }
    /// <summary>The shader's shallow-water calming (shore.gdshaderinc shore_calm).</summary>
    public ShoreCalm Calm { get; set; } = ShoreCalm.Default;

    public int CascadeCount => _cascades.Length;
    /// <summary>Components summed for a cascade.</summary>
    public int Count(int cascade) => _cascades[cascade].Waves.Length;
    /// <summary>Share of the cascade's height variance the selected components carry (0-1).</summary>
    public float CapturedEnergy(int cascade) => _cascades[cascade].CapturedEnergy;
    internal IReadOnlyList<Wave> Waves(int cascade) => _cascades[cascade].Waves;

    /// <summary>
    /// Follows a config: re-selects a cascade's components when its spectrum, the resolution or the count changed
    /// (tens of ms), otherwise only rescales them (height scale, choppiness). counts[i]: components of cascade i.
    /// </summary>
    public void Configure(OceanConfig config, ReadOnlySpan<int> counts)
    {
        int n = Math.Min(counts.Length, config.Cascades.Length);
        while (n > 0 && counts[n - 1] <= 0) n--;
        if (_cascades.Length != n)
        {
            var next = new Cascade[n];
            for (int i = 0; i < n; i++) next[i] = i < _cascades.Length ? _cascades[i] : new Cascade();
            _cascades = next;
        }
        for (int i = 0; i < n; i++)
        {
            var c = _cascades[i];
            var s = config.Cascades[i];
            int count = Math.Max(counts[i], 0);
            var o = c.Spectrum;
            bool sameSpectrum = o.PatchSize == s.PatchSize && o.WindSpeed == s.WindSpeed
                && o.WindDirection == s.WindDirection && o.Fetch == s.Fetch && o.Suppression == s.Suppression;
            if (c.Resolution != config.Resolution || c.Count != count || !sameSpectrum)
            {
                c.Waves = Select(s, config.Resolution, InitialSpectrum.CascadeSeed(i), count, out c.CapturedEnergy);
                c.Resolution = config.Resolution;
                c.Count = count;
            }
            c.Spectrum = new()
            {
                PatchSize = s.PatchSize, WindSpeed = s.WindSpeed, WindDirection = s.WindDirection, Fetch = s.Fetch,
                Suppression = s.Suppression,
            };
            c.PatchSize = s.PatchSize;
            c.TexelCentre = 0.5f * s.PatchSize / config.Resolution;
            c.Blocks = Pack(c.Waves, s.HeightScale, s.HeightScale * s.Choppiness);
            c.Time = double.NaN;
        }
    }

    /// <summary>
    /// Sums exactly these components for a cascade (tests, GPU checks). The next <see cref="Configure"/> re-selects.
    /// </summary>
    internal void Use(int cascade, Wave[] waves, float patchSize, float height, float chop, float texelCentre = 0f)
    {
        if (_cascades.Length <= cascade) Array.Resize(ref _cascades, cascade + 1);
        for (int i = 0; i < _cascades.Length; i++) _cascades[i] ??= new Cascade();
        var c = _cascades[cascade];
        c.Waves = waves;
        c.Resolution = -1;
        c.PatchSize = patchSize;
        c.TexelCentre = texelCentre;
        c.Blocks = Pack(waves, height, height * chop);
        c.Time = double.NaN;
    }

    /// <summary>
    /// The count largest |h0(k)| of an N x N spectrum. Only texels up to 8x the peak wavenumber (at least 32) are
    /// searched: beyond that every amplitude is far below the swell's (the tests check this against the full grid).
    /// </summary>
    internal static Wave[] Select(CascadeConfig s, int n, uint seed, int count, out float captured, int window = 0)
    {
        float dir = s.WindDirection * MathF.PI / 180f;
        var spectrum = new WaveSpectrum(s.PatchSize, s.WindSpeed, dir, s.Fetch, s.Suppression);
        if (window <= 0)
        {
            double kp = Math.Pow(Jonswap.PeakAngularFrequency(s.WindSpeed, s.Fetch), 2) / Jonswap.G;
            window = (int)Math.Ceiling(8 * kp * s.PatchSize / (2 * Math.PI));
            window = Math.Max(window, 32);
        }
        window = Math.Min(window, n / 2 - 1);
        var best = new PriorityQueue<Wave, float>(count + 1);
        double total = 0, kept = 0;
        for (int my = -window; my <= window; my++)
            for (int mx = -window; mx <= window; mx++)
            {
                float kx = 2f * MathF.PI * mx / s.PatchSize, kz = 2f * MathF.PI * my / s.PatchSize;
                float amp = InitialSpectrum.Amplitude(kx, kz, spectrum);
                if (amp == 0) continue;
                // WHY: h0 = gaussian * amp / sqrt 2, so a = 2|h0| = sqrt 2 * amp * |gaussian|.
                var g = InitialSpectrum.Gaussian((mx + n) % n, (my + n) % n, seed) * (amp * MathF.Sqrt(2f));
                float a = g.Length();
                total += (double)a * a;
                if (count == 0) continue;
                if (best.Count == count)
                {
                    best.TryPeek(out _, out float smallest);
                    if (a <= smallest) continue;
                    best.Dequeue();
                }
                float omega = MathF.Sqrt((float)Jonswap.G * MathF.Sqrt(kx * kx + kz * kz));
                best.Enqueue(new Wave(kx, kz, omega, a, Math.Atan2(g.Y, g.X)), a);
            }
        var waves = new Wave[best.Count];
        for (int i = waves.Length - 1; i >= 0; i--)
        {
            waves[i] = best.Dequeue();
            kept += (double)waves[i].Amplitude * waves[i].Amplitude;
        }
        captured = total > 0 ? (float)(kept / total) : 1f;
        return waves;
    }

    static Block[] Pack(Wave[] waves, float height, float chop)
    {
        var blocks = new Block[(waves.Length + Lanes - 1) / Lanes];
        var f = new float[Lanes * 13];
        for (int b = 0; b < blocks.Length; b++)
        {
            Array.Clear(f);
            for (int l = 0; l < Lanes && b * Lanes + l < waves.Length; l++)
            {
                var w = waves[b * Lanes + l];
                float k = MathF.Sqrt(w.Kx * w.Kx + w.Kz * w.Kz);
                float ah = w.Amplitude * height, ax = w.Amplitude * chop * w.Kx / k, az = w.Amplitude * chop * w.Kz / k;
                float[] v =
                [
                    w.Kx, w.Kz, ah, ax, az, ah * w.Kx, ah * w.Kz, ax * w.Kx, ax * w.Kz, az * w.Kz,
                    ah * w.Omega, ax * w.Omega, az * w.Omega,
                ];
                for (int i = 0; i < v.Length; i++) f[i * Lanes + l] = v[i];
            }
            Vector<float> V(int i) => new(f, i * Lanes);
            blocks[b] = new Block
            {
                Kx = V(0), Kz = V(1), Ah = V(2), Ax = V(3), Az = V(4), AhKx = V(5), AhKz = V(6),
                AxKx = V(7), AxKz = V(8), AzKz = V(9), AhW = V(10), AxW = V(11), AzW = V(12),
            };
        }
        return blocks;
    }
}
