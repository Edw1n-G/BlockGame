using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>Shows doors: their leaves (<see cref="DoorSwings"/>) and the sound when the player uses one.</summary>
public sealed class DoorLeaves : IGameFeature
{
    public static int Order => 180;

    public static IGameSystem? Create(GameWorld game) => new DoorLeaves(game.World, game.Registry, game.Renderer, game.Player, () => game.ViewPosition,
        () => game.Characters.Entities.All, game.PlaySound);

    // The leaf creaks open and falls shut with a knock.
    private const string OpenSound = "door_open", CloseSound = "step_wood";
    private readonly PlayerCharacter _player;
    private readonly Func<Vector3> _viewer;
    private readonly Func<IEnumerable<Entity>> _people;
    private readonly Action<Vector3, string> _playSound;
    private readonly DoorSwings? _swings;

    public DoorLeaves(World world, BlockRegistry registry, Renderer renderer, PlayerCharacter player, Func<Vector3> viewer,
        Func<IEnumerable<Entity>> npcs, Action<Vector3, string> playSound)
    {
        _player = player;
        _viewer = viewer;
        _people = npcs;
        _playSound = playSound;
        ushort block = (ushort)Enumerable.Range(1, Math.Max(0, registry.BlockCount - 1)).FirstOrDefault(id => registry.IsDoor((ushort)id));
        if (block == 0) return;
        _swings = new DoorSwings(world, registry);
        renderer.AddPass(new DoorPass(renderer.Gpu, _swings, registry, block));
        player.DoorUsed += OnUsed;
    }

    private void OnUsed(Vector3 position, bool open)
    {
        _swings?.Refresh();
        _playSound(position, open ? OpenSound : CloseSound);
    }

    public void Update(float seconds) =>
        _swings?.Update(seconds, _viewer(), _people().Where(n => !n.Animator.Model.Npc.Animal).Select(n => n.Body.Position));

    public void Exit() => _player.DoorUsed -= OnUsed;
}
