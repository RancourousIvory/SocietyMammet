using System;
using System.Collections.Generic;
using System.Linq;

namespace SocietyMammet;

/// <summary>What the plan optimises for (a setting, added 2026-12-12).</summary>
public enum PlanMode
{
    /// <summary>XP societies for combat leveling first, then reputation-only societies newest first.</summary>
    Leveling,
    /// <summary>Every unlocked society below max rank, ordered so all of them reach max rank soonest.</summary>
    Reputation,
}

/// <summary>Why a society is in today's plan.</summary>
public enum PlanTier
{
    /// <summary>A combat society with a class in its XP band: XP first, reputation ignored.</summary>
    Xp,
    /// <summary>Reputation-only societies below max rank (crafting, gathering, low-XP combat), newest expansion first.</summary>
    CraftGather,
    /// <summary>XP combat societies no class can level from right now (reputation or currency only).</summary>
    Combat,
    /// <summary>Reputation mode: locked societies, longest to max rank first, with the next quest toward unlocking them.</summary>
    Unlock,
}

/// <summary>One society in today's plan.</summary>
public sealed record PlanRow(
    Society Society, PlanTier Tier, int Done, int Accepted, int ToTake,
    CombatClass? Class, int ClassLevel, double XpShare, int XpEach, string Note,
    XpSource XpSource = XpSource.Estimate,
    int? DaysToMax = null,   // reputation-only societies: days of dailies to max rank
    int? DaysOutOfBand = null, // XP societies: days of this society's dailies until the class levels out of its band
    int BandExitLevel = 0,     // the level that ends it (LevelMax + 1, or the level cap)
    bool RankUpToday = false,  // Reputation mode: ranks up today (rank-up quest, then 3 bonus quests)
    UnlockStep? Unlock = null, // Unlock rows: the next quest toward unlocking the society
    bool Latest = false)       // "latest expansion first" setting: a society of the newest expansion, planned before the rest
{
    public int Left => ToTake + Accepted;
    public bool Finished => Left == 0 && !RankUpToday && Tier != PlanTier.Unlock;
}

/// <summary>Everything the planner needs, as plain values, so the harness can run it without the game.</summary>
public sealed record PlanInput(
    int Allowances,
    Func<uint, SocietyState?> State,
    Func<int, int> LevelOf,   // by ExpArrayIndex
    int LevelCap,
    bool FillWithCombat = true,
    XpTable? Xp = null,    // recorded XP; null = formula only
    Func<int, int>? ExpOf = null,   // XP into the current level, by ExpArrayIndex; null = 0
    PlanMode Mode = PlanMode.Leveling,
    bool LatestFirst = false,
    bool Align = true,           // Reputation mode: 3-a-day alignment (strategy switch for the harness's simulation)
    bool RankUpNeedsSix = false, // Reputation mode: a rank-up day needs all 6 or waits (the v0.1.1.4 rule)
    bool AlignLookahead = true);  // Reputation mode: align only while the rank-up day fits in 12  // the newest expansion's societies below max rank go first, whatever the mode

/// <summary>AllMaxDays (Reputation mode): estimated days until every unlocked society is at max rank.</summary>
public sealed record Plan(List<PlanRow> Rows, int Unplanned, List<PlanRow> Blocked, PlanMode Mode = PlanMode.Leveling,
    int? AllMaxDays = null, int SocietiesLeft = 0);

/// <summary>
/// Today's allied society plan:
/// 1. XP combat societies (Pixies onward, <see cref="Society.GivesXp"/>) where a combat class is inside the quests' XP band,
///    highest-level society first, each with a combat class inside that band: the first role that has one
///    (magical ranged, physical ranged, melee, healer, tank), its highest level within that role.
/// 2. Allowances left over go to reputation-only societies below max rank (crafting, gathering, and the older
///    low-XP combat ones), newest expansion first; they stop at max rank.
/// 3. Then (optional) XP combat societies nobody can level from right now, ranking-up ones first.
/// </summary>
public static class Planner
{
    public static Plan Build(SocietyData data, PlanInput input) =>
        input.Mode == PlanMode.Reputation ? BuildReputation(data, input) : BuildLeveling(data, input);

    /// <summary>The newest expansion with societies (Dawntrail today).</summary>
    public static int LatestExpansion(SocietyData data) => data.Societies.Count == 0 ? -1 : data.Societies.Max(s => s.Expansion);

    private static Plan BuildLeveling(SocietyData data, PlanInput input)
    {
        var budget = input.Allowances;
        var rows = new List<PlanRow>();
        var blocked = new List<PlanRow>();
        var used = new HashSet<uint>();
        var latest = LatestExpansion(data);
        // Latest expansion first (2026-12-20): its societies below max rank go before everything else, XP or not,
        // so in XP mode all three Dawntrail societies are done and the fourth slot goes to the best XP society left.
        bool First(Society s, SocietyState st) => input.LatestFirst && s.Expansion == latest && st.Rank < s.MaxRank;

        // Rows say how many quests they want; allowances are handed out at the end, in plan order.
        int Take(int open) => open;

        var unlocked = data.Societies
            .Select(s => (S: s, St: input.State(s.Id)))
            .Where(x => x.St is { Unlocked: true })
            .Select(x => (x.S, St: x.St!))
            .ToList();

        // 1. XP: every XP combat society whose band holds a combat class below the level cap.
        var table = input.Xp ?? new XpTable(data, []);
        double Share(Society s, int lvl) => data.ExpToNext(lvl) is > 0 and var need ? (double)table.Xp(s, lvl).Xp / need : 0;

        var xp = new List<(Society S, SocietyState St, CombatClass C, int Lvl, double Share)>();
        foreach (var (s, st) in unlocked.Where(x => x.S.GivesXp))
        {
            var best = data.CombatClasses
                .Select(c => (C: c, Lvl: input.LevelOf(c.ExpArrayIndex)))
                .Where(c => c.Lvl >= s.QuestLevel && c.Lvl <= s.LevelMax && c.Lvl < input.LevelCap)
                .Select(c => (c.C, c.Lvl, Share: Share(s, c.Lvl)))
                // Order (2026-11-23): caster, then physical ranged, melee, healer, tank; highest level within a role.
                .OrderBy(c => c.C.Role).ThenByDescending(c => c.Lvl)
                .FirstOrDefault();
            if (best.C != null)
                xp.Add((s, st, best.C, best.Lvl, best.Share));
        }
        // Highest-level societies first (Pelupelu before Arkasodara before Pixies…); they also get allowances first.
        foreach (var (s, st, c, lvl, share) in xp.OrderByDescending(x => x.S.QuestLevel).ThenByDescending(x => x.Share))
        {
            used.Add(s.Id);
            var note = st.Rank >= s.MaxRank ? "max rank: XP only" : BarFull(st) ? "bar full: XP only until the rank-up quest" : "";
            var (each, source) = table.Xp(s, lvl);
            var exit = Math.Min(s.LevelMax + 1, input.LevelCap);
            var days = DaysOutOfBand(data, table, s, lvl, input.ExpOf?.Invoke(c.ExpArrayIndex) ?? 0, exit, st.Done);
            rows.Add(new PlanRow(s, PlanTier.Xp, st.Done, st.Accepted, Take(Open(st)), c, lvl, share, each, note, source,
                DaysOutOfBand: days, BandExitLevel: exit, Latest: First(s, st)));
        }

        // 2. Reputation-only below max rank, newest expansion first; within one, closest to the next rank first.
        var crafts = unlocked
            .Where(x => x.S.StopsAtMax && x.St.Rank < x.S.MaxRank)
            .OrderByDescending(x => x.S.Expansion)
            .ThenByDescending(x => x.St.Needed > 0 ? (double)x.St.Reputation / x.St.Needed : 0)
            .ThenBy(x => x.S.Id);
        foreach (var (s, st) in crafts)
        {
            used.Add(s.Id);
            var days = data.DaysToMax(s, st.Rank, st.Reputation, st.Needed, st.Done, st.RankUpsToday);
            var rank = st.Rank;
            var pool = s.Kind switch
            {
                SocietyKind.Crafting => data.Crafters,
                SocietyKind.Gathering => data.Gatherers,
                SocietyKind.Combat => data.CombatClasses,
                _ => data.Crafters.Concat(data.Gatherers).ToList(),
            };
            var able = pool.Select(c => (C: c, Lvl: input.LevelOf(c.ExpArrayIndex))).Where(c => c.Lvl >= s.QuestLevelAt(rank)).ToList();
            if (able.Count == 0)
            {
                blocked.Add(new PlanRow(s, PlanTier.CraftGather, st.Done, st.Accepted, 0, null, 0, 0, 0,
                    $"needs a Lv {s.QuestLevelAt(st.Rank)} {(s.Kind == SocietyKind.Gathering ? "gatherer" : s.Kind == SocietyKind.Crafting ? "crafter" : s.Kind == SocietyKind.Combat ? "combat class" : "crafter or gatherer")}", DaysToMax: days));
                continue;
            }
            if (BarFull(st))
            {
                blocked.Add(new PlanRow(s, PlanTier.CraftGather, st.Done, st.Accepted, 0, null, 0, 0, 0, "rank-up quest waiting", DaysToMax: days, Latest: First(s, st)));
                if (st.Accepted > 0 || st.Done > 0)
                    rows.Add(blocked[^1]);
                continue;
            }
            // Lowest class that still levels (the XP isn't wasted), else the highest.
            var pick = able.Where(c => c.Lvl < input.LevelCap).OrderBy(c => c.Lvl).Select(c => ((CombatClass, int)?)(c.C, c.Lvl)).FirstOrDefault()
                       ?? able.OrderByDescending(c => c.Lvl).Select(c => (c.C, c.Lvl)).First();
            rows.Add(new PlanRow(s, PlanTier.CraftGather, st.Done, st.Accepted, Take(Open(st)), pick.Item1, pick.Item2, 0, 0, "", DaysToMax: days, Latest: First(s, st)));
        }

        // 3. XP combat societies no class levels from right now: still ranking up first (newest expansion first), then maxed (currency).
        foreach (var (s, st) in unlocked
                     .Where(x => x.S.GivesXp && !used.Contains(x.S.Id))
                     .OrderBy(x => x.St.Rank >= x.S.MaxRank || BarFull(x.St) ? 1 : 0)
                     .ThenByDescending(x => x.S.Expansion).ThenBy(x => x.S.Id))
        {
            var note = st.Rank >= s.MaxRank ? "max rank: currency only" : BarFull(st) ? "rank-up quest waiting" : "reputation";
            var take = input.FillWithCombat || First(s, st) ? Take(Open(st)) : 0;
            rows.Add(new PlanRow(s, PlanTier.Combat, st.Done, st.Accepted, take, null, 0, 0, 0, note, Latest: First(s, st)));
        }

        // Latest expansion first, the rest in the order above; then hand out the allowances in that order.
        rows = rows.OrderBy(r => r.Latest ? 0 : 1).ToList();
        rows = rows.Select(r =>
        {
            var n = Math.Min(r.ToTake, budget);
            budget -= n;
            return r with { ToTake = n };
        }).ToList();

        // Keep what has work today or was done today; the rest is noise in the widget.
        rows = rows.Where(r => r.ToTake > 0 || r.Accepted > 0 || r.Done > 0).ToList();
        return new Plan(rows, budget, blocked);
    }

    /// <summary>
    /// Reputation mode: every unlocked society below max rank (combat included), most days to max rank first.
    /// Goal (2026-12-12): every society maxed on the earliest day. 12 allowances a day, at most 3 per society,
    /// so no plan beats max(quests left / 12, longest society's days); doing the longest first keeps four societies
    /// going (no idle slots) as long as possible, which reaches that bound. Fewest-first leaves the long ones alone
    /// at the end with slots idle (e.g. four 4-day + two 8-day societies: 8 days vs 12).
    /// Combat societies take a class that also gets XP from them when there is one (same role order as Leveling).
    /// </summary>
    private static Plan BuildReputation(SocietyData data, PlanInput input)
    {
        var budget = input.Allowances;
        var rows = new List<PlanRow>();
        var blocked = new List<PlanRow>();
        int Take(int open)
        {
            var n = Math.Min(open, budget);
            budget -= n;
            return n;
        }

        var latest = LatestExpansion(data);
        bool First(Society s) => input.LatestFirst && s.Expansion == latest;
        var left = data.Societies
            .Select(s => (S: s, St: input.State(s.Id)))
            .Where(x => x.St is { Unlocked: true } && x.St.Rank < x.S.MaxRank)
            .Select(x => (x.S, St: x.St!,
                Days: data.DaysToMax(x.S, x.St!.Rank, x.St.Reputation, x.St.Needed, x.St.Done, x.St.RankUpsToday),
                Quests: data.QuestsToMax(x.S, x.St.Rank, x.St.Reputation, x.St.Needed),
                RankUp: RankUpToday(data, x.S, x.St)))
            // Rank-up days first: that society can take 6 quests today (3, the rank-up quest, 3 bonus), and the bonus
            // 3 only exist today. A full bar (rank-up quest ready) before one that fills with today's quests.
            // Then most days to max rank first, so the last society finishes soonest.
            // Latest expansion first (setting), ahead of rank-up days elsewhere.
            .OrderBy(x => First(x.S) ? 0 : 1)
            // Bonus quests from a rank-up earlier today exist only today (2026-12-23: Pelupelu ranked up after 3 quests
            // and its 3 bonus quests lost out to Yok Huy), so they go with the rank-up days.
            .ThenBy(x => x.RankUp switch
            {
                RankUp.Ready => 0,
                _ when BonusLeft(x.St) => 0,
                RankUp.Today => 1,
                RankUp.ToMax => 2,
                _ => 3,
            })
            .ThenByDescending(x => x.Days ?? -1)
            .ThenByDescending(x => x.Quests ?? -1)
            .ThenByDescending(x => x.S.Expansion)
            .ThenBy(x => x.S.Id)
            .ToList();

        // Lookahead (2026-12-29): the day each society's bar should fill at 3 a day (0 = today) and what that rank-up day
        // costs: the quests that fill the bar plus 3 bonus. Aligning a society to 3 a day makes its rank-up day cost 6,
        // so it's only done when that day still fits in 12 allowances (three aligned rank-ups on one day would need 18).
        var dayCost = new Dictionary<int, int>();
        var forecast = new Dictionary<uint, (int Day, int Cost)>();
        foreach (var (s, st, _, _, rankUp) in left)
        {
            if (rankUp == RankUp.ToMax || st.Needed <= 0 || st.Rank + 1 >= s.MaxRank)
                continue;
            var f = QuestsToFill(data, s, st);
            if (f == int.MaxValue)
                continue;
            var cap0 = st.Accepted + Open(st);
            var (day, cost) = rankUp == RankUp.Ready ? (0, SocietyData.QuestsPerSocietyPerDay)
                : f <= cap0 ? (0, Math.Max(0, f - st.Accepted) + SocietyData.QuestsPerSocietyPerDay)
                : ((f - cap0 + 2) / 3, f - cap0 - 3 * ((f - cap0 + 2) / 3 - 1) + SocietyData.QuestsPerSocietyPerDay);
            forecast[s.Id] = (day, cost);
            dayCost[day] = dayCost.GetValueOrDefault(day) + cost;
        }

        var extras = new List<(int Index, int More)>();
        var realigned = new List<(int Index, SocietyState St)>();
        var deferred = new List<(int Index, Society S, SocietyState St, CombatClass C, int Lvl, int? Days, string XpToo, string Next)>();
        foreach (var (s, st, days, _, rankUp) in left)
        {
            var pick = RepClass(data, input, s, st.Rank);
            if (pick == null)
            {
                blocked.Add(new PlanRow(s, PlanTier.CraftGather, st.Done, st.Accepted, 0, null, 0, 0, 0,
                    $"needs a Lv {s.QuestLevelAt(st.Rank)} {ClassNoun(s.Kind)}", DaysToMax: days, Latest: First(s)));
                continue;
            }
            var (c, lvl) = pick.Value;
            var xpToo = s.GivesXp && lvl >= s.QuestLevel && lvl <= s.LevelMax && lvl < input.LevelCap ? " · XP too" : "";
            var next = data.RankName(st.Rank + 1);
            var full = Open(st) + SocietyData.QuestsPerSocietyPerDay; // today's quests plus the 3 the rank-up quest opens
            var fill = QuestsToFill(data, s, st);
            // Rank up as early as possible (2026-12-29): a rank-up day needs the quests that fill the bar plus the 3
            // bonus quests the rank-up opens (1 + 3 when the bar fills on the first quest), not all 6. The rest of the
            // day's quests are ordinary ones and only get allowances after every other society has had its share.
            var need = rankUp switch
            {
                RankUp.Ready or RankUp.Today when input.RankUpNeedsSix => full,
                RankUp.Ready => Math.Min(full, SocietyData.QuestsPerSocietyPerDay),
                RankUp.Today => Math.Min(full, Math.Max(0, fill - st.Accepted) + SocietyData.QuestsPerSocietyPerDay),
                _ => 0,
            };
            // A rank-up day's 3 bonus quests exist only that day. When the allowances left can't take all of them
            // (2026-12-22: Vanu Vanu got the last 3 after the Dawntrail societies), leave the rank-up for a day with
            // room: a full bar waits, and the allowances go to the societies below. If nobody else uses them, the
            // society gets them back after the loop.
            if (rankUp == RankUp.Ready && budget < need)
            {
                deferred.Add((rows.Count, s, st, c, lvl, days, xpToo, next));
                rows.Add(new PlanRow(s, PlanTier.CraftGather, st.Done, st.Accepted, 0, c, lvl, 0, 0,
                    $"bar full: rank-up quest to {next} waits for a day with {need} allowances free (3 bonus quests that day)",
                    DaysToMax: days, Latest: First(s)));
                continue;
            }
            // 3-a-day cycle (2026-12-27): when a bar takes a number of quests that isn't a whole number of 3-quest days
            // (510 / 60 = 9 is, 990 / 50 = 20 isn't), do fewer today so that from tomorrow every day is 3 and the bar
            // fills on a day's 3rd quest: accept 3, turn in 3, rank-up quest, 3 bonus. Not before the rank-up to max
            // rank (it opens no bonus). The allowances saved go to the societies below, or back here if nobody needs them.
            var aligned = Open(st);
            if (input.Align && rankUp == RankUp.None && !BonusLeft(st) && st.Rank + 1 < s.MaxRank && st.Needed > 0 && fill > 0 && fill != int.MaxValue)
            {
                var a = AlignedTake(fill, st);
                if (a < aligned && forecast.TryGetValue(s.Id, out var fc))
                {
                    // Aligned, the bar fills on the 3rd quest of its rank-up day (same day): 6 that day instead of fc.Cost.
                    var day = (fill - st.Accepted - a) / SocietyData.QuestsPerSocietyPerDay;
                    var after = dayCost.GetValueOrDefault(day) - (day == fc.Day ? fc.Cost : 0) + 2 * SocietyData.QuestsPerSocietyPerDay;
                    if (after <= SocietyData.AllowancesPerDay || !input.AlignLookahead)
                    {
                        aligned = a;
                        if (day == fc.Day)
                            dayCost[day] = after;
                    }
                }
            }
            var take = Take(rankUp switch
            {
                RankUp.Ready => need,
                // Fill quests + 3 bonus if they fit; otherwise just fill the bar (no more: rep past a full bar is lost)
                // and do the rank-up quest on a later day.
                RankUp.Today => budget >= need ? need : Math.Min(Open(st), Math.Max(0, fill - st.Accepted)),
                // Bar full at the rank below max: only the rank-up quest is left, and max rank opens no bonus.
                RankUp.ToMax => 0,
                _ => aligned,
            });
            if (aligned < Open(st))
                realigned.Add((rows.Count, st));
            // The notes say what the allowances left can actually do.
            var today = rankUp;
            var waits = false;
            if (rankUp == RankUp.Today && take + st.Accepted < fill)
                today = RankUp.None; // not enough allowances left to fill the bar today
            else if (rankUp == RankUp.Today && take < need)
            {
                today = RankUp.None; // fills the bar, but no room for the bonus: rank-up quest another day
                waits = true;
            }
            var note = today switch
            {
                RankUp.Ready => ReadyNote(next, take + st.Accepted),
                RankUp.Today => $"rank-up day: {fill} quest{(fill == 1 ? "" : "s")}, rank-up quest to {next}, then 3 bonus",
                RankUp.ToMax => $"rank-up quest to {next}: no more dailies needed",
                _ => waits ? $"fills the bar: rank-up quest to {next} on a day with 3 allowances free after it"
                    : BonusLeft(st) ? "bonus quests from today's rank-up: today only"
                    : aligned < Open(st) ? CycleNote(aligned + st.Accepted) : "",
            };
            if (today is RankUp.Ready or RankUp.Today && full > take)
                extras.Add((rows.Count, full - take));
            rows.Add(new PlanRow(s, PlanTier.CraftGather, st.Done, st.Accepted, take, c, lvl, 0, 0, (note + xpToo).TrimStart(' ', '·'),
                DaysToMax: days, RankUpToday: today != RankUp.None, Latest: First(s)));
        }
        // Rank-up days' ordinary quests (the rest of the day's 6), with whatever every other society left over.
        foreach (var (index, more) in extras)
        {
            if (budget == 0)
                break;
            var r = rows[index];
            var n = Take(more);
            if (n > 0)
                rows[index] = r with { ToTake = r.ToTake + n, Note = r.Note.Replace(", then 3 bonus", $", then {3 + n} more").Replace($"then {r.ToTake + r.Accepted} quest", $"then {r.ToTake + n + r.Accepted} quest") };
        }
        // Realigned societies: allowances nobody below used go back to them (an unused allowance is worse than a day out of step).
        foreach (var (index, rst) in realigned)
        {
            if (budget == 0)
                break;
            var r = rows[index];
            var more = Take(Open(rst) - r.ToTake);
            if (more > 0)
                rows[index] = r with { ToTake = r.ToTake + more, Note = r.Note.Replace(CycleNote(r.ToTake + rst.Accepted), "").Trim(' ', '·') };
        }
        // Deferred rank-ups: allowances nobody below used go back to them, in plan order.
        foreach (var d in deferred)
        {
            if (budget == 0)
            {
                blocked.Add(rows[d.Index]);
                continue;
            }
            var take = Take(Open(d.St) + SocietyData.QuestsPerSocietyPerDay);
            rows[d.Index] = rows[d.Index] with { ToTake = take, RankUpToday = true, Note = (ReadyNote(d.Next, take + d.St.Accepted) + d.XpToo).TrimStart(' ', '·') };
        }
        rows = rows.Where(r => r.ToTake > 0 || r.Accepted > 0 || r.Done > 0 || r.RankUpToday).ToList();

        // Locked societies: unlocking the longest ones first starts their clocks soonest. They take no allowances
        // (unlock quests aren't dailies); once unlocked they join the plan above on the next read.
        var locked = data.Societies
            .Select(s => (S: s, St: input.State(s.Id)))
            .Where(x => x.St is { Unlocked: false, Unlock: not null })
            .Select(x => (x.S, Step: x.St!.Unlock!,
                Days: data.DaysToMax(x.S, data.StartRank(x.S.Id), 0, 0, 0),
                Quests: data.QuestsToMax(x.S, data.StartRank(x.S.Id), 0, 0)))
            .OrderBy(x => x.Step.MainScenario ? 1 : 0)
            .ThenBy(x => First(x.S) ? 0 : 1)
            .ThenByDescending(x => x.Days ?? -1)
            .ThenByDescending(x => x.S.Expansion)
            .ToList();
        rows.InsertRange(0, locked.Select(x => new PlanRow(x.S, PlanTier.Unlock, 0, 0, 0, null, 0, 0, 0, UnlockNote(x.Step),
            DaysToMax: x.Days, Unlock: x.Step)));

        // Days until the last one is done: the longest single society (3 a day), or all the quests left at 12 a day,
        // whichever is longer. Assumes every day's allowances go to societies (rank-up bonus quests ignored).
        // Locked societies count as if unlocked today.
        var all = left.Where(x => x.Days != null && x.Quests != null).Select(x => (x.Days, x.Quests))
            .Concat(locked.Where(x => x.Days != null && x.Quests != null).Select(x => (x.Days, x.Quests))).ToList();
        int? allMax = all.Count == 0 ? null : Math.Max(all.Max(x => x.Days!.Value),
            (int)Math.Ceiling((all.Sum(x => x.Quests!.Value) + Math.Max(0, SocietyData.AllowancesPerDay - input.Allowances))
                              / (double)SocietyData.AllowancesPerDay));
        return new Plan(rows, budget, blocked, PlanMode.Reputation, allMax, left.Count + locked.Count);
    }

    /// <summary>
    /// Quests to take today (beyond those already accepted) so that the quests left to fill the bar afterwards are a
    /// whole number of 3-quest days: the most that does it within today's quests, else none.
    /// </summary>
    public static int AlignedTake(int fill, SocietyState st)
    {
        var most = st.Accepted + Open(st);
        for (var x = Math.Min(most, fill); x >= st.Accepted; x--)
            if ((fill - x) % SocietyData.QuestsPerSocietyPerDay == 0)
                return x - st.Accepted;
        return 0;
    }

    private static string CycleNote(int today) =>
        $"{today} today to get on a 3-a-day cycle (the bar then fills on a day's 3rd quest)";

    private static string ReadyNote(string next, int quests) =>
        $"rank-up quest to {next} first" + (quests > 0 ? $", then {quests} quest{(quests == 1 ? "" : "s")}" : "");

    /// <summary>"unlock: Hippos Born to Run (Lv 80)", "next: A Budding Adventure (Lv 80) · in journal", "main scenario: Endwalker".</summary>
    public static string UnlockNote(UnlockStep step) =>
        step.MainScenario ? $"main scenario first: {step.Quest.Name}"
        : (step.IsUnlockQuest ? "unlock quest: " : "next: ") + $"{step.Quest.Name} (Lv {step.Quest.Level})" + (step.Accepted ? " · in journal" : "");

    private enum RankUp { None, Ready, Today, ToMax }

    /// <summary>
    /// Whether this society ranks up today: Ready (bar full now), Today (the quests left today fill it),
    /// ToMax (bar full and the next rank is max: no bonus quests), or None.
    /// </summary>
    private static RankUp RankUpToday(SocietyData data, Society s, SocietyState st)
    {
        if (st.Needed <= 0 || st.Rank >= s.MaxRank)
            return RankUp.None;
        if (BarFull(st))
            return st.Rank + 1 >= s.MaxRank ? RankUp.ToMax : RankUp.Ready;
        // Reaching max rank from today's quests opens no bonus, so it's an ordinary day for planning.
        return st.Rank + 1 < s.MaxRank && QuestsToFill(data, s, st) <= Open(st) + st.Accepted ? RankUp.Today : RankUp.None;
    }

    /// <summary>Daily quests until the bar is full at the current rank.</summary>
    private static int QuestsToFill(SocietyData data, Society s, SocietyState st)
    {
        var gain = data.RepAt(s.Id, st.Rank);
        return gain <= 0 ? int.MaxValue : (int)Math.Ceiling(Math.Max(0, st.Needed - st.Reputation) / (double)gain);
    }

    /// <summary>Class for a society in Reputation mode: a combat class in the XP band if any (role order), else as Leveling.</summary>
    private static (CombatClass C, int Lvl)? RepClass(SocietyData data, PlanInput input, Society s, int rank)
    {
        var pool = s.Kind switch
        {
            SocietyKind.Crafting => data.Crafters,
            SocietyKind.Gathering => data.Gatherers,
            SocietyKind.Combat => data.CombatClasses,
            _ => data.Crafters.Concat(data.Gatherers).ToList(),
        };
        var able = pool.Select(c => (C: c, Lvl: input.LevelOf(c.ExpArrayIndex))).Where(c => c.Lvl >= s.QuestLevelAt(rank)).ToList();
        if (able.Count == 0)
            return null;
        if (s.GivesXp && able.Where(c => c.Lvl <= s.LevelMax && c.Lvl < input.LevelCap)
                .OrderBy(c => c.C.Role).ThenByDescending(c => c.Lvl).FirstOrDefault() is { C: not null } inBand)
            return inBand;
        return able.Where(c => c.Lvl < input.LevelCap).OrderBy(c => c.Lvl).Select(c => ((CombatClass, int)?)(c.C, c.Lvl)).FirstOrDefault()
               ?? able.OrderByDescending(c => c.Lvl).Select(c => (c.C, c.Lvl)).First();
    }

    private static string ClassNoun(SocietyKind k) => k switch
    {
        SocietyKind.Gathering => "gatherer",
        SocietyKind.Crafting => "crafter",
        SocietyKind.Combat => "combat class",
        _ => "crafter or gatherer",
    };

    /// <summary>
    /// Days of this society's dailies (3 a day; today counts as day 1 while it still has quests) until a class at
    /// <paramref name="level"/> with <paramref name="exp"/> into it reaches <paramref name="exitLevel"/>, at the planned
    /// XP per quest for each level on the way. XP from anything else isn't counted. Null if it can't be worked out.
    /// </summary>
    public static int? DaysOutOfBand(SocietyData data, XpTable table, Society s, int level, int exp, int exitLevel, int doneToday)
    {
        if (level >= exitLevel)
            return null;
        var quota = Math.Max(0, SocietyData.QuestsPerSocietyPerDay - doneToday);
        var days = quota > 0 ? 1 : 0;
        long xp = exp;
        for (var guard = 0; guard < 10_000 && level < exitLevel; guard++)
        {
            if (quota == 0)
            {
                days++;
                quota = SocietyData.QuestsPerSocietyPerDay;
            }
            var gain = table.Xp(s, level).Xp;
            if (gain <= 0)
                return null;
            xp += gain;
            quota--;
            while (level < exitLevel && data.ExpToNext(level) is > 0 and var need && xp >= need)
            {
                xp -= need;
                level++;
            }
        }
        return level >= exitLevel ? days : null;
    }

    /// <summary>A rank-up earlier today opened bonus quests that are still open (they vanish at the reset).</summary>
    private static bool BonusLeft(SocietyState st) => st.RankUpsToday > 0 && st.Done + st.Accepted < st.Cap && Open(st) > 0;

    private static int Open(SocietyState st) => Math.Max(0, st.Cap - st.Done - st.Accepted);

    private static bool BarFull(SocietyState st) => st.Needed > 0 && st.Reputation >= st.Needed;
}
