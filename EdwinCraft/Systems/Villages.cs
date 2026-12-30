using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Societies;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;

namespace EdwinCraft.Systems;

/// <summary>
/// Lets the settlements of a planet live (<see cref="SocietyRounds"/>) while the world runs: a round for every
/// <see cref="SocietyRounds.RoundSeconds"/> of world time, and those that a night slept through is long. What they build
/// gets a place (<see cref="SettlementBuildings"/>) and is shown, who comes back is told what happened, and the people one meets
/// do the work the ledger speaks of (<see cref="WorkPlaces"/>).
/// </summary>
public sealed class Villages : IGameFeature
{
    public static int Order => 217;

    // A server would have to run them for everyone; until then its worlds go without.
    public static IGameSystem? Create(GameWorld game)
    {
        if (game.Multiplayer != null || game.Engine.TerrainGenerator.Planet is not { } planet || SocietyRules.Load(game.Registry) is not { } rules) return null;
        var founding = new SocietyFounding(planet, rules);
        string? file = game.SaveFolder is { } folder ? Path.Combine(folder, SocietyStore.FileName) : null;
        IReadOnlyList<Settlement> settlements;
        int round = 0;
        try
        {
            if (file == null) settlements = founding.Found();
            else round = SocietyStore.Load(file, rules, founding.Found, out settlements);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Never written over, so someone may still repair it.
            Console.Error.WriteLine($"[Villages] {e.Message}; this time the villages are not saved");
            (file, settlements) = (null, founding.Found());
        }
        var scheduler = game.Engine.JobScheduler;
        bool Enqueue(IJob job) => scheduler.Enqueue(job, JobPriority.Background);
        var rounds = new SocietyRounds(rules, settlements, round, Enqueue);
        var visits = new Visits(rules);
        SettlementBuildings? buildings = null;
        if (game.Engine.TerrainGenerator.Structures is { } structures)
        {
            var camps = new PlayerCamps(game.Engine.ChunkProvider, game.Engine.TerrainGenerator, game.Registry);
            buildings = new(rounds, structures, game.Engine.TerrainGenerator, camps.Leaves, Enqueue);
            try
            {
                if (file != null) BuildingStore.Load(Path.Combine(game.SaveFolder!, BuildingStore.FileName), rules, structures.Structures, buildings, visits);
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Unlike the ledgers nothing is lost with it: all that they built gets a place again, just not the same.
                Console.Error.WriteLine($"[Villages] {e.Message}; what the villages built is put up again");
            }
        }
        return new Villages(game, rounds, buildings, visits, file);
    }

    // From here on one is no longer in a settlement of this kind.
    private const float VillageRadius = 160, CityRadius = 260;
    private const double LookSeconds = 1;
    // How far foresters go.
    private const float ForestDistance = 36;

    private readonly GameWorld _game;
    private readonly string? _file;
    private readonly SettlementBuildings? _buildings;
    private readonly StructureChanges? _changes;
    private readonly Visits _visits;
    private readonly WorkPlaces _work;
    private double _now;
    // By settlement: what had happened when the player came back to it last.
    private readonly Dictionary<int, News> _news = [];
    private string? _toTell;
    private double _seconds, _sinceLook;
    private float _timeOfDay;

    public SocietyRounds Rounds { get; }

    /// <summary>The time in rounds, with the part of the one that runs.</summary>
    public double Now => Rounds.Reached + _seconds / SocietyRounds.RoundSeconds;

    /// <param name="file">Where they are saved; null for nowhere.</param>
    private Villages(GameWorld game, SocietyRounds rounds, SettlementBuildings? buildings, Visits visits, string? file)
    {
        (_game, Rounds, _buildings, _visits, _file, _timeOfDay) = (game, rounds, buildings, visits, file, game.Clock.TimeOfDay);
        if (buildings != null)
        {
            var ground = new ChunkForestTerrain(game.Engine.ChunkProvider, game.Registry);
            _changes = new(game.Engine.ChunkProvider, game.Registry, game.Engine.TerrainGenerator.Structures!.PavingAt, ground.IsSoil);
        }
        _work = new(rounds.Rules, buildings, place => Around(place, out _), place => game.Find<Trees>()?.Forest.NearestGrown(place, ForestDistance)?.Base);
        if (game.Characters.Npcs is { } people) people.OccupationOf = house => _work.In(house, _now)?.Work;
        game.Input.SetActionBindings(Actions.ToggleVillages, () =>
        {
            if (!game.Host.Paused) Open();
        });
        game.AddToPauseMenu(() => Core.Content.UiText.T("pause.villages"), Open);
    }

    public void Tick(double seconds)
    {
        if (_game.ShowsLiveTree) return;
        _now += seconds;
        _seconds += seconds + Skipped(seconds);
        int rounds = (int)(_seconds / SocietyRounds.RoundSeconds);
        if (rounds > 0)
        {
            _seconds -= rounds * SocietyRounds.RoundSeconds;
            Rounds.Pass(rounds);
        }
        Build();
        if ((_sinceLook += seconds) < LookSeconds) return;
        _sinceLook = 0;
        LookAround();
    }

    private void Build()
    {
        if (_buildings == null || _changes == null) return;
        _buildings.Update();
        while (_buildings.TryTakeChanged(out var building))
        {
            _changes.Add(building.Site, building.Path);
            _game.Find<Trees>()?.Clear(building.Site);
        }
        var feet = _game.Player.Camera.Position;
        _changes.Tick(site => IsBeside(feet, site));
    }

    private static bool IsBeside(Vector3 feet, StructureSite site)
    {
        var way = Directions.Way(new Vector3(site.X, site.MinY, site.Z), feet);
        return way.X >= -1 && way.X <= site.SizeX + 1 && way.Z >= -1 && way.Z <= site.SizeZ + 1 && way.Y >= -1 && way.Y <= site.MaxY - site.MinY + 4;
    }

    // Sees the settlement the player is in, and tells what is new there.
    private void LookAround()
    {
        if (_toTell != null && _game.Host.TryShowNotice(_toTell)) _toTell = null;
        if (Around(_game.Player.Camera.Position, out _) is not { } place || _visits.See(place.Index, place.Look(Rounds.Rules)) is not { IsAny: true } news) return;
        _news[place.Index] = news;
        _toTell = NewsTexts.Notice(place.Name, news, Rounds.Rules);
    }

    /// <summary>The settlement a place is in, or null; and the nearest one.</summary>
    private Settlement? Around(Vector3 at, out Settlement? nearest)
    {
        nearest = Rounds.Settlements.MinBy(place => Flat(Way(at, place)).LengthSquared());
        return nearest != null && Flat(Way(at, nearest)).Length() <= (nearest.Kind == PlaceKind.City ? CityRadius : VillageRadius) ? nearest : null;
    }

    // The world's clock jumps when the player sleeps.
    private double Skipped(double seconds)
    {
        float before = _timeOfDay, now = _timeOfDay = _game.Clock.TimeOfDay;
        if (!_game.Settings.DayNight) return 0;
        double jump = now - before - seconds / _game.Clock.DayLengthSeconds;
        jump -= Math.Floor(jump);
        // Less is only the clock's rounding, more is the clock being set back.
        return jump is > 0.01 and < 0.9 ? jump * Economy.DaySeconds : 0;
    }

    /// <summary>Shows the page of the settlement the player is in.</summary>
    public void Open()
    {
        var here = Around(_game.Player.Camera.Position, out var nearest);
        var visitor = new Visitor(here != null, nearest == null ? default : Way(_game.Player.Camera.Position, nearest),
            here == null ? null : _news.GetValueOrDefault(here.Index), _game.Player.IsWalking ? _game.Player.Inventory : null);
        _game.ShowPage(new VillagePage(Rounds, nearest, visitor, _game.Registry, _game.Input.Bindings));
    }

    /// <summary>Who someone is in their settlement; null for those who live nowhere.</summary>
    public Villager? WhoIs(Entity entity) => entity is Npc { House: { } house } ? _work.In(house, _now) : null;

    /// <summary>The player hit someone. Those who live with them take note.</summary>
    public void Hurt(Entity entity)
    {
        if (WhoIs(entity) is { } hurt) Rounds.Dealings.Hurt(hurt.Home);
    }

    private static Vector3 Way(Vector3 from, Settlement place) => Directions.Way(from, new Vector3(place.X + 0.5f, from.Y, place.Z + 0.5f));

    private static Vector2 Flat(Vector3 way) => new(way.X, way.Z);

    public void Save()
    {
        if (_file == null) return;
        _changes?.Finish();
        try
        {
            SocietyStore.Save(_file, Rounds);
            if (_buildings != null) BuildingStore.Save(Path.Combine(Path.GetDirectoryName(_file)!, BuildingStore.FileName), Rounds.Rules, _buildings, _visits);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Villages] Could not save {_file}: {e.Message}"); }
    }

    public void Exit() => _game.Input.SetActionBindings(Actions.ToggleVillages, () => { });
}
