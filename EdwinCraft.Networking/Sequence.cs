namespace EdwinCraft.Networking;

/// <summary>
/// Serial-number arithmetic for 32-bit sequence numbers and ticks (RFC 1982 style): comparisons stay right across the
/// wrap from uint.MaxValue to 0, as long as the two numbers are less than 2^31 apart.
/// </summary>
public static class Sequence
{
    /// <summary>Whether <paramref name="a"/> comes after <paramref name="b"/>.</summary>
    public static bool After(uint a, uint b) => (int)(a - b) > 0;

    /// <summary>How far <paramref name="a"/> is ahead of <paramref name="b"/> (negative when behind).</summary>
    public static int Distance(uint a, uint b) => (int)(a - b);
}
