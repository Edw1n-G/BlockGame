using Egui;

namespace EdwinCraft.Graphics.UI;

/// <summary>One line of the start or the pause menu: large text without a box, marked in blood red under the mouse.</summary>
internal static class MenuEntry
{
    private const float Padding = 5, Indent = 22, Marker = 5;

    /// <param name="note">Small text to the right of it.</param>
    /// <returns>Whether it was clicked.</returns>
    public static bool Draw(Ui ui, string text, float width, string? note = null)
    {
        var font = UiTheme.EntryFont;
        var (rect, response) = ui.AllocateExactSize(new EVec2(width, font.Size + 2 * Padding), Sense.Click);
        var painter = ui.Painter;
        bool marked = response.Hovered;
        float middle = MathF.Round((rect.Min.Y + rect.Max.Y) / 2);
        if (marked)
        {
            UiSkin.PaintHighlight(painter, rect);
            // An arrow head of whole steps.
            for (int i = 0; i < Marker; i++)
                painter.RectFilled(Rect.FromTwoPos(new EPos2(rect.Min.X + 7 + 2 * i, middle - 2 * (Marker - i)), new EPos2(rect.Min.X + 9 + 2 * i, middle + 2 * (Marker - i))),
                    CornerRadius.Same(0), UiTheme.Text);
        }
        var at = new EPos2(rect.Min.X + Indent, middle);
        var galley = painter.LayoutNoWrap(text, font, UiTheme.Text);
        UiTheme.PaintText(painter, at, Align2.LeftCenter, text, font, marked ? Color32.White : UiTheme.Text);
        if (note != null) UiTheme.PaintText(painter, new EPos2(at.X + galley.Rect.Width + 12, middle + 3), Align2.LeftCenter, note, UiTheme.BodyFont, UiTheme.WeakText);
        return response.Clicked;
    }
}
