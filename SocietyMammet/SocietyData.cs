using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel;
using Lumina.Excel.Sheets;
#if !SOCIETY_HARNESS
using Dalamud.Plugin.Services;
#endif

namespace SocietyMammet;

public interface ISheets
{
    ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T>;
}

#if !SOCIETY_HARNESS
public sealed class DalamudSheets(IDataManager data) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => data.GetExcelSheet<T>();
}
#endif

/// <summary>Who can take a society's daily quests.</summary>
public enum SocietyKind { Combat, Crafting, Gathering, CraftingGathering }

/// <summary>
/// One allied society, from the BeastTribe sheet plus its repeatable (daily) quests.
/// QuestLevel..LevelMax is the class level band its quest XP scales over (LevelMax 0 = fixed level).
/// </summary>
public sealed record Society(
    uint Id, string Name, int Expansion, string ExpansionName, SocietyKind Kind,
    int QuestLevel, int LevelMax, int ExpFactor, int MaxRank, uint CurrencyItem,
    string Issuer, string Place, uint Territory, uint Map, float X, float Y)
{
    public bool HasLocation => Map != 0;
    public MapSpot Spot => new(Territory, Map, X, Y);

    /// <summary>Quest pool rank → lowest class level its daily quests need. ARR societies rise with rank (Sylphs 42 / 45 / 48).</summary>
    public IReadOnlyDictionary<int, int> PoolLevels { get; init; } = new Dictionary<int, int>();

    /// <summary>Class level today's daily quests need at this rank (the highest quest pool at or below it).</summary>
    public int QuestLevelAt(int rank) =>
        PoolLevels.Where(p => p.Key <= rank).OrderByDescending(p => p.Key).Select(p => p.Value).DefaultIfEmpty(QuestLevel).First();

    public string KindName => Kind switch
    {
        SocietyKind.Combat => "combat",
        SocietyKind.Crafting => "crafting",
        SocietyKind.Gathering => "gathering",
        _ => "crafting/gathering",
    };

    /// <summary>First expansion whose combat society quests pay enough XP to plan for (Shadowbringers: Pixies).</summary>
    public const int FirstXpExpansion = 3;

    /// <summary>
    /// Combat societies planned for XP: Pixies, Arkasodara, Pelupelu. Turn-ins on 2026-11-22 paid 5.9× the formula there
    /// but only 2.65× for Kojin, so older combat societies (and the fixed-level ARR ones) aren't worth an XP slot.
    /// </summary>
    public bool GivesXp => Kind == SocietyKind.Combat && LevelMax > 0 && Expansion >= FirstXpExpansion;

    /// <summary>Everything else is planned for reputation only and is finished at max rank (Bloodsworn).</summary>
    public bool StopsAtMax => !GivesXp;
}

/// <summary>A quest on the way to unlocking a society: its unlock quest or a prerequisite of it.</summary>
public sealed record UnlockQuest(uint Id, string Name, int Level, uint[] Prev, bool MainScenario,
    string Issuer, string Place, uint Territory, uint Map, float X, float Y)
{
    public bool HasLocation => Map != 0;
    public MapSpot Spot => new(Territory, Map, X, Y);
}

/// <summary>
/// What to do next to unlock a society: the first quest in its unlock chain you can pick up now (Accepted: it's in your
/// journal), or the main scenario quest it waits on (MainScenario; the plugin doesn't walk the main story).
/// </summary>
public sealed record UnlockStep(UnlockQuest Quest, bool Accepted, bool IsUnlockQuest)
{
    public bool MainScenario => Quest.MainScenario;
}

/// <summary>A class with its own level: combat (job abbreviations, e.g. PLD or SMN/SCH), crafter or gatherer.</summary>
public sealed record CombatClass(int ExpArrayIndex, uint ClassJobId, string Abbreviation, string Name,
    CombatRole Role = CombatRole.Other);

/// <summary>Combat roles in the order XP society quests are given to them (2026-11-23).</summary>
public enum CombatRole { MagicalRanged, PhysicalRanged, Melee, Healer, Tank, Other }

/// <summary>Static allied society tables read once from the game data.</summary>
public sealed class SocietyData
{
    public const int QuestsPerSocietyPerDay = 3;
    public const int AllowancesPerDay = 12;

    public List<Society> Societies { get; } = new();
    public Dictionary<uint, Society> ById { get; } = new();

    /// <summary>Daily quest id as QuestManager uses it (Quest row & 0xFFFF) → society id.</summary>
    public Dictionary<ushort, uint> QuestToSociety { get; } = new();

    /// <summary>Daily quest id → quest name.</summary>
    public Dictionary<ushort, string> QuestNames { get; } = new();

    /// <summary>Society → its unlock quest (the story quest before Neutral).</summary>
    public Dictionary<uint, uint> UnlockQuestOf { get; } = new();

    /// <summary>Unlock quests and the side quests before them (main scenario quests are kept but not walked past).</summary>
    public Dictionary<uint, UnlockQuest> UnlockQuests { get; } = new();

    /// <summary>Rank number → name (1 Neutral … 8 Bloodsworn).</summary>
    public Dictionary<int, string> RankNames { get; } = new();

    /// <summary>Rank number → reputation to fill that rank (BeastReputationRank.RequiredReputation: 150 … 1730).</summary>
    public Dictionary<int, int> RankRequired { get; } = new();

    /// <summary>Society → (quest pool rank → reputation per daily quest), from Quest.ReputationReward.</summary>
    public Dictionary<uint, SortedDictionary<int, int>> RepPerQuest { get; } = new();

    /// <summary>Combat classes, one per shared level (job abbreviation when the class has one).</summary>
    public List<CombatClass> CombatClasses { get; } = new();

    /// <summary>ClassJob row → abbreviation, for the current class line.</summary>
    public Dictionary<uint, string> ClassAbbrev { get; } = new();
    public Dictionary<uint, int> ExpArrayIndex { get; } = new();

    /// <summary>Crafters (Disciples of the Hand) and gatherers (Disciples of the Land).</summary>
    public List<CombatClass> Crafters { get; } = new();
    public List<CombatClass> Gatherers { get; } = new();

    /// <summary>ParamGrow per level: XP to the next level and the two quest XP multipliers.</summary>
    private readonly Dictionary<int, (int ExpToNext, int ScaledQuestXP, int QuestExpModifier)> grow = new();

    public SocietyData(ISheets sheets)
    {
        foreach (var r in sheets.Sheet<BeastReputationRank>())
            if (r.RowId > 0)
            {
                RankNames[(int)r.RowId] = r.AlliedNames.ExtractText();
                RankRequired[(int)r.RowId] = r.RequiredReputation;
            }

        LoadClasses(sheets);
        foreach (var g in sheets.Sheet<ParamGrow>())
            if (g.RowId > 0)
                grow[(int)g.RowId] = (g.ExpToNext, g.ScaledQuestXP, g.QuestExpModifier);

        var quests = sheets.Sheet<Quest>();
        var npcs = sheets.Sheet<ENpcResident>();
        var dailies = quests.Where(q => q.BeastTribe.RowId != 0 && q.IsRepeatable)
            .GroupBy(q => q.BeastTribe.RowId).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var b in sheets.Sheet<BeastTribe>())
        {
            var name = b.Name.ExtractText();
            if (b.RowId == 0 || name.Length == 0 || !dailies.TryGetValue(b.RowId, out var qs))
                continue;

            // Most common reward per pool rank (Ixal's Neutral pool also holds a 70-point special quest).
            RepPerQuest[b.RowId] = new SortedDictionary<int, int>(qs.Where(q => q.ReputationReward > 0)
                .GroupBy(q => (int)q.BeastReputationRank.RowId)
                .ToDictionary(g => g.Key, g => (int)g.GroupBy(q => q.ReputationReward).OrderByDescending(x => x.Count()).First().Key));

            foreach (var q in qs)
            {
                var id = (ushort)(q.RowId & 0xFFFF);
                QuestToSociety[id] = b.RowId;
                QuestNames[id] = q.Name.ExtractText();
            }

            // The quest-giver most daily quests start from.
            var issuer = qs.Where(q => q.IssuerLocation.RowId != 0)
                .GroupBy(q => (q.IssuerLocation.RowId, q.IssuerStart.RowId))
                .OrderByDescending(g => g.Count()).FirstOrDefault()?.First();
            string npc = "", place = "";
            uint territory = 0, map = 0;
            float x = 0, y = 0;
            if (issuer is { } iq && iq.IssuerLocation.ValueNullable is { } lvl && lvl.Map.ValueNullable is { } m)
            {
                territory = lvl.Territory.RowId;
                map = m.RowId;
                x = ToMapCoord(lvl.X, m.OffsetX, m.SizeFactor);
                y = ToMapCoord(lvl.Z, m.OffsetY, m.SizeFactor);
                place = m.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
                npc = npcs.TryGetRow(iq.IssuerStart.RowId, out var n) ? Title(n.Singular.ExtractText()) : "";
            }

            var s = new Society(
                b.RowId, Title(name), (int)b.Expansion.RowId, b.Expansion.ValueNullable?.Name.ExtractText() ?? "",
                KindOf(qs[0].ClassJobCategory0.ValueNullable),
                qs.Min(q => (int)q.ClassJobLevel[0]), qs.Max(q => (int)q.LevelMax), qs.Max(q => (int)q.ExpFactor),
                b.MaxRank, b.CurrencyItem.RowId, npc, place, territory, map, x, y)
            {
                PoolLevels = qs.Where(q => q.BeastReputationRank.RowId != 0).GroupBy(q => (int)q.BeastReputationRank.RowId)
                    .ToDictionary(g => g.Key, g => g.Min(q => (int)q.ClassJobLevel[0])),
            };
            Societies.Add(s);
            ById[s.Id] = s;
        }

        LoadUnlocks(quests, npcs);
    }

    private void LoadUnlocks(ExcelSheet<Quest> quests, ExcelSheet<ENpcResident> npcs)
    {
        foreach (var g in quests.Where(q => q.BeastTribe.RowId != 0 && !q.IsRepeatable && q.BeastReputationRank.RowId == 0
                                            && q.Name.ExtractText().Length > 0).GroupBy(q => q.BeastTribe.RowId))
            if (ById.ContainsKey(g.Key))
                UnlockQuestOf[g.Key] = g.Min(q => q.RowId);

        var todo = new Stack<uint>(UnlockQuestOf.Values);
        while (todo.Count > 0)
        {
            var id = todo.Pop();
            if (UnlockQuests.ContainsKey(id) || !quests.TryGetRow(id, out var q))
                continue;
            // Journal sections 0 and 1 are the main scenario (ARR–EW, DT).
            var msq = q.JournalGenre.ValueNullable?.JournalCategory.ValueNullable?.JournalSection.RowId is 0 or 1;
            var prev = q.PreviousQuest.Select(p => p.RowId).Where(p => p != 0).ToArray();
            string npc = "", place = "";
            uint territory = 0, map = 0;
            float x = 0, y = 0;
            if (q.IssuerLocation.ValueNullable is { } lvl && lvl.Map.ValueNullable is { } m && m.SizeFactor != 0)
            {
                territory = lvl.Territory.RowId;
                map = m.RowId;
                x = ToMapCoord(lvl.X, m.OffsetX, m.SizeFactor);
                y = ToMapCoord(lvl.Z, m.OffsetY, m.SizeFactor);
                place = m.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            }
            if (npcs.TryGetRow(q.IssuerStart.RowId, out var n))
                npc = Title(n.Singular.ExtractText());
            UnlockQuests[id] = new UnlockQuest(id, CleanName(q.Name.ExtractText()), q.ClassJobLevel[0], msq ? [] : prev, msq,
                npc, place, territory, map, x, y);
            if (!msq)
                foreach (var p in prev)
                    todo.Push(p);
        }
    }

    /// <summary>
    /// Next step to unlock a society: walk its unlock quest's prerequisites (all of them are required) and return the
    /// first one not done whose own prerequisites are done, or the main scenario quest it waits on. Null when the
    /// unlock quest is done (or the society has none).
    /// </summary>
    public UnlockStep? NextUnlockStep(uint society, Func<uint, bool> complete, Func<uint, bool> accepted)
    {
        if (!UnlockQuestOf.TryGetValue(society, out var start))
            return null;
        var seen = new HashSet<uint>();
        UnlockStep? Visit(uint id)
        {
            if (!seen.Add(id) || complete(id) || !UnlockQuests.TryGetValue(id, out var q))
                return null;
            if (q.MainScenario)
                return new UnlockStep(q, accepted(id), id == start);
            foreach (var p in q.Prev)
                if (Visit(p) is { } step)
                    return step;
            return new UnlockStep(q, accepted(id), id == start);
        }
        return Visit(start);
    }

    private void LoadClasses(ISheets sheets)
    {
        var rows = sheets.Sheet<ClassJob>().Where(c => c.RowId != 0).ToList();
        foreach (var c in rows)
        {
            ExpArrayIndex[c.RowId] = c.ExpArrayIndex;
            ClassAbbrev[c.RowId] = c.Abbreviation.ExtractText();
        }
        // Combat = Disciples of War (1) and Magic (2), without limited jobs (Blue Mage), which society quests exclude.
        foreach (var g in rows.Where(c => c.ExpArrayIndex >= 0 && c.ClassJobCategory.RowId is 30 or 31 && !c.IsLimitedJob)
                     .GroupBy(c => c.ExpArrayIndex))
        {
            // Name it by its job(s) (PLD; SMN/SCH share Arcanist's level), or the class if it has no job (none today).
            var jobs = g.Where(c => c.JobIndex > 0).OrderBy(c => c.RowId).ToList();
            var named = jobs.Count > 0 ? jobs : g.ToList();
            // A shared level takes its most preferred role (SMN/SCH counts as a caster).
            CombatClasses.Add(new CombatClass(g.Key, named[0].RowId,
                string.Join("/", named.Select(c => c.Abbreviation.ExtractText())),
                string.Join(" / ", named.Select(c => Title(c.Name.ExtractText()))),
                named.Select(RoleOf).Min()));
        }
        CombatClasses.Sort((a, b) => a.ClassJobId.CompareTo(b.ClassJobId));

        foreach (var c in rows.Where(c => c.ExpArrayIndex >= 0 && c.ClassJobCategory.RowId is 32 or 33).OrderBy(c => c.RowId))
            (c.ClassJobCategory.RowId == 33 ? Crafters : Gatherers).Add(
                new CombatClass(c.ExpArrayIndex, c.RowId, c.Abbreviation.ExtractText(), Title(c.Name.ExtractText())));
    }

    /// <summary>ClassJob.Role: 1 tank, 2 melee, 3 ranged (split by Disciples of Magic, category 31), 4 healer.</summary>
    private static CombatRole RoleOf(ClassJob c) => c.Role switch
    {
        1 => CombatRole.Tank,
        2 => CombatRole.Melee,
        3 => c.ClassJobCategory.RowId == 31 ? CombatRole.MagicalRanged : CombatRole.PhysicalRanged,
        4 => CombatRole.Healer,
        _ => CombatRole.Other,
    };

    /// <summary>Level cap for the expansions a character owns (PlayerState.MaxExpansion: 0 ARR = 50 … 5 Dawntrail = 100).</summary>
    public static int LevelCapFor(int maxExpansion) => 50 + 10 * maxExpansion;

    /// <summary>
    /// Estimated XP for one daily quest at a class level: ScaledQuestXP × QuestExpModifier × ExpFactor / 100,
    /// at the class level clamped to the society's band (the quest XP stops scaling at LevelMax).
    /// The usual community formula; unverified in game.
    /// </summary>
    public int EstimatedXp(Society s, int classLevel)
    {
        var lvl = s.LevelMax > 0 ? Math.Clamp(classLevel, s.QuestLevel, s.LevelMax) : s.QuestLevel;
        return grow.TryGetValue(lvl, out var g) ? (int)((long)g.ScaledQuestXP * g.QuestExpModifier * s.ExpFactor / 100) : 0;
    }

    /// <summary>Estimated share of the class's current level one quest gives (call only below the level cap).</summary>
    public double XpShare(Society s, int classLevel) =>
        grow.TryGetValue(classLevel, out var g) && g.ExpToNext > 0 ? (double)EstimatedXp(s, classLevel) / g.ExpToNext : 0;

    /// <summary>XP needed for a level, for showing "of level" shares.</summary>
    public int ExpToNext(int level) => grow.TryGetValue(level, out var g) ? g.ExpToNext : 0;

    private static SocietyKind KindOf(ClassJobCategory? cat)
    {
        if (cat is not { } c)
            return SocietyKind.Combat;
        var hand = c.CRP || c.CUL;
        var land = c.MIN || c.FSH;
        return hand && land ? SocietyKind.CraftingGathering : hand ? SocietyKind.Crafting : land ? SocietyKind.Gathering : SocietyKind.Combat;
    }

    /// <summary>Reputation per daily quest at a rank: the pool for that rank, or the highest pool below it.</summary>
    public int RepAt(uint society, int rank)
    {
        if (!RepPerQuest.TryGetValue(society, out var pools) || pools.Count == 0)
            return 0;
        // Sorted by rank. Called for every simulated quest, so no LINQ.
        int? first = null;
        var rep = 0;
        foreach (var (from, value) in pools)
        {
            first ??= value;
            if (from > rank)
                break;
            rep = value;
        }
        return rep > 0 ? rep : first ?? 0;
    }

    /// <summary>The rank a society's dailies start at (many begin at Friendly), for estimating one that isn't unlocked yet.</summary>
    public int StartRank(uint society) =>
        RepPerQuest.TryGetValue(society, out var pools) && pools.Count > 0 ? Math.Max(1, pools.Keys.First()) : 1;

    /// <summary>Daily quests still needed to reach max rank (rank-up quests not counted). Null when maxed, locked or unknown.</summary>
    public int? QuestsToMax(Society s, int rank, int reputation, int needed)
    {
        if (rank <= 0 || rank >= s.MaxRank)
            return null;
        // The game's "needed" is for the starting rank only; later ranks use the table (compare with the start,
        // not the loop's rank, which moves: that bug made every later rank need as little as the first until 2026-12-13).
        var start = rank;
        int Need(int r) => r == start && needed > 0 ? needed : RankRequired.GetValueOrDefault(r);
        var quests = 0;
        var rep = reputation;
        for (var guard = 0; guard < 5000 && rank < s.MaxRank; guard++)
        {
            if (Need(rank) <= 0)
                return null;
            if (rep >= Need(rank))
            {
                rank++;
                rep = 0;
                continue;
            }
            var gain = RepAt(s.Id, rank);
            if (gain <= 0)
                return null;
            rep += gain;
            quests++;
        }
        return rank >= s.MaxRank ? quests : null;
    }

    /// <summary>
    /// Days of dailies (today counts as day 1 while it still has quests) until the society's max rank,
    /// at 3 quests a day, doing each rank-up quest the day it opens (which unlocks 3 bonus quests that day).
    /// Uses the live bar for the current rank and RequiredReputation after that. Null when maxed or locked.
    /// </summary>
    public int? DaysToMax(Society s, int rank, int reputation, int needed, int doneToday, int rankUpsToday = 0)
    {
        if (rank <= 0 || rank >= s.MaxRank)
            return null;
        var start = rank;
        int Need(int r) => r == start && needed > 0 ? needed : RankRequired.GetValueOrDefault(r);
        var days = 0;
        var quota = Math.Max(0, QuestsPerSocietyPerDay * (1 + rankUpsToday) - doneToday);
        var rep = reputation;
        for (var guard = 0; guard < 1000 && rank < s.MaxRank; guard++)
        {
            if (Need(rank) <= 0)
                return null;
            if (rep >= Need(rank))
            {
                rank++;
                rep = 0;
                if (rank < s.MaxRank)
                    quota += QuestsPerSocietyPerDay; // rank-up quest done: 3 bonus quests today (none at max rank)
                continue;
            }
            if (quota == 0)
            {
                days++;
                quota = QuestsPerSocietyPerDay;
                continue;
            }
            var gain = RepAt(s.Id, rank);
            if (gain <= 0)
                return null;
            rep += gain;
            quota--;
        }
        if (rank < s.MaxRank)
            return null;
        // Count today if it was used at all (quota was available at the start).
        return days + (doneToday < QuestsPerSocietyPerDay * (1 + rankUpsToday) ? 1 : 0);
    }

    public string RankName(int rank) => RankNames.TryGetValue(rank, out var n) ? n : rank == 0 ? "Locked" : $"Rank {rank}";

    /// <summary>World position → in-game map coordinate (the numbers the map shows, 1.0–42.0).</summary>
    public static float ToMapCoord(float raw, short offset, ushort sizeFactor) =>
        // Dalamud's MapUtil is the game's own conversion (found in the client); the older 41/c formula this replaced
        // differed by up to 0.045 and showed a different tenth on 17% of coordinates (arch review 2026-12-12).
        Dalamud.Utility.MapUtil.ConvertWorldCoordXZToMapCoord(raw, sizeFactor, offset);

    /// <summary>Quest names can start with an icon glyph (private-use character); drop it.</summary>
    public static string CleanName(string s) => new string(s.Where(c => c is < '\uE000' or > '\uF8FF').ToArray()).Trim();

    private static string Title(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
