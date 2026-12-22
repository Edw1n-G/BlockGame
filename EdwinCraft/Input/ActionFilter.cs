namespace EdwinCraft.Input;

/// <summary>Which actions the controls page lists.</summary>
public enum ActionFilter
{
    All,
    /// <summary>Without any key.</summary>
    Unbound,
    /// <summary>On a key that also triggers another action.</summary>
    Conflicts,
    /// <summary>On more than one key.</summary>
    SeveralKeys,
}

public static class ActionFilters
{
    public static bool Matches(this KeyBindings bindings, ActionFilter filter, Actions action) => filter switch
    {
        ActionFilter.Unbound => bindings.For(action).Count == 0,
        ActionFilter.Conflicts => bindings.For(action).Any(chord => bindings.IsShared(chord)),
        ActionFilter.SeveralKeys => bindings.For(action).Count > 1,
        _ => true,
    };

    public static bool IsShared(this KeyBindings bindings, KeyChord chord) =>
        ActionCatalog.All.Count(info => bindings.For(info.Action).Contains(chord)) > 1;

    /// <summary>Search over the names of actions and of their keys.</summary>
    public static bool Contains(this KeyBindings bindings, ActionInfo info, string search) =>
        search.Length == 0 || ActionCatalog.NameOf(info).Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        bindings.For(info.Action).Any(chord => KeyNames.Name(chord).Contains(search, StringComparison.CurrentCultureIgnoreCase));
}
