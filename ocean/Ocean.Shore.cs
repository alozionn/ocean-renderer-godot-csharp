using Godot;

namespace Ocean;

/// <summary>
/// The shore: the terrain's sea floor and the stationary bodies folded over it (BodyLayer: fine pages over the sea
/// floor), so a rock, a post or a moored hull gets the islands' contact foam, breaking and a calm lee (the sheltered
/// water on its far side from the swell). Refolded on a worker, only when the stationary set, the floor or the swell
/// direction changed; the terrain's sea floor is sampled, never rebuilt.
/// </summary>
public partial class Ocean
{
    bool _bodiesDirty;
    int _bodySignature;
    Task<BodyLayer> _fold;

    /// <summary>The ground under the water, if a terrain has set one (<see cref="SetSeaFloor"/>).</summary>
    public SeaFloor SeaFloor { get; private set; }
    /// <summary>The stationary bodies folded over the sea floor, as the shader reads them (null: none).</summary>
    public BodyLayer BodyLayer { get; private set; }
    /// <summary>No refold due or running: <see cref="BodyLayer"/> matches the registered bodies.</summary>
    internal bool BodiesFolded => !_bodiesDirty && _fold == null;

    /// <summary>
    /// Tells the ocean what ground is under it, so waves calm in shallow water, enclosed lakes stay quiet, shore foam
    /// and breaking follow the coast and shallows tint. Build it from any terrain's height grid with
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

    /// <summary>
    /// Refolds the stationary bodies if anything they depend on changed. The fold takes milliseconds, so it runs on a
    /// worker over copies of the bodies; its pages go up on the first frame after it finishes. A change while one runs
    /// waits for it, then folds again if the signature moved.
    /// </summary>
    void FoldBodies()
    {
        if (_fold != null)
        {
            if (!_fold.IsCompleted) return;
            if (_fold.IsCompletedSuccessfully) UseBodyLayer(_fold.Result);
            else GD.PushError($"Ocean: folding the bodies failed: {_fold.Exception?.GetBaseException().Message}");
            _fold = null;
        }
        if (!_bodiesDirty) return;
        _bodiesDirty = false;
        // WHY: cascade 0's spectrum puts its energy at wave vectors k along its wind direction, and each component is
        // cos(k·p + ωt + φ) (WaveSampler), so the swell's crests travel along −k.
        float wind = Config.Cascades.Length > 0 ? Mathf.DegToRad(Config.Cascades[0].WindDirection) : 0f;
        var wave = -new Vector2(Mathf.Cos(wind), Mathf.Sin(wind));
        int signature = BodySignature(wave);
        if (signature == _bodySignature) return;
        _bodySignature = signature;
        var floor = SeaFloor;
        var stationary = new List<WaterBody>();
        foreach (var b in _bodies)
            if (b.Stationary) stationary.Add(b.Clone());
        var direction = new System.Numerics.Vector2(wave.X, wave.Y);
        _fold = Task.Run(() => BodyLayer.Build(floor, stationary, direction));
    }

    /// <summary>Hands a finished fold to the water sampler and the GPU.</summary>
    void UseBodyLayer(BodyLayer layer)
    {
        BodyLayer = layer;
        WaterSampler.Bodies = BodyLayer;
        if (_shore == null) return;
        _shore.SetBodies(BodyLayer);
        SetShared(SurfaceUniforms.BodySamples, _shore.BodySamples);
        SetShared(SurfaceUniforms.BodyRect, _shore.BodyRect);
    }

    /// <summary>
    /// A hash of everything a fold depends on: the stationary bodies, the floor and the swell direction.
    /// </summary>
    int BodySignature(Vector2 wave)
    {
        var h = new HashCode();
        h.Add(wave);
        h.Add(SeaFloor);
        foreach (var b in _bodies)
        {
            if (!b.Stationary) continue;
            h.Add(b.Position);
            h.Add(b.Heading);
            h.Add(b.Length);
            h.Add(b.Beam);
            h.Add(b.Rounding);
            h.Add(b.Top);
            h.Add(b.Draft);
            h.Add(b.Skirt);
            h.Add(b.Reach);
            h.Add(b.Lee);
            h.Add(b.LeeLength);
        }
        return h.ToHashCode();
    }
}
