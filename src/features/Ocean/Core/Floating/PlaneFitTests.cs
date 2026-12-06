using System.Numerics;

namespace Ocean.Tests;

public class PlaneFitTests
{
    /// <summary>The demo boat's hull points: bow, stern, both sides forward and aft.</summary>
    static readonly Vector2[] Hull =
        [new(0f, -14f), new(0f, 14f), new(-5f, -6f), new(5f, -6f), new(-5.5f, 6f), new(5.5f, 6f)];

    [Test]
    public async Task RecoversAnExactPlane()
    {
        // WHY: off-centre
        var points = new[] { new Vector2(3f, 1f), new Vector2(7f, 2f), new Vector2(4f, 9f), new Vector2(8f, 6f) };
        var pose = PlaneFit.Fit(points, points.Select(p => 1.5f + 0.2f * p.X - 0.1f * p.Y).ToArray(), new float[4]);
        await Assert.That(pose.Heave).IsEqualTo(1.5f).Within(1e-4f);
        await Assert.That(pose.Roll).IsEqualTo(MathF.Atan(0.2f)).Within(1e-4f);
        // WHY: pitch = atan(−c)
        await Assert.That(pose.Pitch).IsEqualTo(MathF.Atan(0.1f)).Within(1e-4f);
    }

    [Test]
    public async Task MatchesTheBoatsOwnFitOnItsHull()
    {
        var rng = new Random(3);
        var h = Hull.Select(_ => (float)rng.NextDouble() * 4f - 2f).ToArray();
        var r = Hull.Select(_ => (float)rng.NextDouble() - 0.5f).ToArray();
        // WHY: Boat.cs before the move: symmetric hull, so means are zero and x, z separate.
        float sh = 0, hx = 0, hz = 0, sr = 0, rx = 0, rz = 0, xx = 0, zz = 0;
        for (int i = 0; i < Hull.Length; i++)
        {
            sh += h[i]; hx += h[i] * Hull[i].X; hz += h[i] * Hull[i].Y;
            sr += r[i]; rx += r[i] * Hull[i].X; rz += r[i] * Hull[i].Y;
            xx += Hull[i].X * Hull[i].X; zz += Hull[i].Y * Hull[i].Y;
        }
        float slopeX = hx / xx, slopeZ = hz / zz;
        var pose = PlaneFit.Fit(Hull, h, r);
        await Assert.That(pose.Heave).IsEqualTo(sh / 6).Within(1e-5f);
        await Assert.That(pose.Pitch).IsEqualTo(MathF.Atan(-slopeZ)).Within(1e-5f);
        await Assert.That(pose.Roll).IsEqualTo(MathF.Atan(slopeX)).Within(1e-5f);
        await Assert.That(pose.Rate.X).IsEqualTo(sr / 6).Within(1e-5f);
        await Assert.That(pose.Rate.Y).IsEqualTo(-(rz / zz) / (1f + slopeZ * slopeZ)).Within(1e-5f);
        await Assert.That(pose.Rate.Z).IsEqualTo((rx / xx) / (1f + slopeX * slopeX)).Within(1e-5f);
    }

    [Test]
    public async Task OnePointHeavesOnly()
    {
        var pose = PlaneFit.Fit([new Vector2(2f, 3f)], [0.7f], [0.1f]);
        await Assert.That(pose.Pose).IsEqualTo(new Vector3(0.7f, 0f, 0f));
        await Assert.That(pose.Rate).IsEqualTo(new Vector3(0.1f, 0f, 0f));
    }

    [Test]
    public async Task PointsOnALineTiltOnlyAlongIt()
    {
        // WHY: a thin pole along z
        var points = new[] { new Vector2(0f, -5f), new Vector2(0f, 5f) };
        var pose = PlaneFit.Fit(points, [1f, 2f], new float[2]);
        await Assert.That(pose.Heave).IsEqualTo(1.5f).Within(1e-5f);
        await Assert.That(pose.Pitch).IsEqualTo(MathF.Atan(-0.1f)).Within(1e-5f);
        await Assert.That(pose.Roll).IsEqualTo(0f).Within(1e-5f);
    }

    [Test]
    public async Task FootprintCollapsesWithSize()
    {
        await Assert.That(PlaneFit.Footprint(Vector2.Zero, new(1f, 1f)).Length).IsEqualTo(1);
        await Assert.That(PlaneFit.Footprint(Vector2.Zero, new(1f, 8f)))
            .IsEquivalentTo([new Vector2(0f, -3.2f), new Vector2(0f, 3.2f)]);
        await Assert.That(PlaneFit.Footprint(new(1f, 0f), new(12f, 2.4f)).Length).IsEqualTo(4);
    }
}
