namespace EdwinCraft.Core.Content;

/// <summary>
/// Which form of a word a language uses for a number, read from the formula in its text file. The formula is the one
/// gettext uses, so it can be looked up for every language: "n != 1" (German, English), "n > 1" (French), "0"
/// (Japanese: one form), "n%10==1 &amp;&amp; n%100!=11 ? 0 : n%10>=2 ... ? 1 : 2" (Russian). It gives the number of
/// the form, counted from 0; a condition gives 0 or 1.
/// </summary>
public sealed class PluralRule
{
    public const string Default = "n != 1";

    private static readonly string[] Operators = ["||", "&&", "==", "!=", "<=", ">=", "<", ">", "%", "?", ":", "(", ")"];

    private readonly Func<long, long> _form;

    private PluralRule(Func<long, long> form) => _form = form;

    /// <summary>Reads a formula; a <see cref="FormatException"/> says what is wrong with it.</summary>
    public static PluralRule Parse(string formula)
    {
        var tokens = new Queue<string>(Split(formula));
        var form = Choice(tokens);
        if (tokens.Count > 0) throw new FormatException($"Unexpected '{tokens.Peek()}' in plural formula '{formula}'.");
        return new PluralRule(form);
    }

    public int Form(long number) => (int)Math.Clamp(_form(Math.Abs(number)), 0, int.MaxValue);

    /// <summary>The form of a word for a number; the last one when a text has too few.</summary>
    public string Choose(long number, string[] forms) => forms[Math.Min(Form(number), forms.Length - 1)];

    private static IEnumerable<string> Split(string formula)
    {
        for (int at = 0; at < formula.Length;)
        {
            if (char.IsWhiteSpace(formula[at])) { at++; continue; }
            int end = at;
            while (end < formula.Length && char.IsAsciiLetterOrDigit(formula[end])) end++;
            string token = end > at ? formula[at..end]
                : Operators.FirstOrDefault(o => string.CompareOrdinal(formula, at, o, 0, o.Length) == 0)
                  ?? throw new FormatException($"Unexpected '{formula[at]}' in plural formula '{formula}'.");
            yield return token;
            at += token.Length;
        }
    }

    // condition ? a : b, the weakest binding; the others follow in the order they bind.
    private static Func<long, long> Choice(Queue<string> tokens)
    {
        var condition = Or(tokens);
        if (!Take(tokens, "?")) return condition;
        var yes = Choice(tokens);
        if (!Take(tokens, ":")) throw new FormatException("A '?' in a plural formula needs a ':'.");
        var no = Choice(tokens);
        return n => condition(n) != 0 ? yes(n) : no(n);
    }

    private static Func<long, long> Or(Queue<string> tokens) => Chain(tokens, And, "||");
    private static Func<long, long> And(Queue<string> tokens) => Chain(tokens, Equality, "&&");
    private static Func<long, long> Equality(Queue<string> tokens) => Chain(tokens, Comparison, "==", "!=");
    private static Func<long, long> Comparison(Queue<string> tokens) => Chain(tokens, Remainder, "<", ">", "<=", ">=");
    private static Func<long, long> Remainder(Queue<string> tokens) => Chain(tokens, Value, "%");

    private static Func<long, long> Chain(Queue<string> tokens, Func<Queue<string>, Func<long, long>> next, params string[] operators)
    {
        var left = next(tokens);
        while (tokens.TryPeek(out string? found) && operators.Contains(found))
        {
            string sign = tokens.Dequeue();
            var (a, b) = (left, next(tokens));
            left = n => Apply(sign, a(n), b(n));
        }
        return left;
    }

    private static long Apply(string sign, long a, long b) => sign switch
    {
        "%" => b == 0 ? 0 : a % b,
        "||" => a != 0 || b != 0 ? 1 : 0,
        "&&" => a != 0 && b != 0 ? 1 : 0,
        "==" => a == b ? 1 : 0,
        "!=" => a != b ? 1 : 0,
        "<" => a < b ? 1 : 0,
        ">" => a > b ? 1 : 0,
        "<=" => a <= b ? 1 : 0,
        _ => a >= b ? 1 : 0
    };

    private static Func<long, long> Value(Queue<string> tokens)
    {
        if (Take(tokens, "("))
        {
            var inner = Choice(tokens);
            return Take(tokens, ")") ? inner : throw new FormatException("A '(' in a plural formula needs a ')'.");
        }
        if (Take(tokens, "n")) return n => n;
        if (tokens.TryDequeue(out string? token) && long.TryParse(token, out long number)) return _ => number;
        throw new FormatException($"A plural formula needs a number or n instead of '{token ?? "its end"}'.");
    }

    private static bool Take(Queue<string> tokens, string token)
    {
        if (!tokens.TryPeek(out string? next) || next != token) return false;
        tokens.Dequeue();
        return true;
    }
}
