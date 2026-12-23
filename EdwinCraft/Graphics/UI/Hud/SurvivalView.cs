using EdwinCraft.Core.Player;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Hearts, food and air bubbles above the hotbar while walking, a red flash after damage, and short messages.</summary>
internal sealed class SurvivalView(HudState hud) : IUiElement
{
    // 7x6 pixel heart; '#' is filled. Drawn as small squares so it matches the blocky look at any UI scale.
    private static readonly string[] HeartPixels = [".##.##.", "#######", "#######", ".#####.", "..###..", "...#..."];
    private static readonly string[] BubblePixels = [".###.", "#..##", "#...#", "#...#", ".###."];
    private static readonly string[] AppleMeat = [".......", "..#.#..", ".#####.", ".#####.", ".#####.", "..#.#.."];
    private static readonly string[] AppleStem = ["...##..", "...#..."];
    private const float IconPixel = 2.5f;
    private const float DamageFlashSeconds = 0.4f;
    private const double DeathMessageSeconds = 3;
    private const double NoticeSeconds = 3;

    /// <summary>How much room the rows above the hotbar take now, so that other text can stay clear of them.</summary>
    public static float RowsHeight(HudState hud) => hud is { IsWalking: true, Health: { } health }
        ? 8 * IconPixel * (1 + (health.Hunger ? 1 : 0) + (health.Air < PlayerHealth.MaxAir ? 1 : 0)) : 0;

    public void Draw(Context ctx)
    {
        var health = hud.Health;
        if (health == null) return;
        var screen = ctx.ContentRect;
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("survival")));

        if (health.SinceDamage < DamageFlashSeconds)
        {
            byte alpha = (byte)(90 * (1 - health.SinceDamage / DamageFlashSeconds));
            painter.Rect(screen, CornerRadius.Same(0), Color32.FromRgbaUnmultiplied(200, 0, 0, alpha), new Stroke(0, Color32.Transparent), StrokeKind.Inside);
        }

        if (hud.SecondsSinceDeath is { } sinceDeath && sinceDeath < DeathMessageSeconds)
        {
            var center = new EPos2((screen.Min.X + screen.Max.X) / 2, (screen.Min.Y + screen.Max.Y) / 2 - 60);
            painter.Text(center + new EVec2(2, 2), Align2.CenterCenter, T("hud.died"), new FontId(32, new FontFamily.Proportional()), Color32.FromBlackAlpha(200));
            painter.Text(center, Align2.CenterCenter, T("hud.died"), new FontId(32, new FontFamily.Proportional()), Color32.FromRgb(230, 60, 50));
        }

        if (hud.Notice is { } notice && hud.SecondsSinceNotice is { } sinceNotice && sinceNotice < NoticeSeconds)
        {
            var center = new EPos2((screen.Min.X + screen.Max.X) / 2, (screen.Min.Y + screen.Max.Y) / 2 - 60);
            painter.Text(center + new EVec2(2, 2), Align2.CenterCenter, notice, new FontId(24, new FontFamily.Proportional()), Color32.FromBlackAlpha(200));
            painter.Text(center, Align2.CenterCenter, notice, new FontId(24, new FontFamily.Proportional()), Color32.FromRgb(235, 225, 170));
        }

        if (!hud.IsWalking) return;
        // Centered just above the hotbar.
        float heartWidth = 8 * IconPixel;
        var origin = new EPos2((screen.Min.X + screen.Max.X) / 2 - 5 * heartWidth, screen.Max.Y - 60 - 70);
        int halfHearts = (int)MathF.Ceiling(health.Health);
        for (int i = 0; i < 10; i++)
        {
            var at = origin + new EVec2(i * heartWidth, 0);
            DrawPixels(painter, at, HeartPixels, Color32.FromBlackAlpha(160), outline: true);
            int fill = Math.Clamp(halfHearts - i * 2, 0, 2);
            if (fill > 0) DrawPixels(painter, at, HeartPixels, Color32.FromRgb(220, 30, 40), maxColumn: fill == 2 ? 7 : 4);
        }
        float row = 0;
        if (health.Hunger)
        {
            row -= 8 * IconPixel;
            int halves = (int)MathF.Ceiling(health.Food);
            // Too hungry to heal: the apples turn brown.
            var color = health.Food > PlayerHealth.HungryBelow ? Color32.FromRgb(120, 190, 50) : Color32.FromRgb(170, 110, 40);
            for (int i = 0; i < 10; i++)
            {
                var at = origin + new EVec2(i * heartWidth, row);
                DrawPixels(painter, at, AppleMeat, Color32.FromBlackAlpha(160), outline: true);
                int fill = Math.Clamp(halves - i * 2, 0, 2);
                if (fill == 0) continue;
                DrawPixels(painter, at, AppleMeat, color, maxColumn: fill == 2 ? 7 : 4);
                DrawPixels(painter, at, AppleStem, Color32.FromRgb(110, 70, 35));
            }
        }
        if (health.Air < PlayerHealth.MaxAir)
        {
            int bubbles = (int)MathF.Ceiling(health.Air / PlayerHealth.MaxAir * 10);
            for (int i = 0; i < bubbles; i++)
                DrawPixels(painter, origin + new EVec2(i * heartWidth + IconPixel, row - 7 * IconPixel), BubblePixels, Color32.FromRgb(150, 200, 255));
        }
    }

    private static void DrawPixels(Painter painter, EPos2 at, string[] pattern, Color32 color, int maxColumn = int.MaxValue, bool outline = false)
    {
        float grow = outline ? IconPixel * 0.5f : 0;
        for (int y = 0; y < pattern.Length; y++)
        for (int x = 0; x < pattern[y].Length && x < maxColumn; x++)
        {
            if (pattern[y][x] != '#') continue;
            var min = at + new EVec2(x * IconPixel - grow, y * IconPixel - grow);
            painter.Rect(Rect.FromMinSize(min, new EVec2(IconPixel + 2 * grow, IconPixel + 2 * grow)), CornerRadius.Same(0), color,
                new Stroke(0, Color32.Transparent), StrokeKind.Inside);
        }
    }
}
