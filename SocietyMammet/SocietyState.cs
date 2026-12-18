namespace SocietyMammet;

/// <summary>One society's live state.</summary>
public sealed class SocietyState
{
    public int Rank;
    public int Reputation;
    public int Needed;

    /// <summary>Raw BeastReputationWork values, for the Checks tab.</summary>
    public int RawRank;
    public int RawValue;

    /// <summary>Today's daily quests for this society: accepted (in the journal) and turned in.</summary>
    public int Accepted;
    public int Done;

    /// <summary>
    /// Ranks gained today below max rank: each one adds 3 bonus quests for this society today
    /// (reaching max rank adds none). Set by the plugin from the ranks at the first read after the reset.
    /// </summary>
    public int RankUpsToday;

    /// <summary>Quests this society allows today: 3, plus 3 for each rank-up today.</summary>
    public int Cap => SocietyData.QuestsPerSocietyPerDay * (1 + RankUpsToday);

    public bool Unlocked => Rank > 0;

    /// <summary>Locked societies: the next quest toward unlocking it (set by the plugin; null when unknown).</summary>
    public UnlockStep? Unlock;
    public int Today => Accepted + Done;
}
