using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>A line of the start menu.</summary>
/// <param name="Text">Asked every frame, since it may count something.</param>
/// <param name="Note">Small text beside it; null for none.</param>
internal sealed record StartEntry(Func<string> Text, Action Chosen, Func<string>? Note = null);

/// <summary>The first thing one sees: the title picture, the name of the game and what one can do.</summary>
internal sealed class StartMenu(IReadOnlyList<StartEntry> entries) : IUiElement
{
    private const string Name = "EdwinCraft";
    private readonly string _version = $"Version {EdwinCraft.Core.Content.ContentFolders.Mods.GameVersion} Alpha";
    private const float Width = 330;

    public void Draw(Context ctx)
    {
        var screen = ctx.ContentRect;
        var background = ctx.LayerPainter(new LayerId(Order.Background, new Id("title-picture")));
        UiSkin.PaintTitle(background, screen);
        UiSkin.PaintVignette(background, screen);
        new Egui.Containers.Area("start-menu").At(UiTheme.Look.Places.StartMenu).Show(ctx, menu =>
        {
            menu.SetWidth(Width);
            DrawName(menu);
            foreach (var entry in entries)
                if (MenuEntry.Draw(menu, entry.Text(), Width, entry.Note?.Invoke())) entry.Chosen();
        });
    }

    private void DrawName(Ui menu)
    {
        var font = UiTheme.TitleFont;
        // Twice as large as other titles; whole steps keep its pixels sharp.
        font = font with { Size = font.Size * 2 };
        var (rect, _) = menu.AllocateExactSize(new EVec2(Width, font.Size + 34), Sense.Hover);
        UiTheme.PaintText(menu.Painter, rect.Min, Align2.LeftTop, Name, font, UiTheme.Title);
        UiTheme.PaintText(menu.Painter, new EPos2(rect.Min.X + 4, rect.Max.Y - 12), Align2.LeftBottom, _version, UiTheme.BodyFont, UiTheme.WeakText);
    }
}
