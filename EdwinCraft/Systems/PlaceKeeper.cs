using System.Numerics;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>Keeps the player's <see cref="Core.Player.Places"/> up to date and saves them with the world.</summary>
public sealed class PlaceKeeper : IGameFeature
{
    public static int Order => 90;

    public static IGameSystem? Create(GameWorld game) => new PlaceKeeper(game.Player, game.SaveFolder);

    public void FillHud(HudState hud) => hud.Target = Places.Target;

    private readonly PlayerCharacter _player;
    private readonly string? _directory;

    public Places Places { get; } = new();

    /// <param name="directory">The world's folder, or null when nothing is saved.</param>
    public PlaceKeeper(PlayerCharacter player, string? directory)
    {
        (_player, _directory) = (player, directory);
        Places.SetBed(player.Bed);
        if (directory != null) PlacesSave.TryLoad(directory)?.Restore(Places);
    }

    public void Tick(double seconds) => Places.SetBed(_player.Bed);

    public void Died(Vector3 feet) => Places.SetDeath((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Y), (int)MathF.Floor(feet.Z));

    public void Save()
    {
        if (_directory != null) PlacesSave.From(Places).TrySave(_directory);
    }
}
