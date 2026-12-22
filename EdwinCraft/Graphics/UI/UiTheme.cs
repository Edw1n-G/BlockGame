using Egui;

namespace EdwinCraft.Graphics.UI;

/// <summary>Colors and frames shared by the full-screen pages, so that new pages look like the existing ones.</summary>
internal static class UiTheme
{
    public static readonly Color32 PageFill = Color32.FromRgbaUnmultiplied(15, 18, 24, 245);
    public static readonly Color32 PanelFill = Color32.FromRgb(23, 28, 36);
    public static readonly Color32 PanelBorder = Color32.FromRgb(58, 68, 84);
    public static readonly Color32 Text = Color32.FromRgb(230, 234, 240);
    public static readonly Color32 WeakText = Color32.FromRgb(150, 160, 175);
    public static readonly Color32 Accent = Color32.FromRgb(255, 220, 80);
    public static readonly Color32 Good = Color32.FromRgb(105, 210, 145);
    public static readonly Color32 Bad = Color32.FromRgb(242, 115, 125);
    public static readonly Color32 Info = Color32.FromRgb(105, 175, 250);

    public static Egui.Containers.Frame Panel(float margin = 10) => new()
    {
        Fill = PanelFill, Stroke = new Stroke(1, PanelBorder), CornerRadius = CornerRadius.Same(6), InnerMargin = Margin.Same((sbyte)margin),
    };

    /// <summary>A button that stays pressed while it is the chosen one of a group.</summary>
    public static bool Choice(Ui ui, string text, bool chosen) => ui.Add(new Egui.Widgets.Button(text).Selected(chosen)).Clicked;

    public static void RemoveShadows(Context ctx) => ctx.StyleMut((ref Style style) =>
    {
        var visuals = style.Visuals;
        visuals.WindowShadow = Shadow.None;
        visuals.PopupShadow = Shadow.None;
        style.Visuals = visuals;
    });
}
