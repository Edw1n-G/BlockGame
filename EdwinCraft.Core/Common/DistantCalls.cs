using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Common;

/// <summary>Where the listener is, as far as the calls of <see cref="DistantCalls"/> care.</summary>
/// <param name="Night">Whether it is dark outside.</param>
/// <param name="Rain">Rain strength in [0, 1].</param>
/// <param name="Cave">Under thick ground (see <see cref="DistantCalls.IsCave"/>).</param>
/// <param name="Muffled">Under water: nothing is heard.</param>
public readonly record struct ListeningPlace(bool Night, float Rain, bool Cave, bool Muffled, Biome Biome);

/// <summary>
/// Single sounds from somewhere around the player, minutes or seconds apart: owls and wolves in dry nights, drops and
/// bats in caves. Decides only what is heard, when and from where; nothing is there to be seen.
/// </summary>
public sealed class DistantCalls
{
    public const string Owl = "owl_hoot", Wolf = "wolf_howl", Drip = "cave_drip", Bat = "bat";

    /// <summary>Solid blocks above the listener's head that make a cave; the roof of a house or a tree has fewer.</summary>
    public const int CaveRoof = 6;
    /// <summary>How far up <see cref="IsCave"/> looks for them.</summary>
    public const int CaveSearch = 40;

    private sealed record Kind(string Sound, float MinPause, float MaxPause, float MinDistance, float MaxDistance,
        float MinHeight, float MaxHeight, Func<ListeningPlace, bool> Heard);

    // The sounds lose half their volume with every doubling of the distance beyond 4 blocks.
    private static readonly Kind[] Kinds =
    [
        new(Owl, 35, 110, 10, 22, 4, 9, p => Outside(p) && (Biomes.Family(p.Biome) is Biome.Forest or Biome.Meadow)),
        new(Wolf, 100, 260, 25, 45, 0, 6, p => Outside(p) && Biomes.Family(p.Biome) is not Biome.Desert),
        new(Drip, 3, 12, 3, 9, -1, 3, p => p.Cave && !p.Muffled),
        new(Bat, 60, 180, 5, 12, 1, 4, p => p.Cave && !p.Muffled),
    ];

    private readonly Random _random;
    private readonly float[] _untilNext = new float[Kinds.Length];

    public DistantCalls(int? seed = null)
    {
        _random = seed is { } s ? new Random(s) : new Random();
        for (int i = 0; i < Kinds.Length; i++) _untilNext[i] = Between(0, Kinds[i].MaxPause);
    }

    /// <summary>
    /// Lets time pass and reports each call that is due as (sound name, offset from the listener). The pause before a
    /// call only runs down where it can be heard, so walking into a cave does not release a backlog.
    /// </summary>
    public void Update(float seconds, ListeningPlace place, Action<string, Vector3> call)
    {
        for (int i = 0; i < Kinds.Length; i++)
        {
            var kind = Kinds[i];
            if (!kind.Heard(place) || (_untilNext[i] -= seconds) > 0) continue;
            _untilNext[i] = Between(kind.MinPause, kind.MaxPause);
            var (sin, cos) = MathF.SinCos(Between(0, MathF.Tau));
            float distance = Between(kind.MinDistance, kind.MaxDistance);
            call(kind.Sound, new Vector3(cos * distance, Between(kind.MinHeight, kind.MaxHeight), sin * distance));
        }
    }

    /// <summary>Whether at least <see cref="CaveRoof"/> solid blocks lie above a cell.</summary>
    /// <param name="isSolid">Whether a cell is solid; null where no terrain is loaded.</param>
    /// <param name="groundAt">Height of the natural ground in a column. Asked only where the roof leads into rock that is
    /// not loaded because nobody can see it: there it tells a cave from a house.</param>
    public static bool IsCave(int x, int y, int z, Func<int, int, int, bool?> isSolid, Func<int, int, int> groundAt)
    {
        int roof = 0;
        for (int up = 1; up <= CaveSearch; up++)
        {
            if (isSolid(x, y + up, z) is not { } solid) return roof > 0 && groundAt(x, z) >= y + CaveRoof;
            if (solid && ++roof == CaveRoof) return true;
        }
        return false;
    }

    private static bool Outside(ListeningPlace place) => place is { Night: true, Cave: false, Muffled: false, Rain: < 0.3f };

    private float Between(float min, float max) => min + (max - min) * (float)_random.NextDouble();
}
