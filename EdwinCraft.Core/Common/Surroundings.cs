using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Feels out the space around the listener for the reverb: how closed it is and how far away its walls are. A few rays
/// per update go out in turn, so a full look around takes a moment and walking through a cave mouth fades from one
/// sound to the other. Pure logic (no graphics card, no audio); main thread only.
/// </summary>
public sealed class Surroundings
{
    /// <summary>How far a wall is looked for, in blocks.</summary>
    public const float Reach = 32f;
    private const int RaysPerUpdate = 4;

    private static readonly Vector3[] Directions = Around(48);

    private readonly float?[] _walls = new float?[Directions.Length];
    private int _next;

    /// <summary>How closed the space is: 0 under the open sky, 1 with walls and a ceiling all around.</summary>
    public float Enclosure { get; private set; }
    /// <summary>Average distance to the walls in blocks; 0 when there are none.</summary>
    public float Size { get; private set; }

    /// <param name="isWall">Whether a cell throws sound back; false where no terrain is loaded.</param>
    public void Update(Vector3 ear, Func<int, int, int, bool> isWall)
    {
        for (int i = 0; i < RaysPerUpdate; i++)
        {
            _walls[_next] = DistanceToWall(ear, Directions[_next], isWall);
            _next = (_next + 1) % Directions.Length;
        }
        int hits = 0;
        float sum = 0;
        foreach (var wall in _walls)
            if (wall is { } distance) { hits++; sum += distance; }
        // Between hills or beside a house up to half of the rays meet something, without any echo worth hearing.
        Enclosure = Math.Clamp((hits / (float)_walls.Length - 0.5f) / 0.4f, 0, 1);
        Size = hits == 0 ? 0 : sum / hits;
    }

    private static float? DistanceToWall(Vector3 from, Vector3 direction, Func<int, int, int, bool> isWall)
    {
        // Half-block steps may slip past the edge of a block, which does not matter for an average.
        for (float t = 0.5f; t <= Reach; t += 0.5f)
        {
            var p = from + direction * t;
            if (isWall((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z))) return t;
        }
        return null;
    }

    // Evenly spread directions from the horizon up: the ground is there under the open sky too and says nothing.
    private static Vector3[] Around(int count)
    {
        var directions = new Vector3[count];
        for (int i = 0; i < count; i++)
        {
            // Every step jumps to another height, so a few rays already see walls and ceiling.
            float y = 0.03f + 0.97f * (i * 11 % count) / count;
            float angle = i * 2.39996f, flat = MathF.Sqrt(1 - y * y);
            directions[i] = new Vector3(MathF.Cos(angle) * flat, y, MathF.Sin(angle) * flat);
        }
        return directions;
    }
}
