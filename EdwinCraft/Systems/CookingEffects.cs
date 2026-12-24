using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Food the player puts on a stove sizzles, and crumbs jump when it is done. It watches the block, so it is the same
/// whether this game or a server cooks.
/// </summary>
public sealed class CookingEffects : IGameFeature
{
    public static int Order => 130;

    public static IGameSystem? Create(GameWorld game) => new CookingEffects(game.Player, game.World, game.Registry, game.Particles, game.PlaySound);

    private const float LookSeconds = 0.2f;

    private readonly World _world;
    private readonly BlockRegistry _registry;
    private readonly BlockParticles _particles;
    private readonly Action<Vector3, string> _playSound;
    private readonly Dictionary<Vector3, ushort> _cooking = new();
    private float _sinceLook;

    public CookingEffects(PlayerCharacter player, World world, BlockRegistry registry, BlockParticles particles, Action<Vector3, string> playSound)
    {
        _world = world;
        _registry = registry;
        _particles = particles;
        _playSound = playSound;
        player.BlockPlaced += OnPlaced;
    }

    private ushort BlockAt(Vector3 cell, int below = 0) => _world.GetBlockAt((int)cell.X, (int)cell.Y - below, (int)cell.Z);

    private void OnPlaced(Vector3 cell, ushort block)
    {
        // What grows, rots or fills up does so silently.
        if (_registry.SlowChangeOf(block) is not { Over: BlockRules.HeatTag } || !_registry.HasTag(BlockAt(cell, below: 1), BlockRules.HeatTag)) return;
        _cooking[cell] = block;
        _playSound(cell + new Vector3(0.5f, 0, 0.5f), SoundLibrary.Sizzle);
    }

    public void Update(float seconds)
    {
        if (_cooking.Count == 0 || (_sinceLook += seconds) < LookSeconds) return;
        _sinceLook = 0;
        foreach (var (cell, raw) in _cooking.ToList())
        {
            ushort now = BlockAt(cell);
            if (now == raw) continue;
            _cooking.Remove(cell);
            if (now != _registry.SlowChangeOf(raw)?.Into) continue;
            var top = cell + new Vector3(0.5f, 0.4f, 0.5f);
            _particles.Burst(top, _registry.Get(now, BlockRegistry.Top), count: 10, outward: 0.7f, up: 2.2f, wet: false, smaller: 0.6f);
            _playSound(top, SoundLibrary.Sizzle);
        }
    }
}
