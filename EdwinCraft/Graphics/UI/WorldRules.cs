using EdwinCraft.Core.Settings;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI;

/// <summary>The rows that choose a world's game mode and difficulty, with a line that says what the choice means.</summary>
internal static class WorldRules
{
    public static void DrawMode(Ui ui, ref bool canFly)
    {
        bool chosen = canFly;
        ui.Horizontal(row =>
        {
            row.Label(T("world.mode"));
            if (UiTheme.Choice(row, T("world.mode.free"), chosen)) chosen = true;
            if (UiTheme.Choice(row, T("world.mode.survival"), !chosen)) chosen = false;
        });
        ui.ColoredLabel(UiTheme.WeakText, chosen ? T("world.mode.free.hint") : T("world.mode.survival.hint"));
        canFly = chosen;
    }

    /// <summary>True when another difficulty was chosen.</summary>
    public static bool DrawDifficulty(Ui ui, ref Difficulty difficulty)
    {
        var (before, chosen) = (difficulty, difficulty);
        ui.Horizontal(row =>
        {
            row.Label(T("world.difficulty"));
            foreach (var one in Enum.GetValues<Difficulty>())
                if (UiTheme.Choice(row, NameOf(one), one == before)) chosen = one;
        });
        ui.ColoredLabel(UiTheme.WeakText, HintOf(chosen));
        difficulty = chosen;
        return chosen != before;
    }

    private static string NameOf(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Peaceful => T("world.difficulty.peaceful"),
        Difficulty.Easy => T("world.difficulty.easy"),
        Difficulty.Hard => T("world.difficulty.hard"),
        _ => T("world.difficulty.normal")
    };

    private static string HintOf(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Peaceful => T("world.difficulty.peaceful.hint"),
        Difficulty.Easy => T("world.difficulty.easy.hint"),
        Difficulty.Hard => T("world.difficulty.hard.hint"),
        _ => T("world.difficulty.normal.hint")
    };
}
