using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Core.Settings;
using EdwinCraft.Input;

namespace EdwinCraft.States;

/// <summary>Reads the player's mods and everything in the game that depends on them. Only while no world is open.</summary>
internal static class ModLoading
{
    /// <param name="bindings">The keys in use; null before there are any.</param>
    public static void Run(GameSettings settings, KeyBindings? bindings)
    {
        var mods = ContentFolders.UseMods(ModOptions.ForPlayer(settings));
        ActionCatalog.UseMods(mods.Content);
        if (bindings == null) return;
        bindings.Reload(settings.KeyBindings);
        UiText.Load(UiText.Language); // Mods bring texts, too.
    }
}
