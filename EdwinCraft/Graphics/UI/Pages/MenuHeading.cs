using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Top of an in-game menu: its title, how it is used and the keys that close it.</summary>
internal static class MenuHeading
{
    public static void Draw(Ui menu, string title, string hint, KeyBindings bindings, Actions toggle)
    {
        menu.Heading(title);
        DrawHint(menu, hint, bindings, toggle);
        menu.Separator();
    }

    /// <summary>The second part alone, for a menu that has a better place for it.</summary>
    public static void DrawHint(Ui menu, string hint, KeyBindings bindings, Actions toggle)
    {
        menu.ColoredLabel(UiTheme.WeakText, hint);
        menu.ColoredLabel(UiTheme.WeakText, T("crafting.hint", KeyNames.List([.. bindings.For(toggle), .. bindings.For(Actions.Close)])));
    }
}
