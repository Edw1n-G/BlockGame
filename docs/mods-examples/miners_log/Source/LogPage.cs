using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Pages;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace MinersLog;

/// <summary>The page with the list of blocks. The game puts it over the whole window and closes it with Escape.</summary>
internal sealed class LogPage(MinersLog log) : IUiPage
{
    public void Draw(Ui ui, Action close)
    {
        ui.Horizontal(row =>
        {
            row.Heading(T("miners_log.title"));
            if (row.Button(T("controls.back")).Clicked) close();
        });
        ui.Separator();
        if (log.Total == 0) ui.ColoredLabel(UiTheme.WeakText, T("miners_log.empty"));
        ScrollArea.Vertical.AutoShrink((false, false)).Show(ui, list =>
        {
            foreach (var (block, count) in log.Broken) list.Label($"{count} × {block}");
        });
    }
}

/// <summary>The number at the left edge of the screen.</summary>
internal sealed class TotalView(MinersLog log) : IUiElement
{
    public void Draw(Context ctx) => new Area("miners_log.total").Anchor(Align2.LeftCenter, new EVec2(16, 0)).Show(ctx, ui =>
        UiTheme.ShadeFrame(6).Show(ui, box => box.ColoredLabel(UiTheme.Text, T("miners_log.total", log.Total))));
}
