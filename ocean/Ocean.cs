using Godot;

namespace Ocean;

/// <summary>
/// The drop-in FFT ocean. Simulates three cascades in GLSL compute on the main RenderingDevice at a fixed tick rate
/// on staggered phases, and draws a camera-centred surface. Uses the active camera, the scene's light and environment.
/// This file is the node's life and its per-frame work; the config, the shore and bodies, and the water queries are
/// in the other Ocean.*.cs partials.
/// </summary>
public partial class Ocean : Node3D
{
    /// <summary>The group every ocean joins, so floaters and other helpers find one without wiring.</summary>
    public static readonly StringName Group = "ocean";

    [Export(PropertyHint.File, "*.json")] public string ConfigPath { get; set; } = "";
    /// <summary>Edge-to-edge size of the camera-centred surface mesh (m). Read in _Ready.</summary>
    [Export(PropertyHint.Range, "100,20000,10")] public float SurfaceExtent { get; set; } = 5000f;
    /// <summary>
    /// Rings of the surface mesh, (2 rings + 1)^2 vertices; fewer coarsen the far water. Read in _Ready.
    /// </summary>
    [Export(PropertyHint.Range, "64,512,1")] public int SurfaceRings { get; set; } = 256;

    /// <summary>The live config. Change it through <see cref="Apply"/> or <see cref="Parameters"/>.</summary>
    public OceanConfig Config { get; private set; } = OceanConfig.Default;
    /// <summary>Live knobs for UIs and tools; built in _Ready.</summary>
    public IReadOnlyList<ParameterSet> Parameters => _parameters;
    public event Action ConfigChanged;
    /// <summary>A copy of the live config, to change and hand back to <see cref="Apply"/>.</summary>
    public OceanConfig Snapshot() => Config.Clone();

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
        Material.SetShaderParameter(SurfaceUniforms.MeshGrowth,
            RingLayout.Growth(rings, OceanMesh.LinearRings, OceanMesh.SnapStep, half));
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
            _surface.GlobalPosition = new Vector3(Mathf.Snapped(p.X, OceanMesh.SnapStep), GlobalPosition.Y,
                Mathf.Snapped(p.Z, OceanMesh.SnapStep));
            if (_spray != null)
            {
                // WHY: particles live in world space; the emitter only follows the camera so its bounds stay around it.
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
        // WHY: buffer updates must happen outside the compute list.
        var shore = _shore.Flush();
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
        // WHY: the far field only shows beyond foam_lod_start, without detail, so every other tick in its own phase
        // slot is enough.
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
}
