using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Common;
using EdwinCraft.Diagnostics;
using System.Numerics;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// What the in-game UI shows, filled by <see cref="EdwinCraft.States.Game"/> once per frame before the UI is drawn.
/// The UI reads only this (and calls back through <see cref="UIManager"/>'s actions), so it does not depend on the
/// game's internals and a client could fill it from server state later. Plain values, except the player's
/// health and inventory, which the UI only reads.
/// </summary>
public sealed class HudState
{
    // Frame timing (debug overlay).
    public float Fps { get; set; }
    public double FrameMilliseconds { get; set; }
    /// <summary>Longest gap between two frames in the last second: shows hitches that the average hides.</summary>
    public double WorstFrameMilliseconds { get; set; }
    /// <summary>Time of a frame the main thread worked, without waiting for the card, the screen or the frame cap.</summary>
    public double CpuMilliseconds { get; set; }
    /// <summary>Time the graphics card works on a frame; null when it is not measured.</summary>
    public GpuTimes? GpuTimes { get; set; }

    // Player.
    /// <summary>Whether a player exists (false in frame benchmarks before the first frame).</summary>
    public bool HasPlayer { get; set; }
    public Vector3 PlayerPosition { get; set; }
    public Vector3 PlayerFront { get; set; }
    public ChunkCoord PlayerChunk { get; set; }
    /// <summary>Walking is survival (health, inventory); flying is creative.</summary>
    public bool IsWalking { get; set; }
    public PlayerHealth? Health { get; set; }
    /// <summary>How long a <see cref="Notice"/> is shown.</summary>
    public const double NoticeSeconds = 3;
    /// <summary>A short message shown in the middle of the screen (after sleeping, a goal reached); null for none.</summary>
    public string? Notice { get; set; }
    /// <summary>Seconds since <see cref="Notice"/> was set.</summary>
    public double? SecondsSinceNotice { get; set; }
    /// <summary>The walking player's inventory; null while flying (unlimited blocks).</summary>
    public Inventory? Inventory { get; set; }
    /// <summary>How many lie in a slot of the walking player's bar; null for an empty slot and while flying.</summary>
    public int? CountOnBar(int slot) => Inventory?.Slots[slot] is { IsEmpty: false } stack ? stack.Count : null;

    /// <summary>The place the player wants to find; null for none.</summary>
    public Place? Target { get; set; }

    // Hotbar.
    public string SelectedBlockName { get; set; } = "";
    public ushort SelectedBlockId { get; set; }
    /// <summary>The selected hotbar slot, 0-based.</summary>
    public int SelectedSlot { get; set; }
    /// <summary>All nine slots; block ID 0 for an empty one.</summary>
    public IReadOnlyList<(int Key, ushort BlockId, string Label)> Hotbar { get; set; } = [];
    /// <summary>The best carried tool of each kind while walking.</summary>
    public IReadOnlyList<Tool> Tools { get; set; } = [];
    /// <summary>The one of <see cref="Tools"/> the player is working with right now; null for none.</summary>
    public Tool? ToolInUse { get; set; }
    /// <summary>How worn the tools are; null before a world is open.</summary>
    public ToolWear? ToolWear { get; set; }
    public IReadOnlyList<Recipe> Recipes { get; set; } = [];
    /// <summary>Workbenches and the like that stood near the player when the crafting menu was opened.</summary>
    public IReadOnlySet<ushort> Stations { get; set; } = new HashSet<ushort>();

    // Menus.
    /// <summary>Whether the pause menu is open: movement, block actions and time stop, the mouse is free.</summary>
    public bool Paused { get; set; }
    /// <summary>Whether the open pause screen is the crafting menu (E) instead of the pause menu.</summary>
    public bool CraftingOpen { get; set; }
    /// <summary>Whether the open pause screen is the inventory (I).</summary>
    public bool InventoryOpen { get; set; }
    /// <summary>The blocks a flying player can choose from.</summary>
    public IReadOnlyList<ushort> Choices { get; set; } = [];
    /// <summary>The chest shown instead of the pause menu; null for none.</summary>
    public Pages.ChestView? Chest { get; set; }
    /// <summary>The conversation shown instead of the pause menu; null for none.</summary>
    public Pages.ConversationView? Conversation { get; set; }

    /// <summary>Whether the game is paused by its own menu and not by another one.</summary>
    public bool PauseMenuOpen => Paused && !CraftingOpen && !InventoryOpen && Chest == null && Conversation == null && Chat is not { IsOpen: true };
    /// <summary>Whether the bar is on the screen: the inventory, the chest and the furnace show it themselves, the pause menu needs the room.</summary>
    public bool BarShown => !InventoryOpen && Chest == null && !PauseMenuOpen;

    /// <summary>The chat while playing on a server; null in single player.</summary>
    public Systems.Chat? Chat { get; set; }

    /// <summary>Names and list of the players on the server; null in single player.</summary>
    public Systems.OtherPlayers? OtherPlayers { get; set; }
    /// <summary>Whether the list of players is open (key held).</summary>
    public bool ShowPlayers { get; set; }

    // World.
    /// <summary>Time of day (see <see cref="EdwinCraft.Core.Common.DayCycle"/>).</summary>
    public float TimeOfDay { get; set; }
    /// <summary>Rain strength in [0, 1].</summary>
    public float RainIntensity { get; set; }
    /// <summary>Name and position of the block under the crosshair; null when nothing is aimed at.</summary>
    public string? AimedBlock { get; set; }

    // Node Editor link and terrain debugging.
    /// <summary>Terrain density at the camera's block (negative = solid); null while the debug UI is hidden.</summary>
    public float? DensityHere { get; set; }
    /// <summary>Generator density at the aimed block; null when nothing is aimed at.</summary>
    public float? DensityAimed { get; set; }
    /// <summary>Last Node Editor link event; null while the link is off.</summary>
    public string? NodeEditorStatus { get; set; }
    /// <summary>The last node tree applied from the Node Editor this session; null when none was applied.</summary>
    public string? LiveTree { get; set; }
    /// <summary>True while the terrain shows the world graph again after live trees.</summary>
    public bool ShowingWorldGraph { get; set; }
    /// <summary>The server connection line while playing on a server; null in single player.</summary>
    public string? ServerStatus { get; set; }
}
