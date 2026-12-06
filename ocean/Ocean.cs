using Godot;

namespace Ocean;

/// <summary>
/// The drop-in FFT ocean. Simulates three cascades in GLSL compute on the main RenderingDevice at a fixed tick rate
/// on staggered phases, and draws a camera-centred surface. Uses the active camera, the scene's light and environment.
/// </summary>
public partial class Ocean : Node3D
{
    /// <summary>The group every ocean joins, so floaters and other helpers find one without wiring.</summary>
    public static readonly StringName Group = "ocean";

    [Export(PropertyHint.File, "*.json")] public string ConfigPath { get; set; } = "";
    /// <summary>Edge-to-edge size of the camera-centred surface mesh (m). Read in _Ready.</summary>
    [Export(PropertyHint.Range, "100,20000,10")] public float SurfaceExtent { get; set; } = 5000f;
    /// <summary>Rings of the surface mesh, (2 rings + 1)^2 vertices; fewer coarsen the far water. Read in _Ready.</summary>
    [Export(PropertyHint.Range, "64,512,1")] public int SurfaceRings { get; set; } = 256;

    /// <summary>The live config. Change it through <see cref="Apply"/> or <see cref="Parameters"/>.</summary>
    public OceanConfig Config { get; private set; } = OceanConfig.Default;
    /// <summary>Live knobs for UIs and tools; built in _Ready.</summary>
    public IReadOnlyList<ParameterSet> Parameters => _parameters;
    public event Action ConfigChanged;

    List<ParameterSet> _parameters = [];
    double _rateClock;
    long _rateTicks;
    RenderingDevice _rd;
    OceanCascade[] _cascades = [];
    bool[] _spectrumDirty = [];
    OceanFoamField _far;
    const int FarTickDivisor = 2;
    double _farDt;
    long _farTicks;
    TickScheduler _scheduler;
    MeshInstance3D _surface;
    GpuParticles3D _spray;
    ShaderMaterial _sprayMaterial;
    ShoreTextures _shore;
    string _root;
    float _sprayLevel = float.NaN;

    /// <summary>The ground under the water, if a terrain has set one (<see cref="SetSeaFloor"/>).</summary>
    public SeaFloor SeaFloor { get; private set; }

    /// <summary>
    /// Tells the ocean what ground is under it, so waves calm in shallow water, enclosed lakes stay quiet, shore foam and
    /// breaking follow the coast and shallows tint. Build it from any terrain's height grid with
    /// <see cref="SeaFloor.FromHeights"/> (sea level = this node's world y). Outside its rectangle the sea is deep.
    /// </summary>
    public void SetSeaFloor(SeaFloor floor)
    {
        if (floor == null)
        {
            ClearSeaFloor();
            return;
        }
        SeaFloor = floor;
        UploadSeaFloor();
    }

    /// <summary>Back to open deep sea everywhere.</summary>
    public void ClearSeaFloor()
    {
        SeaFloor = null;
        UploadSeaFloor();
    }

    /// <summary>Hands the sea floor to the GPU (once the ocean is ready; until then it is only kept).</summary>
    void UploadSeaFloor()
    {
        _bodiesDirty = true;
        if (_shore == null) return;
        _shore.SetFloor(SeaFloor);
        SetShared(SurfaceUniforms.SeaFloorRect, _shore.FloorRect);
    }

    /// <summary>Sets a uniform both the surface and the spray read.</summary>
    void SetShared(StringName name, Variant value)
    {
        Material?.SetShaderParameter(name, value);
        _sprayMaterial?.SetShaderParameter(name, value);
    }

    internal OceanPipelines Pipelines { get; private set; }
    internal IReadOnlyList<OceanCascade> Cascades => _cascades;
    internal OceanFoamField NearField { get; private set; }
    internal double Clock { get; private set; }
    internal ShaderMaterial Material { get; private set; }
    /// <summary>Cascade ticks recorded since start, for readouts.</summary>
    internal long CascadeTicks { get; private set; }
    internal float CascadeTickRate { get; private set; }

    public OceanConfig Snapshot() => Config.Clone();

    /// <summary>Restarts the simulation: cascade time 0, foam fields emptied on their next tick.</summary>
    internal void Restart()
    {
        foreach (var c in _cascades) c.Time = 0;
        NearField?.Reset();
        _far?.Reset();
        _spray?.Restart();
    }

    public override void _Ready()
    {
        AddToGroup(Group);
        _root = ((Resource)GetScript()).ResourcePath.GetBaseDir() + "/";
        _surface = GetNode<MeshInstance3D>("Surface");
        Material = (ShaderMaterial)_surface.MaterialOverride;
        BuildSurface();
        Material.SetShaderParameter(SurfaceUniforms.Caustics, CausticTexture.Get());
        _spray = GetNodeOrNull<GpuParticles3D>("Spray");
        _sprayMaterial = _spray?.ProcessMaterial as ShaderMaterial;
        _rd = RenderingServer.GetRenderingDevice();
        if (_rd == null)
        {
            GD.PushError("Ocean: needs a RenderingDevice renderer (Forward+ or Mobile).");
            SetProcess(false);
            return;
        }
        Pipelines = new OceanPipelines(_rd, _root);
        if (!Pipelines.Valid)
        {
            SetProcess(false);
            return;
        }
        if (!string.IsNullOrEmpty(ConfigPath)) Config = ReadConfig(ConfigPath) ?? Config;
        _shore = new ShoreTextures(_rd, Pipelines.FoamShader);
        SetShared(SurfaceUniforms.SeaFloor, _shore.Floor);
        SetShared(SurfaceUniforms.BodyPages, _shore.Pages);
        SetShared(SurfaceUniforms.BodyIndex, _shore.Index);
        UploadSeaFloor();
        NearField = new OceanFoamField(Pipelines, 1024, 256f);
        _far = new OceanFoamField(Pipelines, 1024, 2048f);
        _scheduler = new TickScheduler(Config.Cascades.Length + 2, Config.SimulationRate);
        BuildCascades();
        SetFoamDetail();
        ApplySurfaceOverrides(Config.Surface.Keys);
        ApplySpray();
        ConfigureWater();
        _parameters = OceanParameters.Build(this);
    }

    /// <summary>
    /// One mesh, bounded to its own extent. (Cut into 33 culled pieces it measured no faster: the 263k vertices cost
    /// little next to the water's pixels, and the extra draws ate what culling saved.)
    /// </summary>
    void BuildSurface()
    {
        int rings = Math.Max(SurfaceRings, OceanMesh.LinearRings + 1);
        float half = Mathf.Max(SurfaceExtent * 0.5f, 2f * OceanMesh.LinearRings * OceanMesh.SnapStep);
        _surface.Mesh = OceanMesh.Create(rings, half);
        Material.SetShaderParameter(SurfaceUniforms.MeshSpacing, OceanMesh.SnapStep);
        Material.SetShaderParameter(SurfaceUniforms.MeshGrowth, RingLayout.Growth(rings, OceanMesh.LinearRings, OceanMesh.SnapStep, half));
    }

    public override void _ExitTree()
    {
        NearField?.Free();
        _shore?.Free();
        _far?.Free();
        FreeCascades();
        Pipelines?.Free();
        Pipelines = null;
    }

    public override void _Process(double delta)
    {
        Clock += delta;
        var camera = GetViewport().GetCamera3D();
        var eye = camera?.GlobalPosition ?? GlobalPosition;
        Simulate(new Vector2(eye.X, eye.Z));
        if (Clock - _rateClock >= 1.0)
        {
            CascadeTickRate = (float)((CascadeTicks - _rateTicks) / (Clock - _rateClock));
            _rateClock = Clock;
            _rateTicks = CascadeTicks;
        }
        if (camera != null)
        {
            var p = camera.GlobalPosition;
            _surface.GlobalPosition = new Vector3(Mathf.Snapped(p.X, OceanMesh.SnapStep), GlobalPosition.Y, Mathf.Snapped(p.Z, OceanMesh.SnapStep));
            if (_spray != null)
            {
                // Particles live in world space; the emitter only follows the camera so its bounds stay around it.
                _spray.GlobalPosition = new Vector3(p.X, GlobalPosition.Y, p.Z);
                _sprayMaterial?.SetShaderParameter(SurfaceUniforms.CameraXz, new Vector2(p.X, p.Z));
            }
        }
        FoldBodies();
        if (_sprayMaterial != null && GlobalPosition.Y != _sprayLevel)
        {
            _sprayLevel = GlobalPosition.Y;
            _sprayMaterial.SetShaderParameter(SurfaceUniforms.SeaLevel, _sprayLevel);
        }
    }

    /// <summary>Records all work due this frame into one compute list, opened only if something is due.</summary>
    void Simulate(Vector2 eye)
    {
        long list = -1;
        var shore = _shore.Flush(); // buffer updates must happen outside the compute list
        for (int i = 0; i < _cascades.Length; i++)
        {
            if (!_scheduler.TryTick(i, Clock, _spectrumDirty[i], out double dt)) continue;
            if (list < 0) list = _rd.ComputeListBegin();
            var c = Config.Cascades[i];
            if (_spectrumDirty[i])
            {
                _cascades[i].RecordSpectrum(list, c);
                _spectrumDirty[i] = false;
            }
            _cascades[i].Time += dt * c.TimeScale;
            _cascades[i].RecordTick(list, c);
            CascadeTicks++;
        }
        if (NearField != null && _scheduler.TryTick(_cascades.Length, Clock, false, out double foamDt))
        {
            if (list < 0) list = _rd.ComputeListBegin();
            NearField.Record(list, eye, (float)foamDt, Config, shore);
            SetShared(SurfaceUniforms.FoamNear, NearField.Texture);
            SetShared(SurfaceUniforms.FoamNearRect, NearField.Rect);
        }
        // The far field only shows beyond foam_lod_start, without detail: every other tick, in its own phase slot.
        if (_far != null && _scheduler.TryTick(_cascades.Length + 1, Clock, false, out double farDt))
        {
            _farDt += farDt;
            if (_farTicks++ % FarTickDivisor == 0)
            {
                if (list < 0) list = _rd.ComputeListBegin();
                _far.Record(list, eye, (float)_farDt, Config, shore);
                _farDt = 0;
                Material.SetShaderParameter(SurfaceUniforms.FoamFar, _far.Texture);
                Material.SetShaderParameter(SurfaceUniforms.FoamFarRect, _far.Rect);
            }
        }
        if (list >= 0) _rd.ComputeListEnd();
    }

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
        Material.SetShaderParameter(SurfaceUniforms.StreakAngle, Mathf.DegToRad(Config.Cascades[0].WindDirection + Config.Foam.StreakAngleOffset));
        float wind = Mathf.DegToRad(Config.Cascades[0].WindDirection);
        _sprayMaterial?.SetShaderParameter(SurfaceUniforms.WindDir, new Vector2(Mathf.Cos(wind), Mathf.Sin(wind)));
        _bodiesDirty = true; // the lee follows the swell
    }

    /// <summary>Writes the named surface overrides to the material; names without an override go back to the shader default.</summary>
    void ApplySurfaceOverrides(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (!Config.Surface.TryGetValue(name, out var value))
                Material.SetShaderParameter(name, RenderingServer.ShaderGetParameterDefault(Material.Shader.GetRid(), name));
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
            _sprayMaterial.SetShaderParameter(name, v.VariantType != Variant.Type.Nil ? v : RenderingServer.ShaderGetParameterDefault(Material.Shader.GetRid(), name));
        }
    }
}
