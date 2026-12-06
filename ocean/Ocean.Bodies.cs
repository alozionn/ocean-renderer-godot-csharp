namespace Ocean;

/// <summary>
/// Bodies in the water: one list every water effect reads. Stationary ones fold into the shore data
/// (Ocean.Shore.cs); moving ones are left out of it.
/// </summary>
public partial class Ocean
{
    readonly List<WaterBody> _bodies = [];

    /// <summary>Everything registered with <see cref="AddBody"/>: rocks, posts, pontoons, hulls.</summary>
    public IReadOnlyList<WaterBody> Bodies => _bodies;

    /// <summary>
    /// Registers a body. Stationary ones join the shore effects once the next fold finishes (a frame or two).
    /// </summary>
    public void AddBody(WaterBody body)
    {
        if (body == null || _bodies.Contains(body)) return;
        _bodies.Add(body);
        _bodiesDirty = true;
    }

    public void RemoveBody(WaterBody body) => _bodiesDirty |= _bodies.Remove(body);

    public void ClearBodies()
    {
        _bodies.Clear();
        _bodiesDirty = true;
    }

    /// <summary>
    /// Call after changing registered bodies (moved, resized, made stationary or not). Refolds on the next frame only
    /// if a stationary body actually changed, so updating moving bodies every frame costs nothing here.
    /// </summary>
    public void UpdateBodies() => _bodiesDirty = true;
}
