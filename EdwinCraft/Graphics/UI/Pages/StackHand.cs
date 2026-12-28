using EdwinCraft.Core.Player;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>
/// The grids and slots of an open menu and the stack that the mouse holds: draws them and turns clicks and drags into
/// moves (<see cref="ItemClicks"/> has the rules). Used between <see cref="Begin"/> and <see cref="End"/> each frame.
/// </summary>
internal sealed class StackHand(HudState hud, SlotPainter slots, ItemInfo info, HotbarActions hotbar)
{
    private const float Cell = SlotPainter.Cell;
    private const int PlaceWidth = 2, PlaceHeight = 3;
    private static readonly EVec2 PlaceSize = new(PlaceWidth * Cell, PlaceHeight * Cell);

    private readonly SearchField _search = new();
    // What the mouse can be over in this frame: a place and what is at a point of it.
    private readonly List<(Rect Rect, Func<EPos2, ItemSpot> At)> _drawn = [];
    private ulong _lastFrame;
    private Inventory _carried = new();
    private IChestMoves? _chest;
    private ItemClicks _clicks = new(new Inventory(), null);
    private bool _released, _across, _split;

    /// <summary>Whether an item tells about itself beside the mouse.</summary>
    public bool ShowTips { get; init; } = true;
    /// <summary>The item that was under the mouse last since the menu was opened; 0 for none.</summary>
    public ushort LookedAt { get; private set; }

    public void Begin(Context ctx, Inventory carried, IChestMoves? chest = null)
    {
        ulong frame = ctx.CumulativeFrameNr;
        if (frame > _lastFrame + 1) LookedAt = 0;
        _lastFrame = frame;
        if (carried != _carried || chest != _chest) _clicks = new ItemClicks(carried, chest);
        (_carried, _chest) = (carried, chest);
        (_across, _split) = (hotbar.ControlHeld(), hotbar.ShiftHeld());
        _drawn.Clear();
        // Everything beside the menu: there one lets go of things.
        new Egui.Containers.Area("beside-the-menu").Order(Order.Background).FixedPos(new EPos2(0, 0)).Show(ctx, ui =>
        {
            if (ui.AllocateExactSize(new EVec2(ctx.ContentRect.Width, ctx.ContentRect.Height), Sense.Click).Item2.Clicked && !_carried.Hand.IsEmpty) hotbar.ThrowHeld();
        });
    }

    /// <summary>The player's bar.</summary>
    public void Bar(Context ctx, Ui parent) => parent.Horizontal(row =>
    {
        for (int slot = 0; slot < Inventory.HotbarSlots; slot++)
        {
            var stack = _carried.Slots[slot];
            var response = slots.Draw(ctx, row, stack.Item, stack.IsEmpty ? null : stack.Count, Sense.ClickAndDrag, slot + 1,
                _carried.Hand.IsEmpty && slot == hud.SelectedSlot, IsFaded(stack.Item));
            if (response.Clicked && _carried.Hand.IsEmpty) hotbar.SelectSlot(slot);
            Single(row, response, new ItemSpot(false, stack.IsEmpty ? -1 : slot, slot), stack.Item);
        }
    });

    /// <summary>The places of the tools the player works with.</summary>
    public void Equipment(Context ctx, Ui parent) => parent.Horizontal(row =>
    {
        for (int i = 0; i < _carried.Places.Count; i++)
        {
            int slot = Inventory.FirstPlace + i;
            var stack = _carried.Slots[slot];
            var (rect, response) = row.AllocateExactSize(PlaceSize, Sense.ClickAndDrag);
            row.Painter.Rect(rect, CornerRadius.Same(0), UiTheme.PanelFill, new Stroke(1, response.Hovered ? UiTheme.WeakText : UiTheme.PanelBorder), StrokeKind.Inside);
            if (stack.IsEmpty) row.Painter.Text(rect.Center, Align2.CenterCenter, PlaceName(_carried.Places[i]), UiTheme.BodyFont, UiTheme.Faded(UiTheme.WeakText, 0.7f));
            else
            {
                var shape = _carried.ShapeOf(stack.Item);
                slots.DrawInCells(ctx, row.Painter, rect.Center - new EVec2(shape.Width, shape.Height) * Cell / 2, stack, IsFaded(stack.Item) ? 0.28f : 1);
            }
            Single(row, response, new ItemSpot(false, stack.IsEmpty ? -1 : slot, slot), stack.Item);
        }
    });

    // A mod's own kind of tool may have no text.
    private static string PlaceName(string kind) => All.ContainsKey($"inventory.place.{kind}") ? T($"inventory.place.{kind}") : kind;

    /// <summary>The player's backpack.</summary>
    public void Backpack(Context ctx, Ui parent) => Grid(ctx, parent, _carried, false);

    /// <summary>The contents of the open chest.</summary>
    public void Chest(Context ctx, Ui parent)
    {
        if (_chest != null) Grid(ctx, parent, _chest.Contents, true);
    }

    /// <summary>The heading of the backpack with a search, which fades every other item, and a button that sorts it.</summary>
    public void BackpackHeading(Ui row)
    {
        row.Label(T("inventory.backpack"));
        _search.Draw(row);
        if (row.Button(T("inventory.sort")).Clicked) _carried.Sort();
    }

    public void TakeEverything() => _clicks.TakeEverything();

    /// <summary>Stacks of an open furnace in rows of <paramref name="perRow"/>, whatever their size; -1 is an empty slot. The furnace sorts by itself what is put into any of them.</summary>
    /// <param name="overlay">Draws on top of a slot, given its place and its item.</param>
    public void FurnaceSlots(Context ctx, Ui parent, IEnumerable<int> which, int perRow, Action<Ui, Rect, ushort>? overlay = null)
    {
        if (_chest == null) return;
        foreach (int[] slotsOfRow in which.Chunk(perRow).ToArray())
            parent.Horizontal(row =>
            {
                foreach (int slot in slotsOfRow)
                {
                    var stack = slot < 0 ? default : _chest.Contents.Slots[slot];
                    var response = slots.Draw(ctx, row, stack.Item, stack.IsEmpty ? null : stack.Count, Sense.ClickAndDrag, faded: IsFaded(stack.Item));
                    if (!stack.IsEmpty) overlay?.Invoke(row, response.Rect, stack.Item);
                    Single(row, response, new ItemSpot(true, slot, null), stack.Item);
                }
            });
    }

    private bool IsFaded(ushort item) => !_search.IsEmpty && !info.Matches(item, _search.Text);

    // A slot that takes one item of any size.
    private void Single(Ui ui, Response response, ItemSpot spot, ushort item)
    {
        _drawn.Add((response.Rect, _ => spot));
        if (response.Hovered && !_carried.Hand.IsEmpty && !spot.InChest)
            PaintFit(ui.Painter, response.Rect, spot.Target is { } slot && _carried.Fits(_carried.Hand.Item, slot));
        Handle(response, _ => spot, item);
    }

    private void Grid(Context ctx, Ui parent, Inventory side, bool inChest)
    {
        var (rect, response) = parent.AllocateExactSize(new EVec2(Inventory.GridWidth * Cell, Inventory.GridHeight * Cell), Sense.ClickAndDrag);
        var painter = parent.Painter;
        var held = _carried.Hand;
        ItemSpot At(EPos2 point) => new(inChest, side.Covering(side.GridStart + CellAt(rect, point, 1, 1)), held.IsEmpty ? null
            : side.GridStart + CellAt(rect, point, side.ShapeOf(held.Item).Width, side.ShapeOf(held.Item).Height));
        _drawn.Add((rect, At));
        ItemSpot? under = response.Hovered && ctx.PointerLatestPos is { } pointer ? At(pointer) : null;

        for (int cell = 0; cell < Inventory.GridCells; cell++) UiSkin.PaintSlot(painter, RectOf(rect, cell, 1, 1), false);
        for (int cell = 0; cell < Inventory.GridCells; cell++)
        {
            int slot = side.GridStart + cell;
            if (side.Slots[slot] is not { IsEmpty: false } stack) continue;
            var shape = side.ShapeOf(stack.Item);
            var room = RectOf(rect, cell, shape.Width, shape.Height);
            bool hovered = held.IsEmpty && under?.Over == slot;
            painter.Rect(room.Shrink(1), CornerRadius.Same(0), UiTheme.Faded(UiTheme.Info, hovered ? 0.3f : 0.12f),
                new Stroke(1, UiTheme.Faded(hovered ? UiTheme.Text : UiTheme.WeakText, 0.5f)), StrokeKind.Inside);
            slots.DrawInCells(ctx, painter, room.Min, stack, IsFaded(stack.Item) ? 0.28f : 1);
        }
        if (!held.IsEmpty && under?.Target is { } target)
        {
            var shape = side.ShapeOf(held.Item);
            PaintFit(painter, RectOf(rect, target - side.GridStart, shape.Width, shape.Height), side.Under(held.Item, target).Count <= 1);
        }
        Handle(response, At, under is { Over: >= 0 } over ? side.Slots[over.Over].Item : (ushort)0);
    }

    private static void PaintFit(Painter painter, Rect rect, bool fits) =>
        painter.RectFilled(rect, CornerRadius.Same(0), UiTheme.Faded(fits ? UiTheme.Good : UiTheme.Bad, 0.35f));

    private static Rect RectOf(Rect grid, int cell, int width, int height) => Rect.FromMinSize(
        grid.Min + new EVec2(cell % Inventory.GridWidth * Cell, cell / Inventory.GridWidth * Cell), new EVec2(width * Cell, height * Cell));

    // The upper left cell of something of this size whose middle is at the point, moved into the grid when it sticks out.
    private static int CellAt(Rect grid, EPos2 point, int width, int height)
    {
        int x = (int)MathF.Round((point.X - grid.Min.X) / Cell - width / 2f), y = (int)MathF.Round((point.Y - grid.Min.Y) / Cell - height / 2f);
        return Math.Clamp(y, 0, Inventory.GridHeight - height) * Inventory.GridWidth + Math.Clamp(x, 0, Inventory.GridWidth - width);
    }

    private void Handle(Response response, Func<EPos2, ItemSpot> at, ushort item)
    {
        if (response.Hovered && item != 0) LookedAt = item;
        if (item != 0 && ShowTips && _carried.Hand.IsEmpty) response.OnHoverUiAtPointer(tip => info.Describe(tip, item));
        if (response.DragStoppedBy(PointerButton.Primary)) _released = true;
        if (response.InteractPointerPos is not { } pointer) return;
        if (response.SecondaryClicked) _clicks.RightClick(at(pointer));
        else if (response.Clicked) _clicks.Click(at(pointer), _across, _split);
        // The mouse has moved a little before it counts as a drag.
        else if (response.DragStartedBy(PointerButton.Primary) && _carried.Hand.IsEmpty)
            _clicks.Click(at(pointer - (response.TotalDragDelta ?? default)), split: _split);
    }

    /// <summary>Puts down what was dragged, and draws what is held at the mouse.</summary>
    public void End(Context ctx)
    {
        if (ctx.PointerLatestPos is not { } pointer) return;
        if (_released)
        {
            // Only now is everything drawn; what is under the mouse may come after where the drag began.
            _released = false;
            int target = _drawn.FindIndex(place => place.Rect.Contains(pointer));
            if (target >= 0 && !_carried.Hand.IsEmpty) _clicks.Click(_drawn[target].At(pointer));
        }
        if (_carried.Hand is not { IsEmpty: false } held) return;
        var shape = _carried.ShapeOf(held.Item);
        slots.DrawInCells(ctx, ctx.LayerPainter(new LayerId(Order.Tooltip, new Id("held-stack"))), pointer - new EVec2(shape.Width, shape.Height) * Cell / 2, held);
    }
}
