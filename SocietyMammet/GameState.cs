using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace SocietyMammet;

/// <summary>A row of QuestManager.DailyQuests, for the Checks tab.</summary>
public readonly record struct DailyEntry(ushort QuestId, byte Flags, bool Completed, uint Society);

/// <summary>
/// Snapshot of the character's allied society state, refreshed about once a second.
/// Everything comes from QuestManager and PlayerState; reading sends nothing to the server (see Travel for what a click can do).
/// </summary>
public sealed unsafe class GameState
{
    public bool Valid { get; private set; }
    public ulong ContentId { get; private set; }

    public int Allowances { get; private set; }
    public int AcceptedCount { get; private set; }
    public Dictionary<uint, SocietyState> Societies { get; } = new();
    public List<DailyEntry> Dailies { get; } = new();

    /// <summary>Class levels (combat, crafters, gatherers) by ExpArrayIndex.</summary>
    public Dictionary<int, int> ClassLevels { get; } = new();

    /// <summary>XP into the current level, by ExpArrayIndex.</summary>
    public Dictionary<int, int> ClassExp { get; } = new();

    /// <summary>Level cap for the expansions this character owns.</summary>
    public int LevelCap { get; private set; } = 100;
    public uint CurrentClassJob { get; private set; }

    /// <summary>Current class's shared-level slot, level and XP into that level (for recording turn-in XP).</summary>
    public int CurrentExpIndex { get; private set; } = -1;
    public int CurrentLevel { get; private set; }
    public int CurrentExp { get; private set; }

    /// <summary>Society daily quests that turned completed since the previous read (seen open before).</summary>
    public List<(ushort QuestId, uint Society)> JustCompleted { get; } = new();
    private readonly HashSet<ushort> openBefore = new();

    /// <summary>Completions found by the "vanished from DailyQuests" fallback, for the Checks tab.</summary>
    public int VanishedCompletions { get; private set; }

    /// <summary>Daily reset: 15:00 UTC.</summary>
    public DateTime NextResetUtc { get; private set; }

    /// <summary>Logged out: nothing here belongs to anyone until the next read.</summary>
    public void Invalidate()
    {
        Valid = false;
        openBefore.Clear();
        JustCompleted.Clear();
    }

    public void Read(SocietyData data, DateTime nowUtc)
    {
        var qm = QuestManager.Instance();
        var ps = PlayerState.Instance();
        if (qm == null || ps == null || ps->ContentId == 0)
        {
            Valid = false;
            return;
        }
        if (ps->ContentId != ContentId)
            openBefore.Clear(); // another character: nothing of theirs was "open before"
        ContentId = ps->ContentId;
        NextResetUtc = NextReset(nowUtc);

        Allowances = (int)qm->GetBeastTribeAllowance();
        AcceptedCount = qm->NumAcceptedDailyQuests;

        var reps = qm->BeastReputation;
        foreach (var s in data.Societies)
        {
            if (!Societies.TryGetValue(s.Id, out var st))
                Societies[s.Id] = st = new SocietyState();
            st.Rank = ps->GetBeastTribeRank((byte)s.Id);
            st.Reputation = ps->GetBeastTribeCurrentReputation((byte)s.Id);
            st.Needed = ps->GetBeastTribeNeededReputation((byte)s.Id);
            var i = (int)s.Id - 1;
            if (i >= 0 && i < reps.Length)
            {
                st.RawRank = reps[i].Rank;
                st.RawValue = reps[i].Value;
            }
            st.Accepted = 0;
            st.Done = 0;
            st.Unlock = st.Unlocked ? null
                : data.NextUnlockStep(s.Id, q => QuestManager.IsQuestComplete((ushort)(q & 0xFFFF)), q => qm->IsQuestAccepted((ushort)(q & 0xFFFF)));
        }

        Dailies.Clear();
        JustCompleted.Clear();
        var openNow = new HashSet<ushort>();
        foreach (var w in qm->DailyQuests)
        {
            if (w.QuestId == 0)
                continue;
            data.QuestToSociety.TryGetValue(w.QuestId, out var sid);
            Dailies.Add(new DailyEntry(w.QuestId, w.Flags, w.IsCompleted, sid));
            if (!w.IsCompleted)
                openNow.Add(w.QuestId);
            else if (openBefore.Contains(w.QuestId) && sid != 0)
                JustCompleted.Add((w.QuestId, sid));
            if (sid != 0 && Societies.TryGetValue(sid, out var st))
            {
                if (w.IsCompleted) st.Done++;
                else st.Accepted++;
            }
        }

        // Fallback in case a turned-in quest leaves DailyQuests instead of staying there as completed:
        // an open quest that vanished counts if its quest-complete flag is set (an abandoned one wouldn't
        // be, unless it was finished on an earlier day; the Checks tab shows which rule fired).
        foreach (var id in openBefore)
            if (!Dailies.Any(d => d.QuestId == id) && QuestManager.IsQuestComplete(id)
                && data.QuestToSociety.TryGetValue(id, out var gone))
            {
                JustCompleted.Add((id, gone));
                VanishedCompletions++;
            }
        openBefore.Clear();
        openBefore.UnionWith(openNow);

        var levels = ps->ClassJobLevels;
        var exps = ps->ClassJobExperience;
        ClassLevels.Clear();
        ClassExp.Clear();
        foreach (var c in data.CombatClasses.Concat(data.Crafters).Concat(data.Gatherers))
        {
            if (c.ExpArrayIndex < levels.Length)
                ClassLevels[c.ExpArrayIndex] = levels[c.ExpArrayIndex];
            if (c.ExpArrayIndex < exps.Length)
                ClassExp[c.ExpArrayIndex] = exps[c.ExpArrayIndex];
        }
        LevelCap = SocietyData.LevelCapFor(ps->MaxExpansion);
        CurrentClassJob = ps->CurrentClassJobId;
        CurrentExpIndex = data.ExpArrayIndex.TryGetValue(CurrentClassJob, out var ix) ? ix : -1;
        CurrentLevel = CurrentExpIndex >= 0 && CurrentExpIndex < levels.Length ? levels[CurrentExpIndex] : 0;
        CurrentExp = CurrentExpIndex >= 0 && CurrentExpIndex < exps.Length ? exps[CurrentExpIndex] : 0;

        Valid = true;
    }

    public PlanInput PlanInput(bool fillWithCombat, XpTable xp, PlanMode mode, bool latestFirst) => new(
        Allowances, id => this[id], i => ClassLevels.GetValueOrDefault(i), LevelCap, fillWithCombat, xp,
        i => ClassExp.GetValueOrDefault(i), mode, latestFirst);

    public SocietyState? this[uint societyId] => Societies.GetValueOrDefault(societyId);

    /// <summary>Allied society allowances and daily quests reset at 15:00 UTC.</summary>
    public static DateTime NextReset(DateTime nowUtc)
    {
        var today = nowUtc.Date.AddHours(15);
        return nowUtc < today ? today : today.AddDays(1);
    }

    /// <summary>Quests still possible today: allowances, and nothing left anywhere to take.</summary>
    public bool AllSpent => Allowances == 0 && Societies.Values.All(s => s.Accepted == 0);
}
