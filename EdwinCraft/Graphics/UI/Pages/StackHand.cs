using EdwinCraft.Core.Player;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>
/// The slots of an open menu and the stack that the mouse holds: draws them and turns clicks and drags into moves
/// (<see cref="SlotMover"/> has the rules). Used between <see cref="Begin"/> and <see cref="End"/> each frame.
/// </summary>
internal sealed class StackHand(HudState hud, SlotPainter slots, ItemInfo info, HotbarActions hotbar)
{
    private readonly SlotMover _mover = new();
    private readonly SearchField _search = new();
    private readonly List<(Rect Rect, int Slot, bool InChest)> _drawn = new();
    private ulong _lastFrame;
    private Inventory? _chest;
    private bool _released, _shift;

    /// <summary>Whether an item tells about itself beside the mouse.</summary>
    public bool ShowTips { get; init; } = true;
    /// <summary>The item that was under the mouse last since the menu was opened; 0 for none.</summary>
    public ushort LookedAt { get; private set; }

    public void Begin(Context ctx, Inventory? chest = null)
    {
        // Nothing stays in the hand when the menu was closed in between.
        ulong frame = ctx.CumulativeFrameNr;
        if (frame > _lastFrame + 1 || chest != _chest)
        {
            _mover.Drop();
            LookedAt = 0;
        }
        _lastFrame = frame;
        _chest = chest;
        _shift = hotbar.ShiftHeld();
        _drawn.Clear();
    }

    /// <summary>The player's bar.</summary>
    public void Bar(Context ctx, Ui parent, Inventory carried, ChestMove? move = null) => CarriedRow(ctx, parent, carried, 0, move);

    /// <summary>The player's backpack, row by row.</summary>
    public void Backpack(Context ctx, Ui parent, Inventory carried, ChestMove? move = null)
    {
        for (int first = Inventory.HotbarSlots; first < carried.Slots.Count; first += Inventory.RowSlots) CarriedRow(ctx, parent, carried, first, move);
    }

    /// <summary>The heading of the backpack with a search, which fades every other item, and a button that sorts it.</summary>
    public void BackpackHeading(Ui row, Inventory carried)
    {
        row.Label(T("inventory.backpack"));
        _search.Draw(row);
        if (!row.Button(T("inventory.sort")).Clicked) return;
        _mover.Drop();
        carried.SortBackpack();
    }

    /// <summary>The slots of the open chest, at least three rows.</summary>
    public void Chest(Context ctx, Ui parent, Inventory contents, ChestMove move) =>
        ChestSlots(ctx, parent, contents, Enumerable.Range(0, Math.Max(3 * Inventory.RowSlots, contents.Slots.Count)), Inventory.RowSlots, move);

    /// <summary>Some slots of the open chest in rows of <paramref name="perRow"/>; one past its last stack is an empty one.</summary>
    /// <param name="overlay">Draws on top of a slot, given its place and its item.</param>
    public void ChestSlots(Context ctx, Ui parent, Inventory contents, IEnumerable<int> which, int perRow, ChestMove move, Action<Ui, Rect, ushort>? overlay = null)
    {
        foreach (int[] slotsOfRow in which.Chunk(perRow).ToArray())
            parent.Horizontal(row =>
            {
                foreach (int slot in slotsOfRow)
                {
                    ushort item = At(contents, slot).Item;
                    var response = Slot(ctx, row, contents, slot, true, false);
                    if (item != 0) overlay?.Invoke(row, response.Rect, item);
                    if (response.SecondaryClicked)
                    {
                        if (_mover.Held == null) _mover.Take(contents, slot, half: true, inChest: true);
                        else _mover.PutIntoChest(move, one: true);
                    }
                    else if (response.Clicked)
                    {
                        if (_mover.Held != null) _mover.PutIntoChest(move);
                        else if (!_shift) _mover.Take(contents, slot, inChest: true);
                        else if (At(contents, slot) is { IsEmpty: false } stack) move(stack.Item, -stack.Count);
                    }
                    else if (response.DragStartedBy(PointerButton.Primary)) _mover.Take(contents, slot, inChest: true);
                }
            });
    }

    private void CarriedRow(Context ctx, Ui parent, Inventory carried, int first, ChestMove? move) => parent.Horizontal(row =>
    {
        // A move can take the last row away while it is being drawn.
        for (int slot = first; slot < first + Inventory.RowSlots && slot < carried.Slots.Count; slot++)
        {
            bool onBar = slot < Inventory.HotbarSlots;
            var response = Slot(ctx, row, carried, slot, false, onBar);
            if (response.SecondaryClicked) _mover.RightClick(carried, slot, move);
            else if (response.Clicked)
            {
                if (_mover.Held == null && _shift) SendAway(carried, slot, move);
                else
                {
                    if (onBar && _mover.Held == null) hotbar.SelectSlot(slot);
                    _mover.Click(carried, slot, move);
                }
            }
            else if (response.DragStartedBy(PointerButton.Primary)) _mover.Take(carried, slot);
        }
    });

    private static void SendAway(Inventory carried, int slot, ChestMove? move)
    {
        if (move == null) carried.SendAcross(slot);
        else if (carried.Slots[slot] is { IsEmpty: false } stack) move(stack.Item, stack.Count, slot);
    }

    private static ItemStack At(Inventory inventory, int slot) => slot < inventory.Slots.Count ? inventory.Slots[slot] : default;

    private Response Slot(Context ctx, Ui row, Inventory inventory, int slot, bool inChest, bool onBar)
    {
        var stack = At(inventory, slot);
        var held = _mover.Held;
        bool source = held is { } hand && hand.Slot == slot && hand.InChest == inChest && hand.Item == stack.Item;
        // The held part is drawn at the mouse, so its slot shows the rest.
        int left = source ? Math.Max(0, stack.Count - held!.Value.Amount) : stack.Count;
        var response = slots.Draw(ctx, row, stack.Item, left > 0 ? left : null, Sense.ClickAndDrag, onBar ? slot + 1 : null,
            source || held == null && onBar && slot == hud.SelectedSlot, faded: source && left == 0 || !_search.IsEmpty && !info.Matches(stack.Item, _search.Text));
        _drawn.Add((response.Rect, slot, inChest));
        if (response.Hovered && stack.Item != 0) LookedAt = stack.Item;
        if (held == null && ShowTips) info.OnHover(response, stack.Item);
        if (response.DragStoppedBy(PointerButton.Primary)) _released = true;
        return response;
    }

    /// <summary>Puts down a stack whose drag ended, and draws the held one at the mouse.</summary>
    public void End(Context ctx, Inventory carried, ChestMove? move = null)
    {
        var pointer = ctx.PointerLatestPos;
        if (_released)
        {
            // Only now are all slots known; the one under the mouse may be drawn after the one the drag came from.
            _released = false;
            int target = pointer is { } at ? _drawn.FindIndex(slot => slot.Rect.Contains(at)) : -1;
            if (target < 0) _mover.Drop();
            else if (!_drawn[target].InChest) _mover.Put(carried, _drawn[target].Slot, move);
            else if (move != null) _mover.PutIntoChest(move);
        }
        if (_mover.Held is not { } held || pointer is not { } position) return;
        slots.DrawItem(ctx, ctx.LayerPainter(new LayerId(Order.Tooltip, new Id("held-stack"))),
            position - new EVec2(SlotPainter.Size / 2, SlotPainter.Size / 2), held.Item, held.Amount);
    }
}
