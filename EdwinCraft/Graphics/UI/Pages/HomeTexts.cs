using EdwinCraft.Core.Societies;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Says who someone is in their settlement and what people there think of the player.</summary>
internal static class HomeTexts
{
    public static string About(Villager who, SocietyRules rules) =>
        T("talk.home", T(who.Job < 0 ? "society.who.none" : $"society.who.{rules.Jobs[who.Job].Id}"), who.Home.Name, StandingOf(who.Home.Esteem));

    public static string StandingOf(float esteem) => T($"village.standing.{Dealings.StandingOf(esteem).ToString().ToLowerInvariant()}");
}
