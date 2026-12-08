using System.Globalization;
using System.Numerics;

namespace EdwinCraft.Player;

/// <summary>Reads a teleport destination typed in the pause menu: "x z" or "x y z".</summary>
public static class TeleportTarget
{
    /// <summary>World coordinates beyond this are refused; float precision breaks down far out.</summary>
    public const float MaxCoordinate = 1_000_000f;

    /// <summary>Parses "x z" (keeping the current height) or "x y z". Spaces, commas or semicolons
    /// separate the numbers, and both "." and "," work as decimal point when the separator allows it.</summary>
    public static bool TryParse(string? text, float currentY, out Vector3 target)
    {
        target = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        // A comma is a separator when the text has no spaces or semicolons ("10,20"), otherwise a decimal point ("1,5 2,5").
        bool commaSeparates = text.IndexOfAny([' ', ';', '\t']) < 0;
        var parts = text.Split(commaSeparates ? [',', ';'] : [' ', ';', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is not (2 or 3)) return false;
        var values = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string part = commaSeparates ? parts[i] : parts[i].Replace(',', '.');
            if (!float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                || !float.IsFinite(values[i]) || MathF.Abs(values[i]) > MaxCoordinate) return false;
        }
        target = parts.Length == 2 ? new Vector3(values[0], currentY, values[1]) : new Vector3(values[0], values[1], values[2]);
        return true;
    }
}
