using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Name and health of the giant nearby; nothing without one.</summary>
/// <param name="shown">Its name, the share of its health that is left, and whether it is on its knees.</param>
internal sealed class GiantBar(Func<(string Name, float Share, bool Kneels)?> shown) : IUiElement
{
    private const float Width = 340, Height = 12, NameHeight = 28;

    public void Draw(Context ctx)
    {
        if (shown() is not var (name, share, kneels)) return;
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("giant")));
        var place = UiTheme.RectAt(UiTheme.Look.Places.Giant, ctx.ContentRect, new EVec2(Width, NameHeight + Height));
        UiTheme.PaintText(painter, new EPos2(place.Center.X, place.Min.Y + NameHeight / 2), Align2.CenterCenter,
            kneels ? $"{name} ({T("giant.kneels")})" : name, UiTheme.HeadingFont, UiTheme.Heading);
        var bar = Rect.FromMinSize(new EPos2(place.Min.X, place.Min.Y + NameHeight), new EVec2(Width, Height));
        painter.RectFilled(bar, CornerRadius.Same(0), UiTheme.Shade);
        painter.RectFilled(Rect.FromMinSize(bar.Min, new EVec2(Width * Math.Clamp(share, 0, 1), Height)), CornerRadius.Same(0), kneels ? UiTheme.Accent : UiTheme.Bad);
        painter.Rect(bar, CornerRadius.Same(0), Color32.Transparent, new Stroke(1, UiTheme.PanelBorder), StrokeKind.Outside);
    }
}
