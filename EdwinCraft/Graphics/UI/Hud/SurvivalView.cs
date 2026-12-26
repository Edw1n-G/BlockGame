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
    private const float IconPixel = 2f;
    private const float DamageFlashSeconds = 0.4f;

    /// <summary>From one row above the bar to the next.</summary>
    private const float RowHeight = 9 * IconPixel;

    /// <summary>How much room the rows above the hotbar take now, so that other text can stay clear of them.</summary>
    public static float RowsHeight(HudState hud) => hud is { IsWalking: true, Health: { } health } ? RowHeight * (health.Air < PlayerHealth.MaxAir ? 2 : 1) : 0;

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

        if (hud.Notice is { } notice && hud.SecondsSinceNotice is { } sinceNotice && sinceNotice < HudState.NoticeSeconds)
        {
            var center = new EPos2((screen.Min.X + screen.Max.X) / 2, (screen.Min.Y + screen.Max.Y) / 2 - 60);
            UiTheme.PaintText(painter, center, Align2.CenterCenter, notice, UiTheme.EntryFont, UiTheme.Text);
        }

        // These rows belong to the bar.
        if (!hud.IsWalking || !hud.BarShown) return;
        // Just above the hotbar: hearts on the left, food on the right and the air above it.
        float heartWidth = 8 * IconPixel;
        var bar = HotbarView.Area(screen);
        var origin = new EPos2(bar.Min.X + 4, bar.Min.Y - RowHeight);
        var right = new EPos2(bar.Max.X - 4 - 10 * heartWidth, origin.Y);
        int halfHearts = (int)MathF.Ceiling(health.Health);
        for (int i = 0; i < 10; i++)
        {
            var at = origin + new EVec2(i * heartWidth, 0);
            DrawPixels(painter, at, HeartPixels, Color32.FromBlackAlpha(160), outline: true);
            int fill = Math.Clamp(halfHearts - i * 2, 0, 2);
            if (fill > 0) DrawPixels(painter, at, HeartPixels, UiTheme.Title, maxColumn: fill == 2 ? 7 : 4);
        }
        if (health.Hunger)
        {
            int halves = (int)MathF.Ceiling(health.Food);
            // Too hungry to heal: the apples turn brown.
            var color = health.Food > PlayerHealth.HungryBelow ? UiTheme.Good : UiTheme.Accent.LerpToGamma(Color32.Black, 0.35f);
            for (int i = 0; i < 10; i++)
            {
                var at = right + new EVec2(i * heartWidth, 0);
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
                DrawPixels(painter, right + new EVec2(i * heartWidth + IconPixel, -RowHeight), BubblePixels, UiTheme.Info);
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
