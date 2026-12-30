using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Core.Terrain.Selection;
using Silk.NET.Windowing;

namespace EdwinCraft.Systems;

/// <summary>What a feature can ask of the running game besides the world itself.</summary>
public interface IGameHost
{
    /// <summary>Whether a menu or page is open.</summary>
    bool Paused { get; }
    void Pause();
    void Resume();
    /// <param name="lost">The connection that was lost, for the menu to say so and try again.</param>
    void ReturnToMenu(LostConnection? lost = null);
    /// <summary>Opens a page over the game, which is paused until the page is closed.</summary>
    void ShowPage(IUiPage page);
    /// <summary>Shows a short text in the middle of the screen.</summary>
    void ShowNotice(string text);
    /// <summary>The same, but not over a text that is still to be read: false then.</summary>
    bool TryShowNotice(string text);
    /// <summary>Saves the player and every feature's state now.</summary>
    void SavePlayer();
}

/// <summary>The running world as features see it (<see cref="IGameFeature.Create"/>).</summary>
public sealed class GameWorld(IReadOnlyList<IGameSystem> systems)
{
    public required IGameHost Host { get; init; }
    public required IWindow Window { get; init; }
    public required Gpu Gpu { get; init; }
    public required EngineContext Engine { get; init; }
    public required PlayerCharacter Player { get; init; }
    public required PlayerMovement Movement { get; init; }
    public required Renderer Renderer { get; init; }
    public required InputManager Input { get; init; }
    public required WorldClock Clock { get; init; }
    /// <summary>The rain at every place.</summary>
    public required LocalWeather Weather { get; init; }
    public required BlockParticles Particles { get; init; }
    public required CharacterCast Characters { get; init; }
    public required ChunkRequestor Chunks { get; init; }
    /// <summary>The server joined from the menu; null in single player.</summary>
    internal PendingJoin? Join { get; init; }
    /// <summary>The biome at x, z; null in a world without biomes.</summary>
    public required Func<int, int, Biome>? BiomeAt { get; init; }

    public GameSettings Settings => Engine.Settings;
    /// <summary>Which biome lies where, and what falls from its sky.</summary>
    public BiomeMap Biomes => Engine.TerrainGenerator.Biomes;
    public BlockRegistry Registry => Engine.BlockRegistry;
    public World World => Engine.World;
    public BlockRules Rules => Engine.Rules;
    /// <summary>The folder of the saved world; null when nothing is saved.</summary>
    public string? SaveFolder => Engine.ChunkStore?.Directory;

    public bool IsNight => DayCycle.Nightness(Clock.Daylight) > 0.5f;
    /// <summary>Whether it rains or snows where the player is.</summary>
    public bool IsRaining => Weather.RainAt(Player.Camera.Position) > LocalWeather.Noticed;
    /// <summary>Whether the world on the screen is one tried out in the Node Editor, which must stay as it is and is not saved.</summary>
    public bool ShowsLiveTree => Find<NodeEditorSession>()?.LiveTreeApplied == true;

    /// <summary>Where the picture is taken from: the player's eyes or the debug camera.</summary>
    public Vector3 ViewPosition => (Find<CameraRig>()?.Debug ?? Player.Camera).Position;

    /// <summary>The connection to a server; null in single player.</summary>
    public Multiplayer? Multiplayer => Find<Multiplayer>();

    /// <summary>Another feature, or null when it is off or comes later in the order.</summary>
    public T? Find<T>() where T : class
    {
        foreach (var system in systems)
            if ((system is GuardedFeature mod ? mod.Inner : system) is T found) return found;
        return null;
    }

    /// <summary>The mod's feature that is being called right now, to know whom keys, pages and the like belong to.</summary>
    internal GuardedFeature? Running { get; set; }

    /// <summary>A loaded mod with its settings and folder; null when it is not loaded.</summary>
    public ModEntry? Mod(string id) => ContentFolders.Mods.Find(id);

    private readonly List<Actions> _keys = [];

    /// <summary>Calls <paramref name="pressed"/> when a key from a mod's Keys/keys.json ("my_mod:open") is pressed while no menu is open.</summary>
    public void OnKey(string name, Action pressed)
    {
        var action = ActionOf(name);
        var guarded = Guarded(pressed);
        _keys.Add(action);
        Input.SetActionBindings(action, () =>
        {
            if (!Host.Paused) guarded();
        });
    }

    /// <summary>Whether such a key is held.</summary>
    public bool IsKeyHeld(string name) => Input.IsActionPressed(ActionOf(name));

    private static Actions ActionOf(string name) =>
        ActionCatalog.Find(name)?.Action ?? throw new ArgumentException($"there is no key '{name}'; it belongs into Keys/keys.json");

    /// <summary>Opens a page over the game, which is paused until the page is closed.</summary>
    public void ShowPage(IUiPage page) => Host.ShowPage(page);

    private readonly List<IUiElement> _display = [];
    private readonly List<(Func<string> Text, Action Chosen)> _pauseEntries = [];

    /// <summary>Parts of the display that features added.</summary>
    public IReadOnlyList<IUiElement> Display => _display;
    /// <summary>Lines in the pause menu that features added.</summary>
    public IReadOnlyList<(Func<string> Text, Action Chosen)> PauseEntries => _pauseEntries;

    /// <summary>Draws something over the world in every frame, as long as no page covers it.</summary>
    public void AddToDisplay(IUiElement element) => _display.Add(Running is { } mod ? new GuardedElement(element, mod) : element);

    /// <summary>Adds a line to the pause menu.</summary>
    public void AddToPauseMenu(Func<string> text, Action chosen)
    {
        string shown = "";
        var read = Guarded(() => shown = text());
        _pauseEntries.Add((() => { read(); return shown; }, Guarded(chosen)));
    }

    // Belongs to the feature that hands it over, also when it runs later.
    private Action Guarded(Action action) => Running is { } mod ? () => mod.Run(action) : action;

    /// <summary>The world closes: the keys must not reach into it any more.</summary>
    internal void ReleaseKeys()
    {
        foreach (var action in _keys) Input.SetActionBindings(action, () => { });
    }

    /// <summary>Plays a sound from Content/&lt;Namespace&gt;/Sounds at a place; silent without a sound device.</summary>
    public void PlaySound(Vector3 position, string sound) => Find<Ambience>()?.PlayEffect(position, sound);
}
