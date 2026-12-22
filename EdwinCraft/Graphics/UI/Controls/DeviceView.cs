using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Controls;

/// <summary>Draws the keys of a <see cref="DeviceLayout"/>, colored by what they do, and reports clicks to the editor.</summary>
internal sealed class DeviceView(BindingEditor editor)
{
    private static readonly Color32 CapFill = Color32.FromRgb(42, 49, 61);
    private static readonly Color32 FreeBorder = Color32.FromRgb(75, 85, 101);

    /// <summary>The action under the pointer in the action list; its keys light up.</summary>
    public Actions? Highlighted { get; set; }

    public void Draw(Ui ui, DeviceLayout layout, EPos2 origin, float unit)
    {
        // The selected key last: its ring reaches over the neighbours.
        foreach (var cap in layout.Caps.OrderBy(cap => cap.Button == editor.Selected)) DrawCap(ui, cap, origin, unit);
    }

    /// <summary>The mouse's body behind its buttons.</summary>
    public static void DrawMouseBody(Ui ui, EPos2 origin, float unit)
    {
        var layout = DeviceLayouts.Mouse;
        var body = Rect.FromMinSize(origin, new EVec2(layout.Width * unit, layout.Height * unit)).Expand(unit * 0.12f);
        byte front = (byte)Math.Min(255, unit * 0.9f), back = (byte)Math.Min(255, unit * 1.9f);
        ui.Painter.Rect(body, new CornerRadius { Nw = front, Ne = front, Sw = back, Se = back }, UiTheme.PanelFill,
            new Stroke(1, UiTheme.PanelBorder), StrokeKind.Outside);
    }

    /// <summary>The border color that stands for a use, also for the legend.</summary>
    public static Color32 ColorOf(KeyUse use) => use switch
    {
        KeyUse.Bound => UiTheme.Good,
        KeyUse.Shared => UiTheme.Bad,
        KeyUse.Held => UiTheme.Info,
        _ => FreeBorder,
    };

    private void DrawCap(Ui ui, KeyCap cap, EPos2 origin, float unit)
    {
        var usage = editor.Usage.Of(cap.Button, editor.Layer);
        var rect = ToScreen(cap.Area, origin, unit);
        var response = ui.Interact(rect, new Id("cap-" + cap.Button.Id), Sense.Click);
        if (response.Clicked) editor.Choose(cap.Button);
        bool selected = editor.Selected == cap.Button;
        bool highlighted = Highlighted is { } action && usage.Actions.Contains(action);

        var color = ColorOf(usage.Use);
        var fill = usage.Use == KeyUse.Free ? CapFill : CapFill.LerpToGamma(color, 0.18f);
        if (highlighted) fill = CapFill.LerpToGamma(color, 0.6f);
        else if (response.Hovered) fill = fill.LerpToGamma(Color32.White, 0.12f);
        float width = usage.Use == KeyUse.Free ? 1 : 2;

        // Borders of both parts first, then both fills: an L-shaped key gets one outline without a seam.
        var painter = ui.Painter;
        var corner = CornerRadius.Same((byte)Math.Clamp(unit * 0.12f, 2, 8));
        var extra = cap.Extra is { } part ? ToScreen(part, origin, unit) : (Rect?)null;
        if (selected)
        {
            // Around the key, so that its own color stays visible.
            painter.RectFilled(rect.Expand(3), corner, UiTheme.Accent);
            if (extra is { } ring) painter.RectFilled(ring.Expand(3), corner, UiTheme.Accent);
        }
        painter.RectFilled(rect, corner, color);
        if (extra is { } outer) painter.RectFilled(outer, corner, color);
        painter.RectFilled(rect.Shrink(width), corner, fill);
        if (extra is { } inner) painter.RectFilled(inner.Shrink(width), corner, fill);

        DrawLabel(painter, KeyNames.Cap(cap.Button), rect, unit, usage.Use == KeyUse.Free ? UiTheme.WeakText : UiTheme.Text);
        DrawMarks(painter, usage, rect, unit);
        response.OnHoverUi(tip => DrawTooltip(tip, cap.Button, usage));
    }

    private static void DrawLabel(Painter painter, string text, Rect rect, float unit, Color32 color)
    {
        // Long names shrink to the key; an average character is a bit over half as wide as the font is high.
        float size = Math.Min(unit * 0.42f, (rect.Width - 5) / (text.Length * 0.56f));
        painter.Text(rect.Center, Align2.CenterCenter, text, FontId.Proportional(Math.Clamp(size, 6, 22)), color);
    }

    private static void DrawMarks(Painter painter, KeyUsage usage, Rect rect, float unit)
    {
        // The number of actions, so that shared keys can be told apart without seeing red and green.
        if (usage.Use == KeyUse.Shared)
            painter.Text(new EPos2(rect.Max.X - 4, rect.Min.Y + 2), Align2.RightTop, usage.Actions.Count.ToString(),
                FontId.Proportional(Math.Clamp(unit * 0.28f, 8, 14)), UiTheme.Bad);
        if (usage.HasOtherKeys)
            painter.CircleFilled(new EPos2(rect.Min.X + unit * 0.18f, rect.Max.Y - unit * 0.18f), Math.Clamp(unit * 0.07f, 2, 5), UiTheme.Info);
    }

    private void DrawTooltip(Ui tip, InputButton button, KeyUsage usage)
    {
        tip.Strong(KeyNames.Name(button == editor.Layer ? new KeyChord(button) : new KeyChord(button, editor.Layer)));
        if (usage.Use == KeyUse.Held) tip.Label(T("controls.key.held"));
        else if (usage.Use == KeyUse.Free) tip.Label(T("controls.key.free"));
        foreach (var action in usage.Actions)
        {
            var chords = editor.Bindings.For(action);
            string name = ActionCatalog.NameOf(ActionCatalog.For(action));
            tip.Label(chords.Count > 1 ? T("controls.key.action_with_keys", name, KeyNames.List(chords)) : name);
        }
        if (usage.IsModifier && usage.Use != KeyUse.Held) tip.Label(T("controls.key.modifier"));
    }

    private static Rect ToScreen(UnitRect area, EPos2 origin, float unit)
    {
        float gap = Math.Max(1, unit * 0.04f);
        return Rect.FromMinSize(origin + new EVec2(area.X * unit + gap, area.Y * unit + gap),
            new EVec2(area.Width * unit - 2 * gap, area.Height * unit - 2 * gap));
    }
}
