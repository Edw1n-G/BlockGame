using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;
using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>A compass strip at the top of the screen with the way to the chosen place; nothing without one.</summary>
internal sealed class CompassView(HudState hud) : IUiElement
{
    /// <summary>How far the strip reaches to each side, in degrees and in points.</summary>
    private const float Reach = 90, Half = 150;
    private const float Height = 24, Top = 10, DegreesPerMark = 15;
    /// <summary>A height difference below this is not worth a word.</summary>
    private const float SameHeight = 3;

    public void Draw(Context ctx)
    {
        if (hud.Target is not { } target || hud.Paused) return;
        var screen = ctx.ContentRect;
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("compass")));
        float middle = MathF.Round((screen.Min.X + screen.Max.X) / 2), top = screen.Min.Y + Top;
        painter.Rect(Rect.FromMinSize(new EPos2(middle - Half, top), new EVec2(2 * Half, Height)), CornerRadius.Same(3),
            Color32.FromBlackAlpha(150), new Stroke(0, Color32.Transparent), StrokeKind.Inside);

        float looking = Directions.Of(hud.PlayerFront.X, hud.PlayerFront.Z);
        for (int mark = 0; mark * DegreesPerMark < 360; mark++)
        {
            float degrees = mark * DegreesPerMark, turn = Directions.Turn(looking, degrees);
            if (MathF.Abs(turn) > Reach - 4) continue;
            float x = middle + turn / Reach * Half;
            if (degrees % 45 == 0)
                Text(painter, new EPos2(x, top + Height / 2), PlaceTexts.Point(Directions.Point(degrees)), degrees % 90 == 0 ? 15 : 11, UiTheme.Text);
            else Bar(painter, x, top + 9, top + Height - 9, 1, UiTheme.WeakText);
        }

        var way = PlaceTexts.WayTo(target, hud.PlayerPosition - new Vector3(0, PlayerBody.EyeHeight, 0));
        DrawTarget(painter, middle, top, Directions.Turn(looking, Directions.Of(way.X, way.Z)));
        string height = MathF.Abs(way.Y) < SameHeight ? "" : $" {(way.Y > 0 ? "+" : "−")}{MathF.Abs(way.Y):N0}";
        Text(painter, new EPos2(middle, top + Height + 12),
            $"{PlaceTexts.NameOf(target)}: {PlaceTexts.Distance(new Vector2(way.X, way.Z).Length())}{height}", 14, UiTheme.Accent);
    }

    // A bar on the strip, or an arrow at its end when the place is beside or behind the player.
    private static void DrawTarget(Painter painter, float middle, float top, float turn)
    {
        if (MathF.Abs(turn) <= Reach)
        {
            float x = middle + turn / Reach * (Half - 2);
            Bar(painter, x, top + 1, top + Height - 1, 3, UiTheme.Accent);
            return;
        }
        int side = MathF.Sign(turn);
        painter.Arrow(new EPos2(middle + side * (Half + 4), top + Height / 2), new EVec2(side * 16, 0), new Stroke(3, UiTheme.Accent));
    }

    private static void Bar(Painter painter, float x, float top, float bottom, float width, Color32 color) =>
        painter.RectFilled(Rect.FromMinSize(new EPos2(x - width / 2, top), new EVec2(width, bottom - top)), CornerRadius.Same(0), color);

    private static void Text(Painter painter, EPos2 at, string text, float size, Color32 color)
    {
        var font = new FontId(size, new FontFamily.Proportional());
        painter.Text(at + new EVec2(1, 1), Align2.CenterCenter, text, font, Color32.FromBlackAlpha(220));
        painter.Text(at, Align2.CenterCenter, text, font, color);
    }
}
