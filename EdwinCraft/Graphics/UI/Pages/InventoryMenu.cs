using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The walking player's inventory: the backpack above the bar.</summary>
internal sealed class InventoryMenu(HudState hud, SlotPainter slots, ItemInfo info, KeyBindings bindings, HotbarActions hotbar) : IUiElement
{
    private readonly StackHand _hand = new(hud, slots, info, hotbar);

    public void Draw(Context ctx)
    {
        if (hud.Inventory is not { } inventory) return;
        _hand.Begin(ctx);
        new Egui.Containers.Area("Inventory")
            .Anchor(Align2.CenterCenter, new EVec2(0, -20))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    MenuHeading.Draw(menu, T("inventory.title"), T("inventory.hint"), bindings, Actions.ToggleInventory);
                    menu.Horizontal(row => _hand.BackpackHeading(row, inventory));
                    Egui.Containers.ScrollArea.Vertical.MaxHeight(ctx.ContentRect.Height * 0.45f).Show(menu, list => _hand.Backpack(ctx, list, inventory));
                    menu.Separator();
                    menu.Label(T("inventory.bar"));
                    _hand.Bar(ctx, menu, inventory);
                }));
        _hand.End(ctx, inventory);
    }
}
