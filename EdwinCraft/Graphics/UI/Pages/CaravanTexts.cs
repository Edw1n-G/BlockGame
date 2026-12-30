using EdwinCraft.Core.Societies;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Says where a caravan goes and what it carries.</summary>
internal static class CaravanTexts
{
    /// <summary>What its people tell those they meet.</summary>
    public static string Told(Letter letter, SocietyRounds rounds) =>
        T(letter.Kind == LetterKind.Caravan ? "caravan.told.out" : "caravan.told.back", rounds.Settlements[letter.Home].Name, rounds.Settlements[letter.Goal].Name, Load(letter, rounds.Rules));

    /// <summary>What those at home know: it left, and how long the ways are.</summary>
    /// <param name="round">The round it is there.</param>
    public static string Expected(Letter letter, SocietyRounds rounds, int round) =>
        T(letter.Kind == LetterKind.Caravan ? "caravan.out" : "caravan.back", rounds.Settlements[letter.Goal].Name, Math.Max(1, letter.Arrives - round));

    private static string Load(Letter letter, SocietyRules rules)
    {
        string[] parts = [.. rules.Goods.Select((good, i) => (good, Amount: letter.Cargo[i])).Where(load => load.Amount >= 1)
            .Select(load => T("caravan.load", MathF.Floor(load.Amount), T($"society.good.{load.good.Id}")))];
        return parts.Length == 0 ? T("caravan.empty") : string.Join(T("village.news.and"), parts);
    }
}
