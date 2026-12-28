using EdwinCraft.Core.Settings;
using EdwinCraft.Diagnostics;
using EdwinCraft.Graphics.UI;
using EdwinCraft.States;
using EdwinCraft.Window;
using Silk.NET.Windowing;

namespace EdwinCraft;

/// <summary>
/// What lives as long as the program, beyond a single world: created once in <see cref="Program"/> and handed from
/// state to state. What belongs to a world is in its <see cref="Core.Engine.EngineContext"/> instead.
/// </summary>
public sealed class AppSession(GameSettings settings)
{
    /// <summary>The player's settings; the menu, every world and the window use this one object.</summary>
    public GameSettings Settings { get; } = settings;
    public required WindowSetup WindowSetup { get; init; }
    public IWindow Window => WindowSetup.Window;
    public CrashReport CrashReport { get; init; } = new();
    public OverlaySwitches Overlays { get; } = new();

    /// <summary>The frame benchmark to run instead of the menu, or null.</summary>
    public FrameBenchmarkOptions? Benchmark { get; init; }
    /// <summary>Opens the character workbench instead of the menu, or null.</summary>
    public CharacterPreview.PreviewOptions? Characters { get; init; }
    /// <summary>Opens the tree workbench instead of the menu, or null.</summary>
    public TreePreview.PreviewOptions? Trees { get; init; }
}
