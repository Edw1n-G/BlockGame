using System.Numerics;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.Societies;
using EdwinCraft.Graphics.UI.Pages;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Systems;

/// <summary>
/// Shows the caravans of <see cref="Villages"/> as people on the roads (<see cref="CaravanPeople"/>), whom one can talk to, go along
/// with or rob.
/// </summary>
public sealed class Traders : IGameFeature
{
    public static int Order => 218;

    public static IGameSystem? Create(GameWorld game) =>
        game.Find<Villages>() is { } villages && game.Engine.TerrainGenerator.Planet is { } planet && game.Characters.Npcs is { } people
            ? new Traders(game, villages, new(villages.Rounds, new(villages.Rounds, planet), people)) : null;

    private readonly GameWorld _game;
    private readonly Villages _villages;
    private readonly CaravanPeople _people;

    private Traders(GameWorld game, Villages villages, CaravanPeople people)
    {
        (_game, _villages, _people) = (game, villages, people);
        people.Accompanied += home => _game.Host.TryShowNotice(T("caravan.thanks", home.Name));
    }

    public void Tick(double seconds)
    {
        if (!_game.ShowsLiveTree) _people.Update((float)seconds, _game.Player.Camera.Position, _villages.Now);
    }

    /// <summary>What someone who goes with a caravan says of it; null for all others.</summary>
    public string? JourneyOf(Entity entity) => _people.JourneyOf(entity) is { } letter ? CaravanTexts.Told(letter, _villages.Rounds) : null;

    /// <summary>The player hit someone. What a carrier drops falls on the ground.</summary>
    public void Hurt(Entity entity)
    {
        var journey = _people.JourneyOf(entity);
        var loot = _people.Hurt(entity);
        foreach (var stack in loot) _game.Find<ItemsOnTheGround>()?.Drop(stack, entity.Body.Position + Vector3.UnitY, Vector3.UnitY * 2);
        if (loot.Count > 0) _game.Host.TryShowNotice(T("caravan.robbed", _villages.Rounds.Settlements[journey!.Home].Name));
    }
}
