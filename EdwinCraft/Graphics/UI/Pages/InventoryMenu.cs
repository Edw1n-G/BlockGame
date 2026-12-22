using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>
/// The walking player's inventory: the backpack above the bar. Stacks move by dragging, or by clicking the stack and then
/// its new slot; <see cref="SlotMover"/> holds the rules.
/// </summary>
internal sealed class InventoryMenu(HudState hud, SlotPainter slots, KeyBindings bindings, HotbarActions hotbar) : IUiElement
{
    private readonly SlotMover _mover = new();
    private readonly List<(Rect Rect, int Slot)> _drawn = new();
    private int _lastFrame = -1;

    public void Draw(Context ctx)
    {
        if (hud.Inventory is not { } inventory) return;
        // Nothing stays in the hand when the menu was closed in between.
        int frame = (int)ctx.CumulativeFrameNr;
        if (frame > _lastFrame + 1) _mover.Drop();
        _lastFrame = frame;
        _drawn.Clear();
        new Egui.Containers.Area("Inventory")
            .Anchor(Align2.CenterCenter, new EVec2(0, -20))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    MenuHeading.Draw(menu, T("inventory.title"), T("inventory.hint"), bindings, Actions.ToggleInventory);
                    Egui.Containers.ScrollArea.Vertical.MaxHeight(ctx.ContentRect.Height * 0.45f).Show(menu, list =>
                    {
                        for (int first = Inventory.HotbarSlots; first < inventory.Slots.Count; first += Inventory.RowSlots) Row(ctx, list, inventory, first);
                    });
                    menu.Separator();
                    menu.Label(T("inventory.bar"));
                    Row(ctx, menu, inventory, 0);
                }));
        DrawHeld(ctx, inventory);
    }

    private void Row(Context ctx, Ui parent, Inventory inventory, int first) => parent.Horizontal(row =>
    {
        // A move can take the last row away while it is being drawn.
        for (int slot = first; slot < first + Inventory.RowSlots && slot < inventory.Slots.Count; slot++)
        {
            var stack = inventory.Slots[slot];
            bool onBar = slot < Inventory.HotbarSlots;
            var response = slots.Draw(ctx, row, stack.Item, stack.IsEmpty ? null : stack.Count, Sense.ClickAndDrag,
                onBar ? slot + 1 : null, _mover.Held == slot || _mover.Held == null && onBar && slot == hud.SelectedSlot, faded: _mover.Held == slot);
            _drawn.Add((response.Rect, slot));
            if (!stack.IsEmpty && _mover.Held == null) response.OnHoverText(slots.NameOf(stack.Item));
            if (response.SecondaryClicked) { _mover.Drop(); inventory.SendAcross(slot); }
            else if (response.Clicked)
            {
                if (onBar && _mover.Held == null) hotbar.SelectSlot(slot);
                _mover.Click(inventory, slot);
            }
            else if (response.DragStarted) _mover.Take(inventory, slot);
            else if (response.DragStopped) _released = true;
        }
    });

    // The slot under a released drag may be drawn later than the one it came from, so it is looked up after all of them.
    private bool _released;

    private void DrawHeld(Context ctx, Inventory inventory)
    {
        var pointer = ctx.PointerLatestPos;
        if (_released)
        {
            _released = false;
            int target = pointer is { } at ? _drawn.FindIndex(slot => slot.Rect.Contains(at)) : -1;
            if (target >= 0) _mover.Put(inventory, _drawn[target].Slot);
            else _mover.Drop();
        }
        if (_mover.Held is not { } held || pointer is not { } position) return;
        var stack = inventory.Slots[held];
        slots.DrawItem(ctx, ctx.LayerPainter(new LayerId(Order.Tooltip, new Id("held-stack"))),
            position - new EVec2(SlotPainter.Size / 2, SlotPainter.Size / 2), stack.Item, stack.Count);
    }
}
