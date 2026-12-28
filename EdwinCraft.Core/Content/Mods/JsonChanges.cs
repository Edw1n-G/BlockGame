using System.Text.Json;
using System.Text.Json.Nodes;

namespace EdwinCraft.Core.Content.Mods;

/// <summary>
/// Changes part of a JSON file and leaves the rest. In an object every given field replaces the old one, objects inside
/// likewise field by field, and null takes a field away. A list is replaced by a list, or changed by
/// <c>{ "remove": [...], "change": [{ "match", "set" }], "add": [...] }</c>, where an object finds every entry that has all its
/// fields.
/// </summary>
internal static class JsonChanges
{
    private static readonly JsonDocumentOptions Relaxed = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static JsonNode? Parse(string json) => JsonNode.Parse(json, documentOptions: Relaxed);

    /// <param name="Wrote">Which value was set where ("properties/hardness", "3"), for finding mods that contradict each other.</param>
    /// <param name="Missed">What the change looked for and did not find.</param>
    public sealed record Report(Action<string, string> Wrote, Action<string> Missed);

    /// <summary>The changed file. Takes parts of <paramref name="change"/> over by copying.</summary>
    public static JsonNode Apply(JsonNode? target, JsonNode? change, Report report, string at = "")
    {
        if (change is not JsonObject fields) throw new InvalidDataException("a change is an object");
        if (target is JsonArray list) { ChangeList(list, fields, report, at); return list; }
        if (target is not JsonObject obj) throw new InvalidDataException("only objects and lists can be changed");
        foreach (var (key, value) in fields)
        {
            string name = NameIn(obj, key), path = at.Length == 0 ? name.ToLowerInvariant() : $"{at}/{name.ToLowerInvariant()}";
            var old = obj[name];
            if (value is JsonObject && old is JsonObject || value is JsonObject part && old is JsonArray && IsListChange(part)) Apply(old, value, report, path);
            else
            {
                if (value == null) obj.Remove(name);
                else obj[name] = value.DeepClone();
                report.Wrote(path, value?.ToJsonString() ?? "null");
            }
        }
        return obj;
    }

    // The files are read without regard to case. Single letters are not names but the blocks of a structure's drawing.
    private static string NameIn(JsonObject obj, string key) => obj.ContainsKey(key) || key.Length == 1 ? key
        : obj.Select(p => p.Key).FirstOrDefault(name => name.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? key;

    private static bool IsListChange(JsonObject change) => change.Count > 0 && change.All(p => p.Key is "remove" or "change" or "add" && p.Value is JsonArray);

    private static void ChangeList(JsonArray list, JsonObject change, Report report, string at)
    {
        if (!IsListChange(change)) throw new InvalidDataException("a list is changed with \"remove\", \"change\" and \"add\", each a list");
        foreach (var match in change["remove"] as JsonArray ?? [])
        {
            var found = list.Where(entry => Fits(entry, match)).ToList();
            foreach (var entry in found) list.Remove(entry);
            Tell(match, found.Count, "null");
        }
        foreach (var step in change["change"] as JsonArray ?? [])
        {
            if (step is not JsonObject { Count: 2 } both || both["match"] is not { } match || both["set"] is not JsonObject set)
                throw new InvalidDataException("\"change\" needs entries with \"match\" and \"set\"");
            var found = list.Where(entry => Fits(entry, match)).ToList();
            foreach (var entry in found) Apply(entry, set, report with { Wrote = (_, _) => { } });
            Tell(match, found.Count, set.ToJsonString());
        }
        foreach (var entry in change["add"] as JsonArray ?? []) list.Add(entry?.DeepClone());

        void Tell(JsonNode? match, int found, string value)
        {
            string what = match?.ToJsonString() ?? "null";
            if (found == 0) report.Missed(what);
            else report.Wrote($"{at}[{what}]", value);
        }
    }

    private static bool Fits(JsonNode? entry, JsonNode? match) => match is JsonObject wanted
        ? entry is JsonObject obj && wanted.All(p => obj.ContainsKey(NameIn(obj, p.Key)) && Fits(obj[NameIn(obj, p.Key)], p.Value))
        : JsonNode.DeepEquals(entry, match);
}
