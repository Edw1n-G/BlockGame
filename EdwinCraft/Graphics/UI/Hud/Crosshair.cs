using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Four short strokes around the middle of the screen, which stays free.</summary>
internal sealed class Crosshair : IUiElement
{
    private const float Free = 3, Length = 5, Width = 2;

    public void Draw(Context ctx)
    {
        var screen = ctx.ContentRect;
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("crosshair")));
        var middle = new EPos2(MathF.Round(screen.Center.X), MathF.Round(screen.Center.Y));
        foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
        {
            var stroke = Rect.FromCenterSize(middle + new EVec2(x * (Free + Length / 2), y * (Free + Length / 2)),
                x != 0 ? new EVec2(Length, Width) : new EVec2(Width, Length));
            painter.RectFilled(stroke.Expand(1), CornerRadius.Same(0), Color32.FromBlackAlpha(130));
            painter.RectFilled(stroke, CornerRadius.Same(0), UiTheme.Text);
        }
    }
}
