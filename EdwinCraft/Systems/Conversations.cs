using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Societies;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Pages;

namespace EdwinCraft.Systems;

/// <summary>
/// Talking to people: the place button on one opens what they say and what they trade (<see cref="NpcTraits.Trades"/>).
/// Someone who was hit does not trade until they have recovered. Inventories belong to each player's own game, so this
/// is the same on a server. Residents also ask each player for favours (<see cref="Errands"/>).
/// </summary>
public sealed class Conversations : IGameFeature
{
    public static int Order => 120;

    public static IGameSystem? Create(GameWorld game)
    {
        var conversations = new Conversations(game.Registry, () => game.IsNight, () => game.IsRaining,
            () => (long)(game.Clock.WeatherSeconds / game.Clock.DayLengthSeconds), game.SaveFolder)
        {
            ForecastHere = () => game.Weather.Next(game.Player.Camera.Position, ForeseenSeconds),
            JourneyOf = entity => game.Find<Traders>()?.JourneyOf(entity),
            VillageOf = entity => game.Find<Villages>() is not { } villages || villages.WhoIs(entity) is not { } who ? null : new(who, villages.Rounds.Rules, () =>
            {
                // Else the page would lead back to the pause menu, as the conversation is over.
                game.Host.Resume();
                villages.Open();
            })
        };
        conversations.Opened += game.Host.Pause;
        return conversations;
    }

    /// <summary>People see rain coming about so long before it arrives.</summary>
    private const double ForeseenSeconds = 600;

    /// <summary>The next rain where the player is; residents speak of it.</summary>
    public Func<Forecast?>? ForecastHere { get; init; }

    /// <param name="Who">What they are in their settlement.</param>
    /// <param name="Show">Opens the page where one brings things.</param>
    public sealed record Village(Villager Who, SocietyRules Rules, Action Show);

    /// <summary>Asked about everyone the player talks to; null for those without a settlement.</summary>
    public Func<Entity, Village?>? VillageOf { get; init; }

    /// <summary>What travellers say of their journey before anything else; null for all others.</summary>
    public Func<Entity, string?>? JourneyOf { get; init; }

    public bool HasMenu => Open != null;

    public void CloseMenu() => Close();

    public void FillHud(HudState hud) => hud.Conversation = Open;

    private readonly BlockRegistry _registry;
    private readonly Func<bool> _isNight, _isRaining;
    private readonly Func<long> _day;
    private readonly string? _file;
    private readonly Errands _errands = new();
    private readonly Random _random = new();
    private string? _last;

    /// <param name="day">Number of the day in this world: each brings new errands.</param>
    /// <param name="worldDirectory">Where the errands done are kept; null keeps them only until the world closes.</param>
    public Conversations(BlockRegistry registry, Func<bool> isNight, Func<bool> isRaining, Func<long>? day = null, string? worldDirectory = null)
    {
        (_registry, _isNight, _isRaining, _day) = (registry, isNight, isRaining, day ?? (() => 0));
        if (worldDirectory == null) return;
        string file = Path.Combine(worldDirectory, Errands.FileName);
        try
        {
            _errands = Errands.Load(file);
            _file = file;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Saving would replace a file that someone may still be able to repair.
            Console.Error.WriteLine($"[Errands] Could not load {file}: {e.Message}. Errands are not saved in this session.");
        }
    }

    /// <summary>The conversation on the screen; null while there is none.</summary>
    public ConversationView? Open { get; private set; }

    /// <summary>Raised when someone has answered.</summary>
    public event Action? Opened;

    /// <summary>What the place button does with a character; null when it is not someone to talk to.</summary>
    public Action<bool>? UseOf(Entity entity)
    {
        // Asked every frame while one is under the crosshair.
        var model = entity.Animator.Model;
        if (model.Npc.Animal || entity.KnockedOut || !UiText.All.ContainsKey(SmallTalk.NameKey(model.Name))) return null;
        return _ => Start(entity);
    }

    private string? Say(Entity entity) => SmallTalk.Pick(entity.Animator.Model, entity.Health < Npc.MaxHealth, _isNight(), _isRaining(),
        UiText.All.ContainsKey, _random, _last, ForecastHere?.Invoke()?.From);

    private void Start(Entity entity)
    {
        var model = entity.Animator.Model;
        var village = VillageOf?.Invoke(entity);
        bool unwelcome = village != null && Dealings.StandingOf(village.Who.Home.Esteem) == Standing.Unwelcome;
        var trades = entity.Health < Npc.MaxHealth || unwelcome ? [] : Resolve(model.Npc.Trades);
        Open = new ConversationView(UiText.T(SmallTalk.NameKey(model.Name)), JourneyOf?.Invoke(entity) ?? Next(), trades, () => Open = Open! with { Line = Next() }, unwelcome ? null : ErrandOf(entity),
            village == null ? null : new HomeView(HomeTexts.About(village.Who, village.Rules), () =>
            {
                Close();
                village.Show();
            }));
        Opened?.Invoke();

        string Next()
        {
            _last = Say(entity) ?? _last;
            return _last is { } line ? UiText.T(line) : "";
        }
    }

    private IReadOnlyList<Recipe> Resolve(IEnumerable<RecipeDefinition> deals) =>
        Crafting.Resolve(deals, block => _registry.TryGetBlockId(block, out ushort id) ? id : null);

    private ErrandView? ErrandOf(Entity entity)
    {
        ulong? home = entity switch { Npc npc => npc.House?.Seed, RemoteNpc shared => shared.House, _ => null };
        if (home is not { } house || entity.Health != Npc.MaxHealth) return null;
        var (model, day) = (entity.Animator.Model, _day());
        if (_errands.For(house, model.Npc.Errands.Count, day) is not { } index || Resolve([model.Npc.Errands[index]]) is not [var deal]) return null;
        return new ErrandView(UiText.T(SmallTalk.ErrandKey(model.Name, index)), deal, () =>
        {
            _errands.Complete(house, day);
            int thanks = 0;
            while (UiText.All.ContainsKey($"{SmallTalk.Thanks}.{thanks}")) thanks++;
            Open = Open! with { Line = UiText.T($"{SmallTalk.Thanks}.{_random.Next(thanks)}"), Errand = null };
        });
    }

    public void Save()
    {
        if (_file == null) return;
        try { _errands.Save(_file, _day()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Errands] Could not save: {e.Message}"); }
    }

    public void Close() => Open = null;

    public void Exit() => Open = null;
}
