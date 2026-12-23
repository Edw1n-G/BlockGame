using EdwinCraft.Core.Blocks;
using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>The carried tools to the right of the hotbar; the one the player is working with is framed, and a bar shows how much is left of a worn one.</summary>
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
        var colour = Color32.FromRgb((byte)(255 * Math.Min(1, 2 - 2 * left)), (byte)(220 * Math.Min(1, 2 * left)), 60);
        painter.Rect(Rect.FromMinSize(corner, new EVec2(MathF.Max(1, MathF.Round(width * left)), height)), CornerRadius.Same(0), colour, none, StrokeKind.Inside);
    }
}
