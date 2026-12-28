using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Giants;

/// <summary>The giants of a running world: moves them, breaks what they hit, tells what happens and saves them. Main thread only.</summary>
public sealed class GiantWorld
{
    public const string FileName = "giants.json";
    /// <summary>More are not called: each one looks at a lot of blocks.</summary>
    public const int Most = 4;
    /// <summary>How far below a place it looks for ground to appear on: whoever calls it may be flying.</summary>
    private const float SearchDepth = 40;
    /// <summary>One this far from the player stands still.</summary>
    public const float ActiveDistance = 110;

    private readonly IGiantGround _ground;
    private readonly Demolition _demolition;
    private readonly Random _random;
    private readonly List<Giant> _giants = [];
    // Those whose place was not loaded yet: their feet need ground first.
    private readonly List<SavedGiant> _waiting = [];

    public GiantWorld(IReadOnlyDictionary<string, GiantKind> kinds, IGiantGround ground, Random random)
    {
        (Kinds, _ground, _random, _demolition) = (kinds, ground, random, new Demolition(ground));
    }

    public IReadOnlyDictionary<string, GiantKind> Kinds { get; }
    public IReadOnlyList<Giant> All => _giants;

    public event Action<Giant, Vector3>? Stepped;
    public event Action<GiantImpact>? Impacted;
    public event Action<Giant>? Died;
    public event Action<Giant, GiantLeg>? LegBroke;
    /// <summary>A dead one is gone now, at its last place.</summary>
    public event Action<Giant>? Vanished;

    /// <summary>
    /// Puts a giant near a place, on ground that has room for it; null when there is none or there are too many already.
    /// </summary>
    public Giant? Summon(GiantKind kind, Vector3 near, float yaw)
    {
        if (_giants.Count + _waiting.Count >= Most) return null;
        var footing = new Footing(_ground);
        for (int ring = 0; ring < 5; ring++)
            for (int i = 0; i < (ring == 0 ? 1 : 8); i++)
            {
                var (sin, cos) = MathF.SinCos(yaw + i * MathF.Tau / 8);
                var at = near + new Vector3(sin, 0, cos) * ring * 3;
                if (footing.Height(at.X, at.Z, near.Y + 8, SearchDepth + 8) is not { } y) continue;
                at.Y = y;
                if (kind.Body.Any(b => b.Hull && Occupied(footing, kind, b, at, yaw))) continue;
                var giant = new Giant(kind, at, yaw, _ground, _demolition, _random);
                if (giant.Legs.Count(leg => leg.Stands) < kind.Legs.Count) continue;
                return Add(giant);
            }
        return null;
    }

    private static bool Occupied(Footing footing, GiantKind kind, GiantBodyPart part, Vector3 at, float yaw)
    {
        var facing = GiantPose.Facing(yaw, 0, 0);
        var root = at + new Vector3(0, kind.RootAt.Y * kind.Scale, 0);
        var cells = new List<(int, int, int)>();
        return !footing.Collect(new(GiantPose.InWorld(kind, part.From, root, facing), GiantPose.InWorld(kind, part.To, root, facing), part.Radius * kind.Scale), cells) || cells.Count > 0;
    }

    private Giant Add(Giant giant)
    {
        giant.Stepped += (g, at) => Stepped?.Invoke(g, at);
        giant.Impacted += Impact;
        giant.Died += g => Died?.Invoke(g);
        giant.LegBroke += (g, leg) => LegBroke?.Invoke(g, leg);
        _giants.Add(giant);
        return giant;
    }

    private void Impact(GiantImpact impact)
    {
        if (impact.Strength > 0) _demolition.Strike(impact.Place, impact.Radius, impact.Strength);
        Impacted?.Invoke(impact);
    }

    /// <param name="player">Feet of the player; giants far from them stand still.</param>
    /// <param name="target">Whether giants may go after them.</param>
    public void Tick(float seconds, Vector3 player, bool target)
    {
        for (int i = _waiting.Count - 1; i >= 0; i--)
        {
            var saved = _waiting[i];
            var at = new Vector3(saved.X, saved.Y, saved.Z);
            if (Vector3.Distance(WorldWrap.NearestImage(at, player), player) > ActiveDistance || !Loaded(at, Kinds[saved.Kind].Reach)) continue;
            _waiting.RemoveAt(i);
            Add(new Giant(Kinds[saved.Kind], at, saved.Yaw, _ground, _demolition, _random)).Restore(saved);
        }
        for (int i = _giants.Count - 1; i >= 0; i--)
        {
            var giant = _giants[i];
            var near = WorldWrap.NearestImage(player, giant.Place);
            if (Vector3.Distance(near, giant.Place) > ActiveDistance) continue;
            giant.Tick(seconds, target ? near : null);
            if (WorldWrap.Position(giant.Place) is var inside && inside != giant.Place) giant.Shift(inside - giant.Place);
            if (giant.State != GiantState.Gone) continue;
            _giants.RemoveAt(i);
            Vanished?.Invoke(giant);
        }
        _demolition.Tick();
    }

    private bool Loaded(Vector3 at, float reach)
    {
        for (int i = 0; i < 9; i++)
            if (_ground.Hardness((int)MathF.Floor(at.X + (i % 3 - 1) * reach), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z + (i / 3 - 1) * reach)) == null) return false;
        return true;
    }

    /// <summary>The first giant along a ray.</summary>
    public GiantHit? Raycast(Vector3 origin, Vector3 direction, float limit, float margin)
    {
        GiantHit? best = null;
        foreach (var giant in _giants)
        {
            // Rays are given where the player is.
            var from = WorldWrap.NearestImage(origin, giant.Place);
            if (Vector3.Distance(from, giant.Place) > limit + giant.Kind.Reach * 3) continue;
            if (giant.Raycast(from, direction, best?.Distance ?? limit, margin) is { } hit) best = hit;
        }
        return best;
    }

    /// <summary>Which way, and how far, someone standing at <paramref name="feet"/> has to go to be out of all giants.</summary>
    public Vector2 Overlap(Vector3 feet, float height, float halfWidth)
    {
        Vector2 way = default;
        foreach (var giant in _giants)
        {
            var at = WorldWrap.NearestImage(feet, giant.Place);
            if (giant.State == GiantState.Dies || Vector3.Distance(at, giant.Place) > giant.Kind.Reach * 2.5f) continue;
            foreach (var (shape, _, _) in giant.Shapes())
            {
                var (here, there) = shape.Nearest(at + new Vector3(0, halfWidth, 0), at + new Vector3(0, height - halfWidth, 0));
                var apart = there - here;
                float depth = shape.Radius + halfWidth - apart.Length();
                if (depth <= 0) continue;
                var flat = new Vector2(apart.X, apart.Z);
                if (flat.LengthSquared() < 1e-4f) flat = new Vector2(at.X - giant.Place.X, at.Z - giant.Place.Z);
                if (flat.LengthSquared() < 1e-4f) flat = Vector2.UnitX;
                flat = Vector2.Normalize(flat) * depth;
                if (flat.LengthSquared() > way.LengthSquared()) way = flat;
            }
        }
        return way;
    }

    // ---- saving ----

    /// <summary>Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be written.</summary>
    public void Save(string path)
    {
        SavedGiant[] saved = [.. _giants.Where(g => g.State is not (GiantState.Dies or GiantState.Gone)).Select(g => g.ToSaved()), .. _waiting];
        if (saved.Length == 0 && !File.Exists(path)) return;
        SafeFile.Write(path, stream => JsonSerializer.Serialize(stream, saved));
    }

    /// <summary>Takes in the giants of a file; they appear once their place is loaded. Throws <see cref="InvalidDataException"/> for a broken file.</summary>
    public void Load(string path)
    {
        foreach (var giant in SafeFile.Read(path, stream => JsonSerializer.Deserialize<List<SavedGiant?>>(stream)) ?? [])
            // One of a mod that is gone is left out.
            if (giant?.Kind != null && Kinds.ContainsKey(giant.Kind) && float.IsFinite(giant.X + giant.Y + giant.Z + giant.Yaw)) _waiting.Add(giant);
    }
}
