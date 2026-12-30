namespace EdwinCraft.Core.Societies;

/// <summary>Who of the people one meets does what: as many as the ledger says, and the same person the same thing as long as that stays.</summary>
public static class Occupations
{
    /// <summary>The job of whoever lives in a house; -1 for those who do not work.</summary>
    /// <param name="seed">Of the house.</param>
    public static int JobOf(Ledger ledger, ulong seed)
    {
        // Not the bits that decide who lives there (the highest) or how punctual they are (in the middle).
        float pick = (seed >> 8 & 0xFFFF) / 65536f;
        if (ledger.People <= 0) return -1;
        for (int job = 0; job < ledger.Shares.Length; job++)
            if ((pick -= ledger.Shares[job] * ledger.Workers / ledger.People) < 0) return job;
        return -1;
    }

    /// <summary>The best tool the settlement has for a job, as a block; 0 for bare hands.</summary>
    public static ushort ToolFor(SocietyRules rules, Ledger ledger, int job)
    {
        if (rules.Jobs[job].Tool is not (>= 0 and var kind)) return 0;
        for (int quality = rules.Tools.Count - 1; quality >= 0; quality--)
            if (ledger.ToolsOf(kind, quality) >= 1) return rules.Tools[quality].Items[kind];
        return 0;
    }
}
