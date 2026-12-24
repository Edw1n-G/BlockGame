using EdwinCraft.Core.Blocks;
using Egui;

namespace EdwinCraft.Graphics.UI;

/// <summary>What clicks in the inventory menus do.</summary>
/// <param name="SelectSlot">Selects a slot, 0-based.</param>
/// <param name="ChooseBlock">Puts a block into the selected slot of a flying player.</param>
/// <param name="ShiftHeld">Whether a click sends a stack straight to the other side.</param>
public sealed record HotbarActions(Action<int> SelectSlot, Action<ushort> ChooseBlock, Func<bool> ShiftHeld);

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

    /// <param name="scale">A whole number, so that the pixels stay even.</param>
    public void DrawIcon(Context ctx, Painter painter, EPos2 corner, ushort item, int scale, float opacity = 1)
    {
        if (icons.Get(ctx, registry, item) is not { } icon) return;
        painter.Image(icon, Rect.FromMinSize(new EPos2(MathF.Round(corner.X), MathF.Round(corner.Y)), new EVec2(HotbarIcons.Size * scale, HotbarIcons.Size * scale)),
            Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), UiTheme.Faded(Color32.White, opacity));
    }
}
