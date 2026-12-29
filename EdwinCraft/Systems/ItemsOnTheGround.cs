using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Player;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Systems;

/// <summary>
/// What the player has no room for or throws away lies on the ground (<see cref="LooseItems"/>) until they walk over it with room
/// for it. Saved in the world's folder. On a server every player has their own: like the inventory, they are the business of the
/// player's game.
/// </summary>
public sealed class ItemsOnTheGround : IGameFeature
{
    public const string FileName = "loose_items.json";
    private const string Sound = "pickup";
    private const float ThrowSpeed = 5;
    /// <summary>Seconds between two looks for something to pick up.</summary>
    private const double PickUpSeconds = 0.2;

    public static int Order => 75;

    public static IGameSystem? Create(GameWorld game) => new ItemsOnTheGround(game.Player, game.World, game.Registry, game.Renderer, game.SaveFolder,
        game.PlaySound, () => game.Host.TryShowNotice(T("inventory.full")));

    private readonly PlayerCharacter _player;
    private readonly BlockRegistry _registry;
    private readonly LooseItems _items;
    private readonly string? _file;
    private readonly bool _readable = true;
    private readonly Action<Vector3, string> _playSound;
    private readonly Action _tellFull;
    private double _untilPickUp;

    public ItemsOnTheGround(PlayerCharacter player, World world, BlockRegistry registry, Renderer renderer, string? saveFolder, Action<Vector3, string> playSound, Action tellFull)
    {
        (_player, _registry, _playSound, _tellFull) = (player, registry, playSound, tellFull);
        _items = new LooseItems((x, y, z) => world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z)) == null ? null
            : !world.IsSolidForMovement(x, y, z) ? 0 : world.ShapeAt(x, y, z) == BlockShape.LowerHalf ? 0.5f : 1, world.IsFluid, world.Current);
        renderer.AddPass(new LooseItemPass(renderer.Gpu, _items, registry));
        if (saveFolder == null) return;
        _file = Path.Combine(saveFolder, FileName);
        try
        {
            _items.Load(SafeFile.Read(_file, stream => JsonSerializer.Deserialize<List<SavedLooseItem?>>(stream)) ?? [],
                name => registry.TryGetBlockId(name, out ushort id) ? id : null);
        }
        catch (InvalidDataException e)
        {
            // Saving would replace a file that someone may still be able to repair.
            _readable = false;
            Console.Error.WriteLine($"[Items] Could not load {_file}: {e.Message}. Things on the ground are not saved in this session.");
        }
    }

    // While a menu is open too, so that what is thrown out of it flies at once.
    public void BeforeRender(Camera viewer, bool paused) => LayDown();

    public void Tick(double seconds)
    {
        _items.Step((float)seconds);
        if ((_untilPickUp -= seconds) > 0) return;
        _untilPickUp = PickUpSeconds;
        if (_player.IsWalking && !_player.Health.IsDead && _items.PickUp(_player.Camera.Position - new Vector3(0, Core.PhysicsSystem.PlayerBody.EyeHeight, 0), _player.Inventory) > 0)
            _playSound(_player.Camera.Position, Sound);
    }

    /// <summary>Lets something lie in the world that nobody carried.</summary>
    public void Drop(ItemStack stack, Vector3 from, Vector3 velocity) => _items.Drop(stack, from, velocity, thrown: false);

    private void LayDown()
    {
        while (_player.ToDrop.TryDequeue(out var drop))
        {
            if (drop.Stack.IsEmpty) continue;
            var ahead = _player.Camera.Front;
            _items.Drop(drop.Stack, _player.Camera.Position - new Vector3(0, 0.3f, 0), drop.Thrown ? ahead * ThrowSpeed + Vector3.UnitY : ahead, drop.Thrown);
            if (!drop.Thrown) _tellFull();
        }
    }

    public void Save()
    {
        LayDown();
        if (_file == null || !_readable) return;
        var saved = _items.ToSaved(_registry.GetBlockName);
        if (saved.Count == 0 && !File.Exists(_file)) return;
        try { SafeFile.Write(_file, stream => JsonSerializer.Serialize(stream, saved)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Items] Could not save: {e.Message}"); }
    }
}
