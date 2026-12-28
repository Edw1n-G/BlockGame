using EdwinCraft.Core.Blocks;
using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>The carried tools to the right of the hotbar; the one the player is working with is framed, and a bar shows how much is left of a worn one.</summary>
internal sealed class ToolsView(HudState hud, BlockRegistry registry, HotbarIcons icons) : IUiElement
{
    private const float Slot = HotbarIcons.Size + 8;
    /// <summary>From the bar to the first tool; three tools just fit into the first window.</summary>
    private const float Gap = 6;

    public void Draw(Context ctx)
    {
        if (hud.Tools.Count == 0) return;
        var bar = HotbarView.Area(ctx.ContentRect);
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("tools")));
        var at = new EPos2(bar.Max.X + Gap, bar.Min.Y + HotbarView.Edge);
        foreach (var tool in hud.Tools)
        {
            bool inUse = tool == hud.ToolInUse;
            UiSkin.PaintSlot(painter, Rect.FromMinSize(at, new EVec2(Slot, Slot)), inUse);
            if (icons.Get(ctx, registry, tool.Id) is { } icon)
                painter.Image(icon, Rect.FromMinSize(at + new EVec2(4, 4), new EVec2(HotbarIcons.Size, HotbarIcons.Size)),
                    Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);
            DrawWear(painter, at, hud.ToolWear?.Left(tool) ?? 1);
            at += new EVec2(Slot, 0);
        }
    }

    // A bar under a tool that is not new, from green to red.
    private static void DrawWear(Painter painter, EPos2 at, float left)
    {
        if (left >= 1) return;
        const float width = HotbarIcons.Size, height = 4;
        var corner = at + new EVec2(4, Slot - 7);
        var none = new Stroke(0, Color32.Transparent);
        painter.Rect(Rect.FromMinSize(corner, new EVec2(width, height)), CornerRadius.Same(0), Color32.FromBlackAlpha(220), none, StrokeKind.Inside);
        var colour = left > 0.5f ? UiTheme.Accent.LerpToGamma(UiTheme.Good, 2 * left - 1) : UiTheme.Bad.LerpToGamma(UiTheme.Accent, 2 * left);
        painter.Rect(Rect.FromMinSize(corner, new EVec2(MathF.Max(1, MathF.Round(width * left)), height)), CornerRadius.Same(0), colour, none, StrokeKind.Inside);
    }
}
