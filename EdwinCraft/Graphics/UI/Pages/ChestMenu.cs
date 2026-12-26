using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>An open chest as the menu shows it.</summary>
/// <param name="Furnace">Set when it is a furnace.</param>
public sealed record ChestView(Inventory Contents, IChestMoves Moves, FurnaceView? Furnace = null);

/// <summary>An open chest above the player's backpack and bar; things move between them like inside the inventory.</summary>
internal sealed class ChestMenu(HudState hud, SlotPainter slots, ItemInfo info, KeyBindings bindings, HotbarActions hotbar) : IUiElement
{
    private readonly StackHand _hand = new(hud, slots, info, hotbar);

    public void Draw(Context ctx)
    {
        if (hud.Chest is not { } chest || hud.Inventory is not { } inventory) return;
        _hand.Begin(ctx, inventory, chest.Moves);
        new Egui.Containers.Area("Chest")
            .At(UiTheme.Look.Places.Menus)
            .Show(ctx, ui => UiSkin.Window(14)
                .Show(ui, menu =>
                {
                    MenuHeading.Draw(menu, T("chest.title"), T("inventory.hint"), bindings, Actions.ToggleInventory);
                    _hand.Chest(ctx, menu);
                    menu.Horizontal(row =>
                    {
                        if (row.Button(T("chest.take_everything")).Clicked) _hand.TakeEverything();
                        _hand.BackpackHeading(row);
                    });
                    _hand.Backpack(ctx, menu);
                    _hand.Bar(ctx, menu);
                }));
        _hand.End(ctx);
    }
}
