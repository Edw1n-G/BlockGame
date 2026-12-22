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

    public static readonly Color32 Highlight = Color32.FromRgb(255, 220, 80);

    public string NameOf(ushort item) => item == 0 ? "" : registry.GetDisplayName(item);

    /// <summary>A dark square with the item's icon and, when given, its count in the lower right and its key in the upper left corner.</summary>
    public Response Draw(Context ctx, Ui row, ushort item, int? count, Sense sense, int? key = null, bool selected = false, bool faded = false)
    {
        var (rect, response) = row.AllocateExactSize(new EVec2(Size, Size), sense);
        var painter = row.Painter;
        var frame = selected ? Highlight : Color32.FromGray((byte)(response.Hovered && sense != Sense.Hover ? 200 : 90));
        painter.Rect(rect, CornerRadius.Same(2), Color32.FromBlackAlpha((byte)(selected ? 120 : 60)), new Stroke(selected ? 2 : 1, frame), StrokeKind.Inside);
        if (item != 0) DrawItem(ctx, painter, rect.Min, item, count, faded);
        if (key is { } number)
            painter.Text(new EPos2(rect.Min.X + 4, rect.Min.Y + 2), Align2.LeftTop, number.ToString(),
                new FontId(11, new FontFamily.Proportional()), selected ? Highlight : Color32.FromGray(200));
        return response;
    }

    /// <summary>The icon and the count alone, for a slot whose upper left corner is at <paramref name="corner"/>.</summary>
    public void DrawItem(Context ctx, Painter painter, EPos2 corner, ushort item, int? count, bool faded = false)
    {
        if (icons.Get(ctx, registry, item) is { } icon)
        {
            // Whole pixels keep the icon crisp.
            var min = new EPos2(MathF.Round(corner.X + 4), MathF.Round(corner.Y + 4));
            painter.Image(icon, Rect.FromMinSize(min, new EVec2(HotbarIcons.Size, HotbarIcons.Size)),
                Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), faded ? Color32.FromRgbaUnmultiplied(255, 255, 255, 70) : Color32.White);
        }
        if (count is not { } number) return;
        var end = corner + new EVec2(Size - 3, Size - 1);
        var font = new FontId(13, new FontFamily.Proportional());
        painter.Text(end + new EVec2(1, 1), Align2.RightBottom, number.ToString(), font, Color32.FromBlackAlpha(220));
        painter.Text(end, Align2.RightBottom, number.ToString(), font, Color32.White);
    }
}
