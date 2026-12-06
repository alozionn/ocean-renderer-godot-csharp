using Godot;

namespace Ocean;

/// <summary>
/// GPU self-tests with readback (section 15.2). Each check prints PASS/FAIL. The water sampler check is in
/// GpuChecks.WaterSampler.cs.
/// </summary>
internal static partial class GpuChecks
{
    public static bool Run(OceanPipelines pipelines)
    {
        bool ok = true;
        ok &= Report("spectrum vs CPU", SpectrumVsCpu(pipelines));
        ok &= Report("single wave", SingleWave(pipelines));
        ok &= Report("phase step after 10 h", LongSessionStep(pipelines));
        ok &= Report("mip chain of a constant", MipConstant(pipelines));
        return ok;
    }

    public static bool Report(string name, (bool ok, string detail) r)
    {
        GD.Print($"{(r.ok ? "PASS" : "FAIL")} {name}: {r.detail}");
        return r.ok;
    }

    static (bool, string) SpectrumVsCpu(OceanPipelines p)
    {
        const int n = 512;
        var c = OceanConfig.Default.Cascades[0];
        var cascade = new OceanCascade(p, 0, n);
        var rd = p.Rd;
        long list = rd.ComputeListBegin();
        cascade.RecordSpectrum(list, c);
        rd.ComputeListEnd();
        float[] gpu = Floats(rd.TextureGetData(cascade.H0, 0));
        cascade.Free();

        var rng = new Random(1234);
        double worst = 0;
        for (int s = 0; s < 64; s++)
        {
            int x = rng.Next(n), y = rng.Next(n);
            // WHY: include the energetic low frequencies
            if (s < 8) { x = rng.Next(1, 12); y = rng.Next(1, 12); }
            var spectrum = new WaveSpectrum(
                c.PatchSize, c.WindSpeed, Mathf.DegToRad(c.WindDirection), c.Fetch, c.Suppression);
            var cpu = InitialSpectrum.Texel(x, y, n, spectrum, InitialSpectrum.CascadeSeed(0));
            int o = (y * n + x) * 4;
            var g = new System.Numerics.Vector4(gpu[o], gpu[o + 1], gpu[o + 2], gpu[o + 3]);
            float norm = cpu.Length();
            if (norm < 1e-12f && g.Length() < 1e-12f) continue;
            worst = Math.Max(worst, (g - cpu).Length() / Math.Max(norm, 1e-12f));
        }
        return (worst < 1e-3, $"worst relative error {worst:E2} over 64 texels");
    }

    static (bool, string) SingleWave(OceanPipelines p)
    {
        const int n = 512, m = 4;
        const float L = 100f, a = 0.5f, chop = 0.8f, t = 0.37f;
        var rd = p.Rd;
        var cascade = new OceanCascade(p, 0, n);
        var h0 = new float[n * n * 4];
        h0[m * 4] = a / 2;
        h0[(n - m) * 4 + 2] = a / 2;
        rd.TextureUpdate(cascade.H0, 0, Bytes(h0));
        cascade.Time = t;
        long list = rd.ComputeListBegin();
        cascade.RecordTick(list, new CascadeConfig { PatchSize = L, HeightScale = 1, Choppiness = chop });
        rd.ComputeListEnd();
        float[] disp = Halves(rd.TextureGetData(cascade.Displacement, 0));
        float[] slope = Halves(rd.TextureGetData(cascade.Slope, 0));
        cascade.Free();

        float k = 2 * Mathf.Pi * m / L, w = Mathf.Sqrt(9.81f * k);
        double eD = 0, eS = 0, eJ = 0, minJ = double.MaxValue;
        bool sharpens = true;
        foreach (int y in new[] { 0, 77, 300 })
            for (int x = 0; x < n; x++)
            {
                float th = k * x * L / n + w * t;
                float dy = a * Mathf.Cos(th), dx = -chop * a * Mathf.Sin(th), jxx = 1 - chop * a * k * Mathf.Cos(th);
                float sx = -a * k * Mathf.Sin(th) / Mathf.Max(jxx, 0.25f);
                int o = (y * n + x) * 4;
                eD = Math.Max(eD, Math.Abs(disp[o] - dx));
                eD = Math.Max(eD, Math.Max(Math.Abs(disp[o + 1] - dy), Math.Abs(disp[o + 2])));
                eS = Math.Max(eS, Math.Max(Math.Abs(slope[o] - sx), Math.Abs(slope[o + 1])));
                eJ = Math.Max(eJ, Math.Abs(disp[o + 3] - jxx));
                minJ = Math.Min(minJ, disp[o + 3]);
                // WHY: Near a crest (dy > 0.9a) points must move towards it: dx has the sign of -sin(th).
                if (dy > 0.9f * a && Mathf.Abs(dx) > 0.01f && Mathf.Sign(disp[o]) != Mathf.Sign(dx)) sharpens = false;
            }
        double expectedMinJ = 1 - chop * k * a;
        bool ok = eD < 1e-3 && eS < 1e-3 && eJ < 2e-3 && sharpens && Math.Abs(minJ - expectedMinJ) < 2e-3;
        return (ok, $"displacement {eD:E2} m, slope {eS:E2}, J {eJ:E2}, min J {minJ:F4} (expected {expectedMinJ:F4})," +
            $" crests sharpen: {sharpens}");
    }

    /// <summary>
    /// A fast single wave (2 cm, about 11 rad/s) ten hours in: the phase it advances in one 60 Hz tick, read back from
    /// two ticks, must match ω·dt. A plain float clock there steps by 4 ms and missed by about 0.02 rad.
    /// </summary>
    static (bool, string) LongSessionStep(OceanPipelines p)
    {
        const int n = 512, m = 200;
        const float L = 100f, a = 0.1f;
        const double t0 = 36_000.37, dt = 1.0 / 60.0;
        var rd = p.Rd;
        var cascade = new OceanCascade(p, 0, n);
        var h0 = new float[n * n * 4];
        h0[m * 4] = a / 2;
        h0[(n - m) * 4 + 2] = a / 2;
        rd.TextureUpdate(cascade.H0, 0, Bytes(h0));
        var config = new CascadeConfig { PatchSize = L, HeightScale = 1, Choppiness = 1 };
        double[] Phases(double t)
        {
            cascade.Time = t;
            long list = rd.ComputeListBegin();
            cascade.RecordTick(list, config);
            rd.ComputeListEnd();
            float[] disp = Halves(rd.TextureGetData(cascade.Displacement, 0));
            var th = new double[n];
            // WHY: dy = a cos θ, dx = -a sin θ
            for (int x = 0; x < n; x++) th[x] = Math.Atan2(-disp[x * 4], disp[x * 4 + 1]);
            return th;
        }
        double[] before = Phases(t0), after = Phases(t0 + dt);
        cascade.Free();
        double k = 2 * Math.PI * m / L, expected = Math.Sqrt(9.81 * k) * dt, sum = 0;
        for (int x = 0; x < n; x++) sum += Math.IEEERemainder(after[x] - before[x], 2 * Math.PI);
        double step = sum / n, error = Math.Abs(step - expected);
        return (error < 2e-3, $"step {step:F5} rad, expected {expected:F5}, off by {error:E2}");
    }

    static (bool, string) MipConstant(OceanPipelines p)
    {
        const int n = 64;
        var rd = p.Rd;
        int mips = RdResources.MipCount(n);
        int total = 0;
        for (int m = 0; m < mips; m++) total += (n >> m) * (n >> m) * 4;
        // WHY: The shader downsamples a cascade's three chains at once: one texture each, each holding its own
        // constant.
        float[][] constants = [[0.25f, -0.5f, 0.75f, 1.0f], [-1.0f, 0.5f, 0.125f, 2.0f], [0.0f, 1.5f, -0.25f, 0.5f]];
        var tex = new Rid[3];
        var views = new List<Rid>[3];
        for (int t = 0; t < 3; t++)
        {
            tex[t] = RdResources.CreateTexture(rd, n, n, RenderingDevice.DataFormat.R16G16B16A16Sfloat, mips,
                RdResources.Sampled | RenderingDevice.TextureUsageBits.CanUpdateBit);
            // WHY: the update covers every level: the constant in level 0, zeros below
            var data = new float[total];
            for (int i = 0; i < n * n * 4; i++) data[i] = constants[t][i % 4];
            var bytes = new byte[data.Length * 2];
            for (int i = 0; i < data.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (Half)data[i]);
            rd.TextureUpdate(tex[t], 0, bytes);
            views[t] = [];
            for (int m = 0; m < mips; m++) views[t].Add(RdResources.MipView(rd, tex[t], m));
        }
        var sets = new List<Rid>();
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, p.Mipmap);
        for (int m = 0; m < mips - 1; m++)
        {
            var set = RdResources.ImageSet(rd, p.MipmapShader, views[0][m], views[1][m], views[2][m],
                views[0][m + 1], views[1][m + 1], views[2][m + 1]);
            sets.Add(set);
            var push = PushConstants.Mipmap.CreateBuffer();
            int s = n >> (m + 1);
            PushConstants.Mipmap.Set(push, "dst_size", s, s);
            rd.ComputeListBindUniformSet(list, set, 0);
            rd.ComputeListSetPushConstant(list, push, (uint)push.Length);
            rd.ComputeListDispatch(list, RdResources.Groups(s, 8), RdResources.Groups(s, 8), 1);
            rd.ComputeListAddBarrier(list);
        }
        rd.ComputeListEnd();
        double worst = 0;
        bool complete = true;
        for (int t = 0; t < 3; t++)
        {
            // WHY: texture_get_data returns every mip level, largest first.
            float[] all = Halves(rd.TextureGetData(tex[t], 0));
            for (int i = n * n * 4; i < all.Length; i++)
                worst = Math.Max(worst, Math.Abs(all[i] - constants[t][i % 4]));
            complete &= all.Length > n * n * 4;
        }
        foreach (var s in sets) rd.FreeRid(s);
        for (int t = 0; t < 3; t++)
        {
            foreach (var v in views[t]) rd.FreeRid(v);
            rd.FreeRid(tex[t]);
        }
        return (complete && worst < 1e-3, $"worst error {worst:E2} over {mips - 1} levels of 3 chains");
    }

    public static float[] Floats(byte[] b)
    {
        var f = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, f, 0, f.Length * 4);
        return f;
    }

    public static float[] Halves(byte[] b)
    {
        var f = new float[b.Length / 2];
        for (int i = 0; i < f.Length; i++) f[i] = (float)BitConverter.ToHalf(b, i * 2);
        return f;
    }

    static byte[] Bytes(float[] f)
    {
        var b = new byte[f.Length * 4];
        Buffer.BlockCopy(f, 0, b, 0, b.Length);
        return b;
    }
}
