using EdwinCraft.Core.Player;
using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>The nine block slots at the bottom of the screen; while walking with how many the player carries (flying is unlimited).</summary>
internal sealed class HotbarView(HudState hud, SlotPainter slots) : IUiElement
{
    /// <summary>Between two slots, and from the slots to the outer edge of the frame.</summary>
    public const float Gap = 2, Edge = 12;

    /// <summary>The bar with its frame. Hearts and tools are placed around it.</summary>
    public static Rect Area(Rect screen) => UiTheme.RectAt(UiTheme.Look.Places.Hotbar, screen,
        new EVec2(Inventory.HotbarSlots * (SlotPainter.Size + Gap) - Gap + 2 * Edge, SlotPainter.Size + 2 * Edge));

    public void Draw(Context ctx)
    {
        var area = Area(ctx.ContentRect);
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("hotbar")));
        painter.Add(UiSkin.Framed(area));
        foreach (var (key, id, label) in hud.Hotbar)
        {
            bool selected = key - 1 == hud.SelectedSlot;
            slots.Paint(ctx, painter, area.Min + new EVec2(Edge + (key - 1) * (SlotPainter.Size + Gap), Edge), id, hud.CountOnBar(key - 1), key, selected);
            if (selected) UiTheme.PaintText(painter, new EPos2(area.Center.X, area.Min.Y - 4 - SurvivalView.RowsHeight(hud)), Align2.CenterBottom, label, UiTheme.BodyFont, UiTheme.Text);
        }
    }
}
