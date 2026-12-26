using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>Names over the other players' heads, and the list of everyone on the server while its key is held.</summary>
internal sealed class OtherPlayersView(HudState hud) : IUiElement
{
    public void Draw(Context ctx)
    {
        if (hud.OtherPlayers is not { } others) return;
        var screen = ctx.ContentRect;
        var painter = ctx.LayerPainter(new LayerId(Order.Background, new Id("name-tags")));
        foreach (var tag in others.Tags)
        {
            var at = new EPos2(screen.Min.X + tag.At.X * screen.Width, screen.Min.Y + tag.At.Y * screen.Height);
            var font = new FontId(Math.Clamp(24 - tag.Distance * 0.25f, 14, 24), new FontFamily.Proportional());
            UiTheme.PaintText(painter, at, Align2.CenterBottom, tag.Name, font, UiTheme.Text);
        }
        if (!hud.ShowPlayers) return;
        new Egui.Containers.Area("players").At(UiTheme.Look.Places.Players).Order(Order.Foreground).Interactable(false)
            .Show(ctx, ui => UiSkin.Window(12)
                .Show(ui, list =>
                {
                    var everyone = others.Everyone;
                    list.Heading(T("players.title", everyone.Count));
                    list.Separator();
                    foreach (var (name, distance, self) in everyone)
                        list.Label(self ? T("players.self", name) : distance is { } blocks ? T("players.distance", name, (int)blocks) : name);
                }));
    }
}
