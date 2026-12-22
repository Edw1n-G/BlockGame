using EdwinCraft.Core.Blocks;
using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>The carried tools to the right of the hotbar; the one the player is working with is framed.</summary>
internal sealed class ToolsView(HudState hud, BlockRegistry registry, HotbarIcons icons) : IUiElement
{
    private const float Slot = HotbarIcons.Size + 8;
    /// <summary>Where the row starts, from the middle and the bottom of the screen: right beside the full hotbar; three tools just fit into the first window.</summary>
    private const float FromMiddle = 254, FromBottom = 60 + 4 + Slot;

    public void Draw(Context ctx)
    {
        if (hud.Tools.Count == 0) return;
        var screen = ctx.ContentRect;
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("tools")));
        var at = new EPos2(MathF.Round((screen.Min.X + screen.Max.X) / 2 + FromMiddle), MathF.Round(screen.Max.Y - FromBottom));
        foreach (var tool in hud.Tools)
        {
            bool inUse = tool == hud.ToolInUse;
            painter.Rect(Rect.FromMinSize(at, new EVec2(Slot, Slot)), CornerRadius.Same(2), Color32.FromBlackAlpha(170),
                new Stroke(inUse ? 2 : 0, inUse ? Color32.FromRgb(255, 220, 80) : Color32.Transparent), StrokeKind.Inside);
            if (icons.Get(ctx, registry, tool.Id) is { } icon)
                painter.Image(icon, Rect.FromMinSize(at + new EVec2(4, 4), new EVec2(HotbarIcons.Size, HotbarIcons.Size)),
                    Rect.FromTwoPos(new EPos2(0, 0), new EPos2(1, 1)), Color32.White);
            at += new EVec2(Slot, 0);
        }
    }
}
