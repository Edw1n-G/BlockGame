using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>The walking player's inventory: the worn tools, the backpack and the bar, and beside them how the player is and a closer look at an item.</summary>
internal sealed class InventoryMenu(HudState hud, SlotPainter slots, ItemInfo info, KeyBindings bindings, HotbarActions hotbar) : IUiElement
{
    private const float SideWidth = 174;
    private const int IconScale = 3;
    // About as high as what is left of it, so that nothing moves when another item is looked at.
    private const float ItemHeight = 260;

    // The side tells about the item under the mouse, so nothing has to pop up over the slots.
    private readonly StackHand _hand = new(hud, slots, info, hotbar) { ShowTips = false };
    private readonly ConditionMonitor _condition = new();

    public void Draw(Context ctx)
    {
        if (hud.Inventory is not { } inventory) return;
        _hand.Begin(ctx, inventory);
        new Egui.Containers.Area("Inventory")
            .At(UiTheme.Look.Places.Menus)
            .Show(ctx, ui => UiSkin.Window().Show(ui, menu =>
            {
                menu.Heading(T("inventory.title"));
                menu.Separator();
                menu.HorizontalTop(columns =>
                {
                    columns.Vertical(left =>
                    {
                        _hand.Equipment(ctx, left);
                        left.AddSpace(4);
                        left.Horizontal(_hand.BackpackHeading);
                        _hand.Backpack(ctx, left);
                        left.AddSpace(4);
                        _hand.Bar(ctx, left);
                        left.AddSpace(4);
                        MenuHeading.DrawHint(left, T("inventory.hint"), bindings, Actions.ToggleInventory);
                    });
                    columns.AddSpace(6);
                    columns.Vertical(side =>
                    {
                        side.SetWidth(SideWidth);
                        if (hud.Health is { } health) _condition.Draw(side, health, SideWidth);
                        side.AddSpace(6);
                        DrawItem(ctx, side, _hand.LookedAt is var item and not 0 ? item : inventory.Slots[hud.SelectedSlot].Item);
                    });
                });
            }));
        _hand.End(ctx);
    }

    private void DrawItem(Context ctx, Ui side, ushort item) => UiTheme.Panel(8).Show(side, panel =>
    {
        float width = SideWidth - 18, size = HotbarIcons.Size * IconScale;
        panel.SetWidth(width);
        panel.SetMinHeight(ItemHeight);
        if (item == 0)
        {
            panel.ColoredLabel(UiTheme.WeakText, T("inventory.look"));
            return;
        }
        var (rect, _) = panel.AllocateExactSize(new EVec2(width, size), Sense.Hover);
        slots.DrawIcon(ctx, panel.Painter, new EPos2(rect.Center.X - size / 2, rect.Min.Y), item, IconScale);
        info.Describe(panel, item);
    });
}
