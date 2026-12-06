using Godot;

namespace Ocean;

/// <summary>The config: applying, loading and saving it, and the GPU state and uniforms it drives.</summary>
public partial class Ocean
{
    public void Apply(OceanConfig config)
    {
        var next = config.Clone();
        var diff = OceanConfigDiff.Compare(Config, next);
        Config = next;
        if (_rd == null || Pipelines == null) return;
        if (diff.Resolution || diff.CascadeCount)
        {
            FreeCascades();
            _scheduler = new TickScheduler(Config.Cascades.Length + 2, Config.SimulationRate, Clock);
            BuildCascades();
        }
        else
        {
            foreach (int i in diff.Spectra) _spectrumDirty[i] = true;
            _scheduler.SetRate(Config.SimulationRate, Clock);
        }
        if (diff.FoamTexture) SetFoamDetail();
        ApplySurfaceOverrides(diff.Surface);
        ApplySpray();
        ConfigureWater();
        SetCascadeUniforms();
        foreach (var set in _parameters)
            foreach (var p in set.Parameters) p.Refresh();
        ConfigChanged?.Invoke();
    }

    public void LoadConfig(string path)
    {
        var c = ReadConfig(path);
        if (c != null) Apply(c);
    }

    public void SaveConfig(string path)
    {
        using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (f == null) GD.PushError($"Ocean: cannot write {path}: {FileAccess.GetOpenError()}");
        else f.StoreString(OceanConfigJson.Serialize(Config));
    }

    static OceanConfig ReadConfig(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            GD.PushError($"Ocean: config {path} not found.");
            return null;
        }
        try { return OceanConfigJson.Deserialize(FileAccess.GetFileAsString(path)); }
        catch (Exception e)
        {
            GD.PushError($"Ocean: config {path} is invalid: {e.Message}");
            return null;
        }
    }

    void BuildCascades()
    {
        _cascades = new OceanCascade[Config.Cascades.Length];
        _spectrumDirty = new bool[_cascades.Length];
        for (int i = 0; i < _cascades.Length; i++)
        {
            _cascades[i] = new OceanCascade(Pipelines, i, Config.Resolution);
            _spectrumDirty[i] = true;
        }
        for (int i = 0; i < Math.Min(_cascades.Length, SurfaceUniforms.Displacement.Length); i++)
        {
            SetShared(SurfaceUniforms.Displacement[i], _cascades[i].DisplacementTexture);
            Material.SetShaderParameter(SurfaceUniforms.Slope[i], _cascades[i].SlopeTexture);
        }
        NearField?.Bind(_cascades);
        _far?.Bind(_cascades);
        SetCascadeUniforms();
    }

    void SetFoamDetail()
    {
        var texture = FoamDetailTexture.Load(_root, Config.FoamTexture);
        Material.SetShaderParameter(SurfaceUniforms.FoamDetail, texture);
        Material.SetShaderParameter(SurfaceUniforms.FoamDetailSoft, texture);
    }

    void ApplySpray()
    {
        if (_spray == null || _sprayMaterial == null) return;
        var s = Config.Spray;
        _spray.Emitting = s.Amount >= 1f && s.Opacity > 0f;
        int amount = Math.Max(1, (int)s.Amount);
        if (_spray.Amount != amount) _spray.Amount = amount;
        if (!Mathf.IsEqualApprox((float)_spray.Lifetime, s.Lifetime)) _spray.Lifetime = s.Lifetime;
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SprayRadius, s.Radius);
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SprayThreshold, s.Threshold);
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SpraySpeed, s.Speed);
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SprayWind, s.Wind);
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SprayGravity, s.Gravity);
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SpraySize, s.Size);
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SprayOpacity, s.Opacity);
        _sprayMaterial.SetShaderParameter(SurfaceUniforms.SprayShore, s.Shore);
    }

    void FreeCascades()
    {
        foreach (var c in _cascades) c.Free();
        _cascades = [];
    }

    void SetCascadeUniforms()
    {
        var size = new Vector3();
        for (int i = 0; i < Math.Min(3, Config.Cascades.Length); i++) size[i] = Config.Cascades[i].PatchSize;
        SetShared(SurfaceUniforms.PatchSizes, size);
        Material.SetShaderParameter(SurfaceUniforms.TexelSizes, size / Config.Resolution);
        Material.SetShaderParameter(SurfaceUniforms.StreakAngle,
            Mathf.DegToRad(Config.Cascades[0].WindDirection + Config.Foam.StreakAngleOffset));
        float wind = Mathf.DegToRad(Config.Cascades[0].WindDirection);
        _sprayMaterial?.SetShaderParameter(SurfaceUniforms.WindDir, new Vector2(Mathf.Cos(wind), Mathf.Sin(wind)));
        // WHY: the lee follows the swell.
        _bodiesDirty = true;
    }

    /// <summary>
    /// Writes the named surface overrides to the material; names without an override go back to the shader default.
    /// </summary>
    void ApplySurfaceOverrides(IEnumerable<string> names)
    {
        var shader = Material.Shader.GetRid();
        foreach (var name in names)
        {
            if (!Config.Surface.TryGetValue(name, out var value))
                Material.SetShaderParameter(name, RenderingServer.ShaderGetParameterDefault(shader, name));
            else if (OceanConfigJson.TryNumber(value, out float f))
                Material.SetShaderParameter(name, f);
            else if (OceanConfigJson.TryBool(value, out bool on))
                Material.SetShaderParameter(name, on);
            else if (OceanConfigJson.TryColor(value, out var c))
                Material.SetShaderParameter(name, new Color(c.X, c.Y, c.Z));
        }
        if (_sprayMaterial == null) return;
        foreach (var name in SurfaceUniforms.ShoreShared)
        {
            var v = Material.GetShaderParameter(name);
            _sprayMaterial.SetShaderParameter(name,
                v.VariantType != Variant.Type.Nil ? v : RenderingServer.ShaderGetParameterDefault(shader, name));
        }
    }
}
