using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Terrain.Selection;

namespace EdwinCraft.Systems;

/// <summary>What a feature can ask of the running game besides the world itself.</summary>
public interface IGameHost
{
    /// <summary>Whether a menu or page is open.</summary>
    bool Paused { get; }
    void Pause();
    void Resume();
    void ReturnToMenu();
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
    public required Gpu Gpu { get; init; }
    public required EngineContext Engine { get; init; }
    public required PlayerCharacter Player { get; init; }
    public required PlayerMovement Movement { get; init; }
    public required Renderer Renderer { get; init; }
    public required InputManager Input { get; init; }
    public required WorldClock Clock { get; init; }
    public required BlockParticles Particles { get; init; }
    public required CharacterCast Characters { get; init; }
    public required ChunkRequestor Chunks { get; init; }
    /// <summary>The biome at x, z; null in a world without biomes.</summary>
    public required Func<int, int, Biome>? BiomeAt { get; init; }

    public GameSettings Settings => Engine.Settings;
    public BlockRegistry Registry => Engine.BlockRegistry;
    public World World => Engine.World;
    public BlockRules Rules => Engine.Rules;
    /// <summary>The folder of the saved world; null when nothing is saved.</summary>
    public string? SaveFolder => Engine.ChunkStore?.Directory;

    public bool IsNight => DayCycle.Nightness(Clock.Daylight) > 0.5f;
    public bool IsRaining => Clock.RainIntensity > 0.1f;
    /// <summary>Whether the world on the screen is one tried out in the Node Editor, which must stay as it is and is not saved.</summary>
    public bool ShowsLiveTree => NodeEditorSession.Active?.LiveTreeApplied == true;

    /// <summary>Where the picture is taken from: the player's eyes or the debug camera.</summary>
    public Vector3 ViewPosition => (Find<CameraRig>()?.Debug ?? Player.Camera).Position;

    /// <summary>The connection to a server; null in single player.</summary>
    public Multiplayer? Multiplayer => Find<Multiplayer>();

    /// <summary>Another feature, or null when it is off or comes later in the order.</summary>
    public T? Find<T>() where T : class
    {
        foreach (var system in systems)
            if (system is T found) return found;
        return null;
    }

    /// <summary>Plays a sound from Content/&lt;Namespace&gt;/Sounds at a place; silent without a sound device.</summary>
    public void PlaySound(Vector3 position, string sound) => Find<Ambience>()?.PlayEffect(position, sound);
}
