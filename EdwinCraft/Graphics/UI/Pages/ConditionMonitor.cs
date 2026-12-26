using EdwinCraft.Core.Player;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>How the player is, as a heartbeat that gets faster and redder the less health is left.</summary>
internal sealed class ConditionMonitor
{
    private const float Height = 74, Step = 2, Tail = 0.62f;

    internal enum Condition { Fine, Caution, Danger }

    /// <summary>What the monitor says about an amount of health.</summary>
    internal static Condition Of(float health) => (health / PlayerHealth.Max) switch
    {
        > 0.66f => Condition.Fine,
        > 0.33f => Condition.Caution,
        _ => Condition.Danger,
    };

    // Seconds between two beats.
    private static float Beat(Condition condition) => condition switch { Condition.Fine => 1.3f, Condition.Caution => 0.95f, _ => 0.6f };

    /// <summary>The height of the line, -1 to 1, at a part (0 to 1) of a heartbeat.</summary>
    internal static float Curve(float part) => part switch
    {
        < 0.10f => 0.16f * MathF.Sin(part / 0.10f * MathF.PI),
        < 0.18f => 0,
        < 0.21f => -0.18f * (part - 0.18f) / 0.03f,
        < 0.26f => -0.18f + 1.18f * (part - 0.21f) / 0.05f,
        < 0.32f => 1 - 1.55f * (part - 0.26f) / 0.06f,
        < 0.36f => -0.55f + 0.55f * (part - 0.32f) / 0.04f,
        < 0.48f => 0,
        < 0.64f => 0.24f * MathF.Sin((part - 0.48f) / 0.16f * MathF.PI),
        _ => 0,
    };

    public void Draw(Ui ui, PlayerHealth health, float width)
    {
        var condition = Of(health.Health);
        var color = condition switch { Condition.Fine => UiTheme.Good, Condition.Caution => UiTheme.Accent, _ => UiTheme.Bad };
        ui.Horizontal(row =>
        {
            row.ColoredLabel(UiTheme.WeakText, T("inventory.condition"));
            row.ColoredLabel(color, T(condition switch
            {
                Condition.Fine => "inventory.condition.fine",
                Condition.Caution => "inventory.condition.caution",
                _ => "inventory.condition.danger",
            }));
        });

        var (rect, _) = ui.AllocateExactSize(new EVec2(width, Height), Sense.Hover);
        var painter = ui.Painter;
        painter.Rect(rect, CornerRadius.Same(0), Color32.FromRgb(5, 7, 5), new Stroke(1, UiTheme.PanelBorder), StrokeKind.Inside);
        var screen = rect.Shrink(3);
        for (float x = screen.Min.X + 12; x < screen.Max.X; x += 14) Line(x, screen.Min.Y, 1, screen.Height, 0.10f);
        for (float y = screen.Min.Y + 10; y < screen.Max.Y; y += 14) Line(screen.Min.X, y, screen.Width, 1, 0.10f);

        // The light runs from left to right and leaves a tail that fades.
        const double seconds = 2.2;
        double now = Environment.TickCount64 / 1000.0;
        float head = (float)(now / seconds % 1), beat = Beat(condition);
        int columns = (int)(screen.Width / Step);
        float middle = screen.Min.Y + screen.Height * 0.62f, reach = screen.Height * 0.5f, before = middle;
        for (int i = 0; i < columns; i++)
        {
            float place = i / (float)columns, age = head - place;
            if (age < 0) age += 1;
            double then = now - age * seconds;
            float y = MathF.Round((middle - Curve((float)(then / beat % 1)) * reach) / Step) * Step;
            if (i == 0) before = y;
            float light = 1 - age / Tail;
            if (light > 0) Line(screen.Min.X + i * Step, MathF.Min(y, before), Step, MathF.Abs(y - before) + Step, light);
            before = y;
        }

        void Line(float x, float y, float w, float h, float light) =>
            painter.RectFilled(Rect.FromMinSize(new EPos2(MathF.Round(x), MathF.Round(y)), new EVec2(w, h)), CornerRadius.Same(0), UiTheme.Faded(color, light));
    }
}
