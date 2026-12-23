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
        menu.Label(hint);
        menu.Label(T("crafting.hint", KeyNames.List([.. bindings.For(toggle), .. bindings.For(Actions.Close)])));
        menu.Separator();
    }
}
