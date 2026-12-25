using EdwinCraft.Core.Engine;
using EdwinCraft.Graphics.UI.Hud;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;
using EdwinCraft.Core.Terrain.Selection;
using Egui;

namespace EdwinCraft.Graphics.UI;

/// <summary>
/// Puts the in-game UI together: an open page alone, otherwise menu, HUD and debug overlays. Every part is its own
/// <see cref="IUiElement"/> or <see cref="IUiPage"/>; this class only decides what is shown.
/// </summary>
public sealed class UIManager
{
    private readonly HudState _hud;
    private readonly PageStack _pages;
    private readonly EngineContext _engine;
    private readonly Minimap _minimap = new();
    private readonly IUiElement _crosshair = new Crosshair();
    private readonly IUiElement _pauseMenu;
    private readonly IUiElement _craftingMenu;
    private readonly IUiElement _chestMenu;
    private readonly FurnaceMenu _furnaceMenu;
    private readonly IUiElement _inventoryMenu;
    private readonly IUiElement _blockCatalog;
    private readonly IUiElement[] _bar;
    private readonly IUiElement _conversationMenu;
    private readonly IUiElement[] _always;
    private readonly IReadOnlyList<IUiElement> _fromFeatures;
    private readonly IUiElement[] _debug;

    public static event Action? OnRenderDistanceChanged;

    public static void NotifyRenderDistanceChanged() => OnRenderDistanceChanged?.Invoke();

    /// <summary>Whether the debug overlays are drawn; the crosshair, hotbar and pause menu always are.</summary>
    public static bool ShowDebugUi { get; set; } = true;

    /// <param name="hotbar">What clicks on the hotbar of an open menu do.</param>
    /// <param name="setTimeOfDay">Sets the time of day (the debug slider).</param>
    /// <param name="fromFeatures">Parts of the display that features added, mostly those of mods.</param>
    public UIManager(EngineContext engine, ChunkRequestor requestor, HudState hud, KeyBindings bindings, PageStack pages,
        PauseMenu pauseMenu, HotbarActions hotbar, Action<float>? setTimeOfDay = null, IReadOnlyList<IUiElement>? fromFeatures = null)
    {
        _engine = engine;
        _hud = hud;
        _fromFeatures = fromFeatures ?? [];
        _pages = pages;
        _pauseMenu = pauseMenu;
        var settings = engine.Settings;
        var icons = new HotbarIcons();
        var info = new ItemInfo(engine.BlockRegistry, hud);
        _craftingMenu = new CraftingMenu(hud, engine.BlockRegistry, icons, info, bindings);
        var slots = new SlotPainter(engine.BlockRegistry, icons);
        _furnaceMenu = new FurnaceMenu(hud, engine.BlockRegistry, slots, info, bindings, hotbar);
        _chestMenu = new ChestMenu(hud, slots, info, bindings, hotbar);
        _conversationMenu = new ConversationMenu(hud, engine.BlockRegistry, icons, bindings);
        _inventoryMenu = new InventoryMenu(hud, slots, info, bindings, hotbar);
        _blockCatalog = new BlockCatalog(hud, slots, info, bindings, hotbar);
        _bar = [new HotbarView(hud, slots), new ToolsView(hud, engine.BlockRegistry, icons)];
        _always = [new OtherPlayersView(hud), new SurvivalView(hud), new CompassView(hud), new ChatView(hud)];
        _debug =
        [
            new ThroughputView(engine.ChunkProvider),
            new DebugToolsWindow(hud, settings, requestor, setTimeOfDay),
            new PlayerInformationView(hud, settings, bindings),
        ];
    }

    /// <summary>Draws the overlay inside the integration's active Egui frame. Not used in frame benchmarks.</summary>
    public void Draw(Context ctx)
    {
        bool page = _pages.Draw(ctx);
        if (_hud.Paused && _hud.Chat is not { IsOpen: true } && _engine.Settings.FilmGrain) UiSkin.PaintGrain(ctx);
        if (page) return;

        if (_hud.Chest?.Furnace != null) _furnaceMenu.Draw(ctx);
        else if (_hud.Chest != null) _chestMenu.Draw(ctx);
        else if (_hud.Conversation != null) _conversationMenu.Draw(ctx);
        else if (_hud.CraftingOpen) _craftingMenu.Draw(ctx);
        else if (_hud.InventoryOpen) (_hud.IsWalking ? _inventoryMenu : _blockCatalog).Draw(ctx);
        else if (_hud.PauseMenuOpen) _pauseMenu.Draw(ctx);

        if (!_hud.Paused) _crosshair.Draw(ctx);
        foreach (var element in _always) element.Draw(ctx);
        foreach (var element in _fromFeatures) element.Draw(ctx);
        if (_hud.BarShown)
            foreach (var element in _bar) element.Draw(ctx);
        if (_hud.HasPlayer)
            _minimap.Draw(ctx, _engine.World, _engine.BlockRegistry, _hud.PlayerPosition, _hud.PlayerFront);

        // F3 hides the debug overlays (throughput, tools, player information).
        if (!ShowDebugUi) return;
        foreach (var element in _debug) element.Draw(ctx);
    }
}
