using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Networking;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Chests in the running game: opens the one the player uses, moves blocks between it and the inventory, and gives a
/// player who breaks one what was in it. In a local world the contents are kept here and saved in the world's folder; on
/// a server they belong to the server, and this only asks and shows its answers. Furnaces are chests that work on
/// what is in them (<see cref="Furnaces"/>), here or on the server.
/// </summary>
public sealed class ChestStorage : IGameFeature, IChestMoves
{
    public static int Order => 70;

    public static IGameSystem? Create(GameWorld game)
    {
        var chests = new ChestStorage(game.Player, game.World, game.Registry, game.SaveFolder, game.Engine.TerrainGenerator.LootAt, game.Multiplayer, game.PlaySound);
        chests.Opened += game.Host.Pause;
        return chests;
    }

    public bool HasMenu => Open != null;

    public void CloseMenu() => Close();

    public void FillHud(HudState hud) => hud.Chest = Open;

    private readonly PlayerCharacter _player;
    private readonly BlockRegistry _registry;
    private readonly ushort _chest;
    private readonly string? _file, _furnaceFile;
    private readonly World _world;
    private readonly Furnaces _furnaces;
    private readonly Smelting _smelting;
    private readonly FixedTick _pausedTick = new(20);
    private readonly Chests _chests;
    private readonly Multiplayer? _server;
    private readonly Action<Vector3, string> _playSound;
    private bool _readable = true;
    // The chest whose first answer from the server is still on its way.
    private (int X, int Y, int Z)? _asked;
    private (int X, int Y, int Z) _cell;
    // Whether what the server gives next belongs into the hand.
    private bool _intoHand;

    /// <param name="saveDirectory">The world's folder; null keeps the contents in memory only.</param>
    /// <param name="found">What a chest the world made holds (<see cref="Core.Terrain.Generation.TerrainGenerator.LootAt"/>); null where all are empty.</param>
    /// <param name="server">The server that keeps the contents; null in a local world.</param>
    public ChestStorage(PlayerCharacter player, World world, BlockRegistry registry, string? saveDirectory, Func<int, int, int, ushort, IReadOnlyList<(ushort Block, int Count)>?>? found,
        Multiplayer? server, Action<Vector3, string> playSound)
    {
        _player = player;
        _registry = registry;
        _chest = registry.GetRoleBlock(BlockRoles.Chest);
        _world = world;
        _server = server;
        _playSound = playSound;
        _chests = new Chests((x, y, z) => found?.Invoke(x, y, z, _chest), registry.ItemRules);
        _smelting = Smelting.Load(registry);
        _furnaces = new Furnaces(_chests, _smelting, registry.GetRoleBlock(BlockRoles.Furnace), registry.GetRoleBlock(BlockRoles.FurnaceLit),
            (x, y, z) => world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z)) == null ? null : world.GetBlockAt(x, y, z),
            (x, y, z, block) => world.SetBlock(x, y, z, block));
        if (server == null && saveDirectory != null)
        {
            _file = Path.Combine(saveDirectory, ChestStore.FileName);
            _furnaceFile = Path.Combine(saveDirectory, FurnaceStore.FileName);
            try
            {
                ChestStore.Load(_file, _chests, registry);
                FurnaceStore.Load(_furnaceFile, _furnaces, registry);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Saving would replace a file that someone may still be able to repair.
                _readable = false;
                Console.Error.WriteLine($"[Chests] Could not load the chests: {e.Message}. Chests and furnaces are not saved in this session.");
            }
        }
        player.ChestUsed += OnUsed;
        player.BlockBroken += OnBroken;
        if (server != null) server.ChestAnswered += OnAnswer;
    }

    /// <summary>The chest whose contents are on the screen; null while none is.</summary>
    public ChestView? Open { get; private set; }

    /// <summary>Raised when a chest is ready to be shown.</summary>
    public event Action? Opened;

    public void Close()
    {
        Open = null;
        _intoHand = false;
    }

    public void Tick(double seconds)
    {
        if (_server == null) _furnaces.Step((float)seconds);
    }

    /// <summary>An open menu stops a local world, but whoever looks into a furnace wants to see it work.</summary>
    public void WhilePaused(double seconds)
    {
        if (Open?.Furnace == null) return;
        for (int steps = _pausedTick.Advance(seconds); steps > 0; steps--) Tick(_pausedTick.StepSeconds);
    }

    private void OnUsed(int x, int y, int z)
    {
        if (_server is { } server)
        {
            _asked = Cell(x, y, z);
            server.SendChest(x, y, z, 0, 0);
        }
        else
        {
            // Also puts out one that was left burning by a game that ended without saving.
            if (_furnaces.IsFurnace(_world.GetBlockAt(x, y, z))) _furnaces.Wake(x, y, z);
            Show(Cell(x, y, z), _chests.At(x, y, z));
        }
    }

    private void Show((int X, int Y, int Z) cell, Inventory contents)
    {
        _cell = cell;
        bool furnace = _furnaces.IsFurnace(_world.GetBlockAt(cell.X, cell.Y, cell.Z));
        Open = new ChestView(contents, this, furnace ? new FurnaceView(_smelting, () => FireOf(cell)) : null);
        if (!furnace) _playSound(new Vector3(cell.X, cell.Y, cell.Z) + new Vector3(0.5f), "chest_open");
        Opened?.Invoke();
    }

    // A server does not tell how far its furnaces are, but everyone sees the fire.
    private (bool Burning, FurnaceFire? Fire) FireOf((int X, int Y, int Z) cell) =>
        _server == null ? (_furnaces.At(cell.X, cell.Y, cell.Z) is var fire && fire.BurnSeconds > 0, fire)
            : (_world.GetBlockAt(cell.X, cell.Y, cell.Z) == _registry.GetRoleBlock(BlockRoles.FurnaceLit), null);

    Inventory IChestMoves.Contents => Open?.Contents ?? _nothing;
    private readonly Inventory _nothing = new();

    void IChestMoves.Put(int from, int amount, int? slot)
    {
        if (Open is not { } open || _player.Inventory.Slots[from] is not { IsEmpty: false } stack) return;
        amount = Math.Min(amount, stack.Count);
        if (amount <= 0 || open.Furnace != null && !_smelting.Accepts(stack.Item)) return;
        bool byHand = from == Inventory.HandSlot;
        // The server has the last word on the chest; what it gives back comes with its answer.
        if (_server is { } server)
        {
            if (!server.SendChest(_cell.X, _cell.Y, _cell.Z, stack.Item, (short)amount, slot)) return;
            _player.Inventory.TakeAt(from, amount);
            _intoHand = byHand;
            return;
        }
        _player.Inventory.TakeAt(from, amount);
        Receive(Chests.Move(open.Contents, stack.Item, amount, slot), byHand);
        if (open.Furnace != null) _furnaces.Wake(_cell.X, _cell.Y, _cell.Z);
    }

    void IChestMoves.Take(int slot, int amount, bool intoHand)
    {
        if (Open is not { } open || slot < 0 || slot >= open.Contents.Slots.Count || open.Contents.Slots[slot] is not { IsEmpty: false } stack) return;
        amount = Math.Min(amount, stack.Count);
        if (_server is { } server)
        {
            if (server.SendChest(_cell.X, _cell.Y, _cell.Z, stack.Item, (short)-amount, slot)) _intoHand = intoHand;
            return;
        }
        Receive(Chests.Move(open.Contents, stack.Item, -amount, slot), intoHand);
        if (open.Furnace != null) _furnaces.Wake(_cell.X, _cell.Y, _cell.Z);
    }

    private void Receive(ItemStack given, bool intoHand)
    {
        if (intoHand) _player.Inventory.Hold(given.Item, given.Count);
        else _player.Inventory.Add(given.Item, given.Count);
    }

    private void OnAnswer(ChestContentsPacket answer)
    {
        foreach (var (block, count) in answer.Given) Receive(new ItemStack(block, count), _intoHand);
        var cell = Cell(answer.X, answer.Y, answer.Z);
        bool first = _asked == cell;
        if (!first && (Open == null || cell != _cell)) return;
        _asked = null;
        var contents = first ? _chests.NewContents() : Open!.Contents;
        contents.SetStacks(answer.Contents.Select(stack => ((int)stack.Slot, new ItemStack(stack.Item, stack.Count))));
        if (first) Show(cell, contents);
    }

    // On a server the contents of a broken chest come as an answer to the edit.
    private void OnBroken(Vector3 position, ushort block)
    {
        if (_server != null || block == 0 || block != _chest && !_furnaces.IsFurnace(block)) return;
        _furnaces.Remove((int)position.X, (int)position.Y, (int)position.Z);
        foreach (var (stored, count) in _chests.Empty((int)position.X, (int)position.Y, (int)position.Z)) _player.Inventory.Add(stored, count);
    }

    private static (int, int, int) Cell(int x, int y, int z) => (WorldWrap.Block(x), y, WorldWrap.Block(z));

    public void Save()
    {
        if (_file == null || !_readable) return;
        try
        {
            ChestStore.Save(_file, _chests, _registry);
            FurnaceStore.Save(_furnaceFile!, _furnaces, _registry);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Chests] Could not save: {e.Message}"); }
    }

    public void Exit()
    {
        _player.ChestUsed -= OnUsed;
        _player.BlockBroken -= OnBroken;
        if (_server != null) _server.ChestAnswered -= OnAnswer;
        Open = null;
    }
}
