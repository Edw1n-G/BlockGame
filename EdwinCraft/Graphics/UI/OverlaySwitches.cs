namespace EdwinCraft.Graphics.UI;

/// <summary>Displays the player switches on and off with a key: kept from one world to the next, but not saved.</summary>
public sealed class OverlaySwitches
{
    /// <summary>The debug overlays (F3); the crosshair, hotbar and pause menu are always drawn.</summary>
    public bool Debug { get; set; } = true;
    /// <summary>The map in the corner (M).</summary>
    public bool Minimap { get; set; } = true;
}
