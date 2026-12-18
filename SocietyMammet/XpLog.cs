using System;
using System.Collections.Generic;
using System.Linq;

namespace SocietyMammet;

/// <summary>One recorded turn-in: the XP the class actually got for a society daily quest.</summary>
[Serializable]
public class XpSample
{
    public uint Society;
    public ushort QuestId;
    public uint ClassJob;
    public int ClassLevel;
    public int Xp;

    /// <summary>What the formula estimated for the same quest and level, to compare.</summary>
    public int Estimate;
    public DateTime At;
}

/// <summary>Where a planned XP number comes from.</summary>
public enum XpSource
{
    /// <summary>Formula only: nothing recorded for this society yet.</summary>
    Estimate,
    /// <summary>Formula scaled by what turn-ins for this society paid at other levels.</summary>
    Calibrated,
    /// <summary>Recorded at this quest level.</summary>
    Recorded,
}

/// <summary>
/// Watches for society quests turning in and records the XP the current class gained.
/// Takes a "before" snapshot each read; when a quest completes, waits up to a few seconds for the XP to arrive
/// (the quest flag and the XP update can land on different frames), then counts across level-ups.
/// Pure: the plugin feeds it the values GameState read, the harness feeds made-up ones.
/// </summary>
public sealed class XpRecorder
{
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly record struct Snapshot(int ExpIndex, uint ClassJob, int Level, int Exp);

    private sealed class Pending
    {
        public Snapshot Before;
        public List<(ushort QuestId, uint Society)> Quests = new();
        public DateTime Deadline;
    }

    private Snapshot? last;
    private Pending? pending;

    /// <summary>What happened to the last turn-in, for the XP tab.</summary>
    public string Status { get; private set; } = "No society quest turned in since the plugin loaded.";

    /// <summary>Forgets the last class read and any turn-in still waiting, e.g. at logout.</summary>
    public void Reset()
    {
        last = null;
        pending = null;
    }

    public List<XpSample> Update(SocietyData data, DateTime nowUtc, int expIndex, uint classJob, int level, int exp,
        int levelCap, IReadOnlyList<(ushort QuestId, uint Society)> justCompleted)
    {
        var result = new List<XpSample>();
        var now = new Snapshot(expIndex, classJob, level, exp);

        if (justCompleted.Count > 0)
        {
            if (pending == null)
            {
                if (last is not { } before || before.ExpIndex < 0)
                    Status = "Turn-in seen before the first class read; not recorded.";
                else
                    pending = new Pending { Before = before, Deadline = nowUtc + Wait };
            }
            pending?.Quests.AddRange(justCompleted);
        }

        if (pending is { } p)
        {
            var names = string.Join(", ", p.Quests.Select(q => data.ById.TryGetValue(q.Society, out var s) ? s.Name : q.Society.ToString()).Distinct());
            if (expIndex != p.Before.ExpIndex)
            {
                Status = $"{names}: class changed before the XP arrived; not recorded.";
                pending = null;
            }
            else if (p.Before.Level >= levelCap)
            {
                Status = $"{names}: turned in at the level cap; no XP to record.";
                pending = null;
            }
            else if (Gain(data, p.Before, level, exp) is var gained and > 0)
            {
                // Two turn-ins between reads (unlikely) share the gain evenly.
                var each = gained / p.Quests.Count;
                foreach (var (questId, society) in p.Quests)
                {
                    var est = data.ById.TryGetValue(society, out var s) ? data.EstimatedXp(s, p.Before.Level) : 0;
                    result.Add(new XpSample
                    {
                        Society = society, QuestId = questId, ClassJob = p.Before.ClassJob, ClassLevel = p.Before.Level,
                        Xp = each, Estimate = est, At = nowUtc,
                    });
                }
                Status = $"{names}: +{each:N0} XP at Lv {p.Before.Level} at {nowUtc.ToLocalTime():HH:mm}"
                         + (result[0].Estimate > 0 ? $" (estimate {result[0].Estimate:N0})" : "");
                pending = null;
            }
            else if (nowUtc > p.Deadline)
            {
                Status = $"{names}: no XP arrived within {Wait.TotalSeconds:0} s; not recorded.";
                pending = null;
            }
        }

        // Keep the "before" snapshot frozen while waiting, so the gain covers the whole turn-in.
        if (pending == null)
            last = now;
        return result;
    }

    /// <summary>XP gained from a snapshot to now, counting full levels in between.</summary>
    private static int Gain(SocietyData data, Snapshot before, int level, int exp)
    {
        if (level < before.Level)
            return 0;
        if (level == before.Level)
            return exp - before.Exp;
        long total = data.ExpToNext(before.Level) - before.Exp;
        for (var l = before.Level + 1; l < level; l++)
            total += data.ExpToNext(l);
        return (int)Math.Min(int.MaxValue, total + exp);
    }
}

/// <summary>XP per quest for planning: recorded where we have it, calibrated or estimated elsewhere.</summary>
public sealed class XpTable(SocietyData data, IReadOnlyList<XpSample> samples)
{
    // Grouped once: the planner asks for XP at every level on the way out of a band, every second.
    private readonly Dictionary<uint, List<XpSample>> bySociety = samples.Where(x => x.Xp > 0)
        .GroupBy(x => x.Society).ToDictionary(g => g.Key, g => g.ToList());
    private readonly Dictionary<uint, (double Ratio, string From)?> nearestCache = new();
    private readonly Dictionary<(uint Society, int Level), (int Xp, XpSource Source)> xpCache = new();

    /// <summary>The level the quest XP is computed at: the class level clamped to the society's band.</summary>
    public static int QuestLevelFor(Society s, int classLevel) =>
        s.LevelMax > 0 ? Math.Clamp(classLevel, s.QuestLevel, s.LevelMax) : s.QuestLevel;

    public (int Xp, XpSource Source) Xp(Society s, int classLevel)
    {
        // The table is rebuilt whenever a turn-in is recorded, so a worked-out level stays right.
        var lvl = QuestLevelFor(s, classLevel);
        if (!xpCache.TryGetValue((s.Id, lvl), out var known))
            xpCache[(s.Id, lvl)] = known = ComputeXp(s, lvl);
        return known;
    }

    private (int Xp, XpSource Source) ComputeXp(Society s, int lvl)
    {
        var mine = bySociety.TryGetValue(s.Id, out var list) ? list : [];

        var exact = mine.Where(x => QuestLevelFor(s, x.ClassLevel) == lvl).Select(x => (double)x.Xp).ToList();
        if (exact.Count > 0)
            return ((int)Median(exact), XpSource.Recorded);

        var estimate = data.EstimatedXp(s, lvl);
        var ratios = mine.Where(x => x.Estimate > 0).Select(x => (double)x.Xp / x.Estimate).ToList();
        if (ratios.Count > 0 && estimate > 0)
            return ((int)Math.Round(estimate * Median(ratios)), XpSource.Calibrated);

        // Nothing for this society: borrow the ratio of the measured societies from the nearest expansion.
        // The formula's error depends on the expansion (2026-11-22: 5.9× for Pixies and Arkasodara, 2.65× for Kojin,
        // which is why only Pixies onward are XP societies now).
        if (NearestRatio(s) is { } near && estimate > 0)
            return ((int)Math.Round(estimate * near.Ratio), XpSource.Calibrated);

        return (estimate, XpSource.Estimate);
    }

    /// <summary>
    /// Recorded ÷ formula (median) over the measured combat societies closest in expansion to <paramref name="s"/>,
    /// with the names of the societies it came from; null with no combat turn-ins at all.
    /// </summary>
    public (double Ratio, string From)? NearestRatio(Society s)
    {
        if (nearestCache.TryGetValue(s.Id, out var cached))
            return cached;
        return nearestCache[s.Id] = ComputeNearestRatio(s);
    }

    private (double Ratio, string From)? ComputeNearestRatio(Society s)
    {
        var measured = samples
            .Where(x => x.Xp > 0 && x.Estimate > 0 && data.ById.TryGetValue(x.Society, out var o) && o.GivesXp)
            .GroupBy(x => data.ById[x.Society]).ToList();
        if (measured.Count == 0)
            return null;
        var gap = measured.Min(g => Math.Abs(g.Key.Expansion - s.Expansion));
        var nearest = measured.Where(g => Math.Abs(g.Key.Expansion - s.Expansion) == gap).ToList();
        var r = nearest.SelectMany(g => g).Select(x => (double)x.Xp / x.Estimate).ToList();
        return (Median(r), string.Join(", ", nearest.Select(g => g.Key.Name)));
    }

    /// <summary>Recorded XP ÷ formula estimate for a society (median), or null with no samples.</summary>
    public double? Ratio(uint societyId)
    {
        var r = samples.Where(x => x.Society == societyId && x.Xp > 0 && x.Estimate > 0).Select(x => (double)x.Xp / x.Estimate).ToList();
        return r.Count > 0 ? Median(r) : null;
    }

    private static double Median(List<double> v)
    {
        v.Sort();
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }
}
