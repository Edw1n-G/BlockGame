using System.Numerics;
using EdwinCraft.Core.Cartography;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Systems;

/// <summary>
/// The map the player carries: draws the land around them while they walk, as far as their ink and paints allow
/// (<see cref="MapPainter"/>), and opens it to be looked at and drawn on by hand. A flying player has a map and every paint. Each
/// player draws alone, so a server knows nothing of it.
/// </summary>
public sealed class Maps : IGameFeature
{
    public static int Order => 215;

    public static IGameSystem? Create(GameWorld game) => MapPaints.Load(game.Registry) is { } paints ? new Maps(game, paints) : null;

    /// <summary>How often the land is looked at while the player moves, while they stand still, and until all around them is loaded.</summary>
    private const float MovingSeconds = 0.5f, StandingSeconds = 4, LoadingSeconds = 1;
    private const float MovedBlocks = 4;

    private readonly GameWorld _game;
    private readonly MapPainter _painter;
    private readonly MapSurvey _survey;
    private readonly string? _file;
    private Task<List<SurveyedCell>>? _looking;
    private float _sinceLook = StandingSeconds;
    private Vector3 _lookedFrom;
    private bool _sawEverything, _toldInkIsOut;

    private Maps(GameWorld game, MapPaints paints)
    {
        _game = game;
        var (map, used) = (new PaintedMap(), new int[paints.All.Count]);
        if (game.SaveFolder is { } folder)
        {
            _file = Path.Combine(folder, PaintedMap.FileName);
            try { (map, used) = PaintedMap.Load(_file, paints); }
            catch (InvalidDataException e)
            {
                // Never written over, so it is not lost for good.
                Console.Error.WriteLine($"[Map] {e.Message}; this time the map is not saved");
                _file = null;
            }
        }
        _painter = new MapPainter(map, paints, used);
        _survey = new MapSurvey(paints, game.Registry.IsFluid, new ChunkReader(game.World).BlockAt, paints.Of(game.Registry.GetRoleBlock(Core.Blocks.BlockRoles.Leaves)));
        game.Input.SetActionBindings(Actions.OpenMap, Open);
        game.Player.UseHeld += Use;
    }

    /// <summary>What the drawing is paid with; null while flying, when everything is free.</summary>
    private Inventory? Carried => _game.Player.IsWalking ? _game.Player.Inventory : null;

    private bool HasMap => Carried is not { } carried || carried.Count(_painter.Paints.Map) > 0;

    private bool Use(ushort held, bool repeated)
    {
        if (held != _painter.Paints.Map) return false;
        if (!repeated) Open();
        return true;
    }

    private void Open()
    {
        if (_game.Host.Paused) return;
        if (!HasMap) _game.Host.ShowNotice(T("map.none"));
        else _game.Host.ShowPage(new MapPage(_painter, _game.Registry, () => Carried, _game.Player.Camera.Position, _game.Player.Camera.Front, _game.Input.Bindings));
    }

    public void Update(float seconds)
    {
        if (_looking is { IsCompleted: true } done)
        {
            _looking = null;
            if (done.IsCompletedSuccessfully) Sketch(done.Result);
            else Console.Error.WriteLine($"[Map] Looking at the land failed: {done.Exception?.GetBaseException()}");
        }
        _sinceLook += seconds;
        var eye = _game.Player.Camera.Position;
        bool moved = Vector3.DistanceSquared(eye, _lookedFrom) > MovedBlocks * MovedBlocks;
        if (_looking != null || _sinceLook < (moved ? MovingSeconds : _sawEverything ? StandingSeconds : LoadingSeconds) || !_painter.Map.DrawsItself || !HasMap || _game.ShowsLiveTree) return;
        (_sinceLook, _lookedFrom) = (0, eye);
        var (x, y, z) = ((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z));
        // The forest belongs to the main thread, so its trees are gathered here.
        var trees = _game.Find<Trees>()?.Forest.Nearby(x, y, z, MapSurvey.Radius * PaintedMap.CellBlocks, slope: 64)
            .Select(tree => new MapTree(x + WorldWrap.Block(tree.X - x), z + WorldWrap.Block(tree.Z - z), tree.RoughBounds().Reach)).ToList();
        _looking = Task.Run(() => _survey.Look(x, y, z, trees));
    }

    private void Sketch(List<SurveyedCell> cells)
    {
        _sawEverything = cells.Count == MapSurvey.Cells;
        // Meanwhile the map may have been put away.
        if (!HasMap) return;
        if (_painter.Sketch(cells, Carried)) _toldInkIsOut = false;
        else if (!_toldInkIsOut) _toldInkIsOut = _game.Host.TryShowNotice(T("map.no_ink"));
    }

    public void Save()
    {
        if (_file == null || !_painter.Map.Unsaved) return;
        try
        {
            _painter.Map.Save(_file, _painter.Paints, _painter.Used);
            _painter.Map.Unsaved = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Map] Could not save {_file}: {e.Message}");
        }
    }

    public void Exit() => _game.Input.SetActionBindings(Actions.OpenMap, () => { });

    /// <summary>Reads blocks one below the other without looking up their chunk each time. For one thread at a time.</summary>
    private sealed class ChunkReader(World world)
    {
        private (int X, int Y, int Z) _place = (int.MinValue, 0, 0);
        private ChunkData? _chunk;
        private long _read;

        public ushort? BlockAt(int x, int y, int z)
        {
            var place = (x >> 4, y >> 4, z >> 4);
            // Looked up again now and then: the chunk may have been replaced or unloaded.
            if (place != _place || (++_read & 0xFFF) == 0)
            {
                _place = place;
                _chunk = world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z));
            }
            return _chunk?.GetBlock(x & 15, y & 15, z & 15);
        }
    }
}
