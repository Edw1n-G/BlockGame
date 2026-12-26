using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Taking what a block gives (<see cref="BlockGift"/>): a jug in the hand is filled with honey at a full hive. By day bees
/// swarm around the hives near the player. Hives fill by themselves (<see cref="Core.Rules.SlowChanges"/>).
/// </summary>
public sealed class Beekeeping : IGameFeature
{
    public static int Order => 210;

    public static IGameSystem? Create(GameWorld game) => new Beekeeping(game.Player, game.Rules, game.World, game.Registry, game.Particles,
        () => DayCycle.Nightness(game.Clock.Daylight) < 0.5f && !game.IsRaining, game.PlaySound);

    private const string HiveTag = "tag:hive";
    /// <summary>How far away, in blocks, one sees the bees.</summary>
    private const int Sight = 14, SightUp = 4;
    private const float LookSeconds = 2, SwarmSeconds = 0.25f;

    private readonly PlayerCharacter _player;
    private readonly BlockRules _rules;
    private readonly World _world;
    private readonly BlockRegistry _registry;
    private readonly BlockParticles _particles;
    private readonly Action<Vector3, string> _playSound;
    private readonly Func<bool> _flying;
    private readonly List<(Vector3 Cell, ushort Block)> _hives = [];
    private readonly HashSet<ushort> _kinds;
    private float _untilLook, _untilSwarm;

    /// <param name="flying">Whether the bees are out: not at night and not in the rain.</param>
    public Beekeeping(PlayerCharacter player, BlockRules rules, World world, BlockRegistry registry, BlockParticles particles, Func<bool> flying, Action<Vector3, string> playSound)
    {
        (_player, _rules, _world, _registry, _particles, _flying, _playSound) = (player, rules, world, registry, particles, flying, playSound);
        _kinds = [.. registry.GetByTag(HiveTag)];
        player.UseHeld += Use;
    }

    private bool Use(ushort held, bool repeated)
    {
        var hit = _player.AimRay();
        if (!hit.Hit || _player.AimedTarget() != null) return false;
        var (x, y, z) = (hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z);
        ushort block = _world.GetBlockAt(x, y, z);
        // An empty hive takes the click as well, so that no jug lands on the ground beside it.
        if (_registry.GiftOf(block) is not { } gift) return _kinds.Contains(block) && _kinds.Any(kind => _registry.GiftOf(kind)?.Into == held);
        if (gift.Into != held) return false;
        if (repeated || _player.IsWalking && _player.Inventory.Count(held) == 0) return true;
        ushort given = _rules.Harvest(x, y, z, held);
        if (given == 0) return false;
        if (_player.IsWalking && _player.Inventory.TryTake(held)) _player.Inventory.Add(given);
        var top = new Vector3(x + 0.5f, y + 1, z + 0.5f);
        _particles.Burst(top, _registry.Get(given, BlockRegistry.Top), 12, outward: 0.8f, up: 1.8f, wet: false, smaller: 0.4f);
        _playSound(top, SoundLibrary.Splash);
        return true;
    }

    public void Update(float seconds)
    {
        if (_kinds.Count == 0 || !_flying()) return;
        if ((_untilLook -= seconds) <= 0)
        {
            _untilLook = LookSeconds;
            Look();
        }
        if ((_untilSwarm -= seconds) > 0) return;
        _untilSwarm = SwarmSeconds;
        foreach (var (cell, block) in _hives)
        {
            var around = new Vector3(Random.Shared.NextSingle() * 2.4f - 0.7f, 0.5f + Random.Shared.NextSingle(), Random.Shared.NextSingle() * 2.4f - 0.7f);
            _particles.Burst(cell + around, _registry.Get(block, BlockRegistry.Top), 2, outward: 0.9f, up: 1.8f, wet: false, smaller: 0.6f);
        }
    }

    private void Look()
    {
        _hives.Clear();
        var eye = _player.Camera.Position;
        var (cx, cy, cz) = ((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z));
        for (int y = cy - SightUp; y <= cy + SightUp; y++)
        for (int x = cx - Sight; x <= cx + Sight; x++)
        for (int z = cz - Sight; z <= cz + Sight; z++)
            if (_world.GetBlockAt(x, y, z) is var block and not 0 && _kinds.Contains(block)) _hives.Add((new Vector3(x, y, z), block));
    }
}
