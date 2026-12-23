using EdwinCraft.Core.Blocks;
using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>The nine block slots at the bottom of the screen.</summary>
internal sealed class HotbarView(HudState hud, BlockRegistry registry, HotbarIcons icons) : IUiElement
{
    public void Draw(Context ctx)
    {
        var slots = hud.Hotbar;
        ushort selected = hud.SelectedBlockId;
        new Egui.Containers.Area("Hotbar")
            .Anchor(Align2.CenterBottom, new EVec2(0, -60))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(170), InnerMargin = Margin.Same(4) }
                .Show(ui, content => content.Horizontal(row =>
                {
                    foreach (var (key, id, label) in slots)
                        DrawSlot(ctx, row, key, id, label, id == selected);
                })));
    }

    /// <summary>One hotbar slot: a dark square with the block's isometric icon, its key in the corner and a yellow frame when selected.</summary>
    private void DrawSlot(Context ctx, Ui row, int key, ushort blockId, string label, bool isSelected)
    {
        const float slot = HotbarIcons.Size + 8;
        var (rect, _) = row.AllocateExactSize(new EVec2(slot, slot), Sense.Hover);
        var painter = row.Painter;
        int? carried = hud.CarriedCount(blockId);
        painter.Rect(rect, CornerRadius.Same(2), Color32.FromBlackAlpha((byte)(isSelected ? 120 : 60)),
            new Stroke(isSelected ? 2 : 1, isSelected ? Color32.FromRgb(255, 220, 80) : Color32.FromGray(90)), StrokeKind.Inside);
        if (icons.Get(ctx, registry, blockId) is { } icon)
        {
            var min = new EPos2(MathF.Round(rect.Min.X + 4), MathF.Round(rect.Min.Y + 4));
            painter.Image(icon, Rect.FromMinSize(min, new EVec2(HotbarIcons.Size, HotbarIcons.Size)),
                Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), carried == 0 ? Color32.FromRgbaUnmultiplied(255, 255, 255, 70) : Color32.White);
        }
        // While walking, each slot shows how many of the block the player carries (flying is unlimited).
        if (carried is { } count)
        {
            var corner = new EPos2(rect.Max.X - 3, rect.Max.Y - 1);
            var font = new FontId(13, new FontFamily.Proportional());
            painter.Text(corner + new EVec2(1, 1), Align2.RightBottom, count.ToString(), font, Color32.FromBlackAlpha(220));
            painter.Text(corner, Align2.RightBottom, count.ToString(), font, count == 0 ? Color32.FromGray(120) : Color32.White);
        }
        painter.Text(new EPos2(rect.Min.X + 4, rect.Min.Y + 2), Align2.LeftTop, key.ToString(),
            new FontId(11, new FontFamily.Proportional()), isSelected ? Color32.FromRgb(255, 220, 80) : Color32.FromGray(200));
        // The selected block's name floats above its slot and the hearts (painted, so it never wraps or resizes the bar).
        if (isSelected)
            painter.Text(new EPos2((rect.Min.X + rect.Max.X) / 2, rect.Min.Y - 10 - SurvivalView.RowsHeight(hud)), Align2.CenterBottom, label,
                new FontId(14, new FontFamily.Proportional()), Color32.FromRgb(255, 220, 80));
    }
}
