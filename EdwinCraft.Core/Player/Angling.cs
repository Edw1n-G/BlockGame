using System.Numerics;

namespace EdwinCraft.Core.Player;

/// <summary>What came of pulling the line in.</summary>
public enum Pull { Nothing, TooEarly, Fish }

/// <summary>
/// Fishing with a rod: the float is thrown onto water, a fish bites after a while, and for a moment pulling the line in
/// lands it. Fish bite sooner where a school is near. Pure logic; <see cref="Bitten"/> and the caller do the rest.
/// </summary>
public sealed class Angling(Random random)
{
    /// <summary>How far the float is thrown, and how far the angler may walk away from it, in blocks.</summary>
    public const float Throw = 14f, MaxLine = 18f;
    public const float MinWait = 10f, MaxWait = 30f;
    /// <summary>Time runs this much faster while a school is within <see cref="SchoolDistance"/> of the float.</summary>
    public const float SchoolPace = 3f, SchoolDistance = 5f;
    /// <summary>How long a fish holds on.</summary>
    public const float BiteSeconds = 1.2f;

    private float _wait, _bite;

    /// <summary>Where the float swims; null while the line is in.</summary>
    public Vector3? Float { get; private set; }
    public bool Biting => _bite > 0;

    /// <summary>Raised when a fish bites.</summary>
    public event Action<Vector3>? Bitten;

    public void Cast(Vector3 at) => (Float, _wait, _bite) = (at, Wait(), 0);

    /// <summary>Lets time pass; the line comes in when the angler is too far away.</summary>
    public void Update(float seconds, Vector3 angler, bool schoolNear)
    {
        if (Float is not { } at) return;
        if (Vector3.Distance(angler, at) > MaxLine) { PutAway(); return; }
        if (_bite > 0)
        {
            // It got away; the next one may come.
            if ((_bite -= seconds) <= 0) (_bite, _wait) = (0, Wait());
            return;
        }
        if ((_wait -= seconds * (schoolNear ? SchoolPace : 1)) > 0) return;
        _bite = BiteSeconds;
        Bitten?.Invoke(at);
    }

    public Pull PullIn()
    {
        if (Float == null) return Pull.Nothing;
        var result = _bite > 0 ? Pull.Fish : Pull.TooEarly;
        PutAway();
        return result;
    }

    /// <summary>Takes the line in without a catch.</summary>
    public void PutAway() => (Float, _bite) = (null, 0);

    /// <summary>
    /// Where a line from <paramref name="eye"/> along <paramref name="direction"/> meets the water, or null when something
    /// else comes first or the water is too far.
    /// </summary>
    public static Vector3? Aim(Vector3 eye, Vector3 direction, Func<int, int, int, bool> isWater, Func<int, int, int, bool> isSolid)
    {
        const float step = 0.05f;
        for (float t = 0; t <= Throw; t += step)
        {
            var p = eye + direction * t;
            int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
            if (isSolid(x, y, z)) return null;
            if (!isWater(x, y, z)) continue;
            // Under water there is nowhere to throw it, and against the side of a fall it does not stay.
            return t == 0 || isWater(x, y + 1, z) ? null : new Vector3(p.X, y + 1, p.Z);
        }
        return null;
    }

    private float Wait() => MinWait + (float)random.NextDouble() * (MaxWait - MinWait);
}
