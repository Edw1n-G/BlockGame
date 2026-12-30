using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Societies;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;

namespace EdwinCraft.Systems;

/// <summary>
/// Lets the settlements of a planet live (<see cref="SocietyRounds"/>) while the world runs: a round for every
/// <see cref="SocietyRounds.RoundSeconds"/> of world time, and those that a night slept through is long.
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
        return new Villages(game, new SocietyRounds(rules, settlements, round, job => scheduler.Enqueue(job, JobPriority.Background)), file);
    }

    private readonly GameWorld _game;
    private readonly string? _file;
    private double _seconds;
    private float _timeOfDay;

    public SocietyRounds Rounds { get; }

    /// <param name="file">Where they are saved; null for nowhere.</param>
    private Villages(GameWorld game, SocietyRounds rounds, string? file)
    {
        (_game, Rounds, _file, _timeOfDay) = (game, rounds, file, game.Clock.TimeOfDay);
        game.Input.SetActionBindings(Actions.ToggleVillages, () =>
        {
            if (!game.Host.Paused) Open();
        });
        game.AddToPauseMenu(() => Core.Content.UiText.T("pause.villages"), Open);
    }

    public void Tick(double seconds)
    {
        if (_game.ShowsLiveTree) return;
        _seconds += seconds + Skipped(seconds);
        int rounds = (int)(_seconds / SocietyRounds.RoundSeconds);
        if (rounds == 0) return;
        _seconds -= rounds * SocietyRounds.RoundSeconds;
        Rounds.Pass(rounds);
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

    private void Open()
    {
        var feet = _game.Player.Camera.Position;
        var nearest = Rounds.Settlements.OrderBy(place => Flat(Way(feet, place)).LengthSquared()).FirstOrDefault();
        _game.ShowPage(new VillagePage(Rounds, nearest, nearest == null ? default : Way(feet, nearest), _game.Input.Bindings));
    }

    private static Vector3 Way(Vector3 from, Settlement place) => Directions.Way(from, new Vector3(place.X + 0.5f, from.Y, place.Z + 0.5f));

    private static Vector2 Flat(Vector3 way) => new(way.X, way.Z);

    public void Save()
    {
        if (_file == null) return;
        try { SocietyStore.Save(_file, Rounds); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Villages] Could not save {_file}: {e.Message}"); }
    }

    public void Exit() => _game.Input.SetActionBindings(Actions.ToggleVillages, () => { });
}
