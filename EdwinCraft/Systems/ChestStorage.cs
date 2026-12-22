using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Networking;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Chests in the running game: opens the one the player uses, moves blocks between it and the inventory, and gives a
/// player who breaks one what was in it. In a local world the contents are kept here and saved in the world's folder; on
/// a server they belong to the server, and this only asks and shows its answers.
/// </summary>
public sealed class ChestStorage : IGameSystem
{
    private readonly PlayerCharacter _player;
    private readonly BlockRegistry _registry;
    private readonly ushort _chest;
    private readonly string? _file;
    private readonly Chests _chests;
    private readonly Multiplayer? _server;
    private readonly Action<Vector3, string> _playSound;
    private bool _readable = true;
    // The chest whose first answer from the server is still on its way.
    private (int X, int Y, int Z)? _asked;
    private (int X, int Y, int Z) _cell;
    // Where the player wants what they asked the server for.
    private readonly Dictionary<ushort, int> _targets = new();

    /// <param name="saveDirectory">The world's folder; null keeps the contents in memory only.</param>
    /// <param name="structures">The world's buildings, whose chests are not empty; null without any.</param>
    /// <param name="server">The server that keeps the contents; null in a local world.</param>
    public ChestStorage(PlayerCharacter player, BlockRegistry registry, string? saveDirectory, StructurePlacement? structures,
        Multiplayer? server, Action<Vector3, string> playSound)
    {
        _player = player;
        _registry = registry;
        _chest = registry.GetRoleBlock(BlockRoles.Chest);
        _server = server;
        _playSound = playSound;
        _chests = new Chests((x, y, z) => structures?.LootAt(x, y, z, _chest));
        if (server == null && saveDirectory != null)
        {
            _file = Path.Combine(saveDirectory, ChestStore.FileName);
            try { ChestStore.Load(_file, _chests, registry); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Saving would replace a file that someone may still be able to repair.
                _readable = false;
                Console.Error.WriteLine($"[Chests] Could not load {_file}: {e.Message}. Chests are not saved in this session.");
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
        _targets.Clear();
    }

    private void OnUsed(int x, int y, int z)
    {
        if (_server is { } server)
        {
            _asked = Cell(x, y, z);
            server.SendChest(x, y, z, 0, 0);
        }
        else Show(Cell(x, y, z), _chests.At(x, y, z), MoveLocal);
    }

    private void Show((int X, int Y, int Z) cell, Inventory contents, ChestMove move)
    {
        _cell = cell;
        Open = new ChestView(contents, move);
        _playSound(new Vector3(cell.X, cell.Y, cell.Z) + new Vector3(0.5f), "chest_open");
        Opened?.Invoke();
    }

    private void MoveLocal(ushort block, int amount, int? slot)
    {
        if (Open is not { Contents: var contents }) return;
        if (amount > 0) Chests.Move(_player.Inventory, contents, block, amount, fromSlot: slot);
        else Chests.Move(contents, _player.Inventory, block, -amount, toSlot: slot);
    }

    // The server has the last word on the chest; what it gives comes with its answer.
    private void MoveOnServer(ushort block, int amount, int? slot)
    {
        if (amount < 0) amount = -Math.Min(-amount, Inventory.MaxCount - _player.Inventory.Count(block));
        else amount = Math.Min(amount, _player.Inventory.Count(block));
        if (amount == 0 || !_server!.SendChest(_cell.X, _cell.Y, _cell.Z, block, (short)amount)) return;
        if (amount > 0) _player.Inventory.TryTake(block, amount, slot);
        else if (slot is { } target) _targets[block] = target;
    }

    private void OnAnswer(ChestContentsPacket answer)
    {
        foreach (var (block, count) in answer.Given)
            _player.Inventory.Add(block, count, _targets.Remove(block, out int slot) ? slot : null);
        var cell = Cell(answer.X, answer.Y, answer.Z);
        bool first = _asked == cell;
        if (!first && (Open == null || cell != _cell)) return;
        _asked = null;
        var contents = first ? new Inventory() : Open!.Contents;
        contents.SetCounts(answer.Contents);
        if (first) Show(cell, contents, MoveOnServer);
    }

    // On a server the contents of a broken chest come as an answer to the edit.
    private void OnBroken(Vector3 position, ushort block)
    {
        if (block != _chest || _chest == 0 || _server != null) return;
        foreach (var (stored, count) in _chests.Empty((int)position.X, (int)position.Y, (int)position.Z)) _player.Inventory.Add(stored, count);
    }

    private static (int, int, int) Cell(int x, int y, int z) => (WorldWrap.Block(x), y, WorldWrap.Block(z));

    public void Save()
    {
        if (_file == null || !_readable) return;
        try { ChestStore.Save(_file, _chests, _registry); }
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
