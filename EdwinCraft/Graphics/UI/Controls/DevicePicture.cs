using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Controls;

/// <summary>The keyboard and mouse side by side, as large as the window allows, with the legend of the colors.</summary>
internal sealed class DevicePicture(BindingEditor editor, GameSettings settings)
{
    private const float DeviceGap = 1.2f;
    private const float MaxUnit = 64;
    /// <summary>Share of the window's height the picture may take; the lists need the rest.</summary>
    private const float MaxHeightShare = 0.48f;

    private readonly DeviceView _view = new(editor);

    public void Draw(Ui ui, float pageHeight, Actions? highlighted)
    {
        _view.Highlighted = highlighted;
        var keyboard = DeviceLayouts.Keyboard(settings.KeyboardFormat, settings.KeyboardIso);
        var mouse = DeviceLayouts.Mouse;
        float unitsWide = keyboard.Width + DeviceGap + mouse.Width + 0.5f;
        float unitsHigh = Math.Max(keyboard.Height, mouse.Height) + 0.4f;
        float unit = MathF.Floor(Math.Min(MaxUnit, Math.Min(ui.AvailableWidth / unitsWide, pageHeight * MaxHeightShare / unitsHigh)));

        var (area, _) = ui.AllocateExactSize(new EVec2(ui.AvailableWidth, unitsHigh * unit), Sense.Hover);
        var origin = new EPos2(MathF.Round(area.Center.X - unitsWide * unit / 2 + 0.2f * unit), area.Min.Y + 0.2f * unit);
        var keyboardOrigin = origin + new EVec2(0, (mouse.Height - keyboard.Height) / 2 * unit);
        ui.Painter.Rect(Rect.FromMinSize(keyboardOrigin, new EVec2(keyboard.Width * unit, keyboard.Height * unit)).Expand(0.15f * unit),
            CornerRadius.Same(6), UiTheme.PanelFill, new Stroke(1, UiTheme.PanelBorder), StrokeKind.Outside);
        _view.Draw(ui, keyboard, keyboardOrigin, unit);
        var mouseOrigin = origin + new EVec2((keyboard.Width + DeviceGap) * unit, 0);
        DeviceView.DrawMouseBody(ui, mouseOrigin, unit);
        _view.Draw(ui, mouse, mouseOrigin, unit);

        DrawLegend(ui, keyboard);
    }

    private void DrawLegend(Ui ui, DeviceLayout keyboard) => ui.HorizontalWrapped(row =>
    {
        Entry(row, DeviceView.ColorOf(KeyUse.Free), T("controls.legend.free"));
        Entry(row, DeviceView.ColorOf(KeyUse.Bound), T("controls.legend.bound"));
        Entry(row, DeviceView.ColorOf(KeyUse.Shared), T("controls.legend.shared"));
        if (editor.Layer != null) Entry(row, DeviceView.ColorOf(KeyUse.Held), T("controls.legend.held"));
        var (dot, _) = row.AllocateExactSize(new EVec2(10, 14), Sense.Hover);
        row.Painter.CircleFilled(dot.Center, 4, UiTheme.Info);
        row.ColoredLabel(UiTheme.WeakText, T("controls.legend.several"));

        var drawn = keyboard.Caps.Concat(DeviceLayouts.Mouse.Caps).Select(cap => cap.Button).ToHashSet();
        var hidden = editor.Usage.BoundButtons(editor.Layer).Where(button => !drawn.Contains(button)).ToList();
        if (hidden.Count > 0)
            row.ColoredLabel(UiTheme.Accent, T("controls.legend.hidden", string.Join(", ", hidden.Select(KeyNames.Name))));
    });

    private static void Entry(Ui row, Color32 color, string text)
    {
        var (swatch, _) = row.AllocateExactSize(new EVec2(14, 14), Sense.Hover);
        row.Painter.RectStroke(swatch, CornerRadius.Same(3), new Stroke(2, color), StrokeKind.Inside);
        row.ColoredLabel(UiTheme.WeakText, text);
    }
}
