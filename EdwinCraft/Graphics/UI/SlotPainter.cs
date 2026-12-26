using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using Egui;

namespace EdwinCraft.Graphics.UI;

/// <summary>What clicks in the inventory menus do.</summary>
/// <param name="SelectSlot">Selects a slot, 0-based.</param>
/// <param name="ChooseBlock">Puts a block into the selected slot of a flying player.</param>
/// <param name="ShiftHeld">Whether a click takes only half of a stack.</param>
/// <param name="ControlHeld">Whether a click sends a stack straight to the other side.</param>
/// <param name="ThrowHeld">Throws what the mouse holds onto the ground.</param>
public sealed record HotbarActions(Action<int> SelectSlot, Action<ushort> ChooseBlock, Func<bool> ShiftHeld, Func<bool> ControlHeld, Action ThrowHeld);

/// <summary>Draws item slots the same way on the hotbar, in the inventory and in the block catalog.</summary>
internal sealed class SlotPainter(BlockRegistry registry, HotbarIcons icons)
{
    public const float Size = HotbarIcons.Size + 8;

    /// <summary>A slot in a row of a menu, with the item's icon and, when given, its count and its key.</summary>
    public Response Draw(Context ctx, Ui row, ushort item, int? count, Sense sense, int? key = null, bool selected = false, bool faded = false)
    {
        var (rect, response) = row.AllocateExactSize(new EVec2(Size, Size), sense);
        Paint(ctx, row.Painter, rect.Min, item, count, key, selected, faded, response.Hovered && sense != Sense.Hover);
        return response;
    }

    /// <summary>The same without a menu: the count is in the lower right, the key in the upper left corner.</summary>
    public void Paint(Context ctx, Painter painter, EPos2 corner, ushort item, int? count, int? key = null, bool selected = false, bool faded = false, bool hovered = false)
    {
        // Whole pixels keep the pictures crisp.
        var rect = Rect.FromMinSize(new EPos2(MathF.Round(corner.X), MathF.Round(corner.Y)), new EVec2(Size, Size));
        UiSkin.PaintSlot(painter, rect, selected, hovered);
        if (item != 0) DrawItem(ctx, painter, rect.Min, item, count, faded);
        if (key is { } number) UiTheme.PaintText(painter, rect.Min + new EVec2(5, 1), Align2.LeftTop, number.ToString(), UiTheme.BodyFont, selected ? UiTheme.Text : UiTheme.WeakText);
    }

    /// <summary>The icon and the count alone, for a slot whose upper left corner is at <paramref name="corner"/>.</summary>
    public void DrawItem(Context ctx, Painter painter, EPos2 corner, ushort item, int? count, bool faded = false)
    {
        DrawIcon(ctx, painter, corner + new EVec2(4, 4), item, 1, faded ? 0.28f : 1);
        if (count is { } number) UiTheme.PaintText(painter, corner + new EVec2(Size - 4, Size - 1), Align2.RightBottom, number.ToString(), UiTheme.BodyFont, UiTheme.Text);
    }

    /// <summary>The edge of a cell of a grid, and of the picture of an item that takes one.</summary>
    public const float Cell = 36;
    private const int CellIcon = 32;

    /// <summary>An item over the cells it takes in a grid, with its count unless it never has company.</summary>
    public void DrawInCells(Context ctx, Painter painter, EPos2 corner, ItemStack stack, float opacity = 1)
    {
        var shape = registry.ItemShapeOf(stack.Item);
        var size = new EVec2(shape.Width * CellIcon, shape.Height * CellIcon);
        var room = new EVec2(shape.Width * Cell, shape.Height * Cell);
        if (icons.Get(ctx, registry, stack.Item, (int)size.X, (int)size.Y) is { } icon)
        {
            var at = corner + (room - size) / 2;
            painter.Image(icon, Rect.FromMinSize(new EPos2(MathF.Round(at.X), MathF.Round(at.Y)), size), Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), UiTheme.Faded(Color32.White, opacity));
        }
        if (shape.Stack > 1) UiTheme.PaintText(painter, corner + room - new EVec2(3, 0), Align2.RightBottom, stack.Count.ToString(), UiTheme.BodyFont, UiTheme.Text, opacity);
    }

    /// <param name="scale">A whole number, so that the pixels stay even.</param>
    public void DrawIcon(Context ctx, Painter painter, EPos2 corner, ushort item, int scale, float opacity = 1)
    {
        if (icons.Get(ctx, registry, item) is not { } icon) return;
        painter.Image(icon, Rect.FromMinSize(new EPos2(MathF.Round(corner.X), MathF.Round(corner.Y)), new EVec2(HotbarIcons.Size * scale, HotbarIcons.Size * scale)),
            Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), UiTheme.Faded(Color32.White, opacity));
    }
}
