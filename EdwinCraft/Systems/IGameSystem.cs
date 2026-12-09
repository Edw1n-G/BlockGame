using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// A feature that plugs into a running world. <see cref="States.Game"/> keeps an ordered list of systems and calls
/// these hooks; a system that a mode does not need (frame benchmarks, the Node Editor link when it is off) is simply
/// not created. Every hook has an empty default, so a system implements only what it uses.
/// </summary>
public interface IGameSystem
{
    /// <summary>Once per drawn frame while the game is not paused: input, camera-following effects, visuals.</summary>
    void Update(float seconds) { }

    /// <summary>On the fixed simulation tick (<see cref="Core.Common.FixedTick"/>): world simulation that must not depend on the frame rate.</summary>
    void Tick(double seconds) { }

    /// <summary>Every drawn frame, also while paused, before the world is drawn; <paramref name="viewer"/> is the camera the picture is taken from.</summary>
    void BeforeRender(Camera viewer, bool paused) { }

    /// <summary>When the world is saved (autosave, return to the menu, exit).</summary>
    void Save() { }

    /// <summary>When the world closes: release native resources and reset what the next world must not see.</summary>
    void Exit() { }
}
