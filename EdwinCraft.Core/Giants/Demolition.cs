using System.Numerics;

namespace EdwinCraft.Core.Giants;

/// <summary>
/// Breaks the blocks giants hit. A crater spreads from its middle outwards over a few ticks: that looks like the force it is, and
/// no tick has to change hundreds of blocks at once.
/// </summary>
public sealed class Demolition(IGiantGround ground)
{
    public const int MostPerTick = 24;
    /// <summary>Blocks that wait at most; what is more stays whole.</summary>
    public const int MostWaiting = 2000;

    private readonly Queue<(int X, int Y, int Z)> _waiting = new();

    public int Waiting => _waiting.Count;

    /// <summary>
    /// An impact: breaks what is within <paramref name="radius"/> and not too hard. The force falls off to a third at the edge,
    /// so soft ground gets a wider crater than rock.
    /// </summary>
    /// <param name="depth">How deep the crater is, as a part of the radius: a stamp presses less down than to the sides.</param>
    public void Strike(Vector3 centre, float radius, float strength, float depth = 0.45f)
    {
        var hit = new List<(float Distance, (int, int, int) Cell)>();
        int r = (int)MathF.Ceiling(radius);
        var (cx, cy, cz) = ((int)MathF.Floor(centre.X), (int)MathF.Floor(centre.Y), (int)MathF.Floor(centre.Z));
        for (int y = cy - r; y <= cy + r; y++)
        for (int x = cx - r; x <= cx + r; x++)
        for (int z = cz - r; z <= cz + r; z++)
        {
            var off = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) - centre;
            if (off.Y < 0) off.Y /= depth;
            float distance = off.Length();
            if (distance > radius) continue;
            if (ground.Hardness(x, y, z) is not (> 0 and var hardness) || hardness > strength * (1 - 0.67f * distance / radius)) continue;
            hit.Add((distance, (x, y, z)));
        }
        foreach (var (_, cell) in hit.OrderBy(h => h.Distance))
            if (_waiting.Count < MostWaiting) _waiting.Enqueue(cell);
    }

    public void Tick()
    {
        for (int i = 0; i < MostPerTick && _waiting.TryDequeue(out var cell); i++)
            // Gone or replaced in the meantime.
            if (ground.Hardness(cell.X, cell.Y, cell.Z) is > 0 and < float.PositiveInfinity) ground.Break(cell.X, cell.Y, cell.Z);
    }
}
