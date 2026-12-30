using EdwinCraft.Core.Societies;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Says what happened in a settlement while the player was away.</summary>
internal static class NewsTexts
{
    // More does not fit into a line one reads while walking.
    private const int MostInNotice = 3;

    /// <summary>One line for the display.</summary>
    public static string Notice(string place, News news, SocietyRules rules) => T("village.news.notice", place, Join(Parts(news, rules).Take(MostInNotice)));

    /// <summary>All of it.</summary>
    public static string OnPage(News news, SocietyRules rules) => T("village.news.page",
        news.Rounds < SocietyRounds.RoundsPerDay ? T("village.news.hours", news.Rounds) : T("village.news.days", news.Rounds / SocietyRounds.RoundsPerDay), Join(Parts(news, rules)));

    private static string Join(IEnumerable<string> parts) => string.Join(T("village.news.and"), parts);

    private static IEnumerable<string> Parts(News news, SocietyRules rules)
    {
        foreach (var (kind, more) in news.Built) yield return T("village.news.built", more, T($"society.building.{rules.Buildings[kind].Id}"));
        if (news.People > 0) yield return T("village.news.more_people", news.People);
        if (news.People < 0) yield return T("village.news.fewer_people", -news.People);
        if (news.Hungered) yield return T("village.news.hunger");
        if (news.Tools >= 0) yield return T("village.news.tools", T($"society.tool.{rules.Tools[news.Tools].Id}"));
    }
}
