using System.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using Lumina;
using Lumina.Excel;
using SocietyMammet;

// Usage: SocietyHarness [sqpack dir]
// Prints the society table Society Mammet builds from the game data, so it can be checked against the wiki.
var sqpack = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
var data = new SocietyData(new LuminaSheets(new GameData(sqpack)));

Console.WriteLine($"{data.Societies.Count} societies, {data.QuestToSociety.Count} daily quests");
foreach (var s in data.Societies)
{
    var band = s.LevelMax > 0 ? $"Lv {s.QuestLevel}-{s.LevelMax}" : $"Lv {s.QuestLevel}";
    Console.WriteLine($"  {s.Id,2} {s.Name,-11} {s.ExpansionName,-20} {s.KindName,-18} {band,-10} xF {s.ExpFactor,3}  max {data.RankName(s.MaxRank),-10} {s.Issuer}, {s.Place} ({s.X:0.0}, {s.Y:0.0})");
}
Console.WriteLine("Ranks: " + string.Join(", ", data.RankNames.Select(r => $"{r.Key} {r.Value}")));
Console.WriteLine($"Combat classes ({data.CombatClasses.Count}): " + string.Join(" ", data.CombatClasses.Select(c => $"{c.Abbreviation}[{c.ExpArrayIndex}]")));
foreach (var g in data.CombatClasses.GroupBy(c => c.Role).OrderBy(g => g.Key))
    Console.WriteLine($"  {g.Key,-14} {string.Join(" ", g.Select(c => c.Abbreviation))}");


if (Environment.GetEnvironmentVariable("REPDUMP") != null)
{
    var gd = new GameData(sqpack);
    var qsheet = gd.GetExcelSheet<Lumina.Excel.Sheets.Quest>()!;
    foreach (var g in qsheet.Where(q => q.BeastTribe.RowId != 0 && q.IsRepeatable).GroupBy(q => q.BeastTribe.RowId).OrderBy(g => g.Key))
    {
        var name = data.ById.TryGetValue(g.Key, out var so) ? so.Name : g.Key.ToString();
        Console.WriteLine($"{g.Key,2} {name}: " + string.Join("  ", g.GroupBy(q => (int)q.BeastReputationRank.RowId).OrderBy(x => x.Key)
            .Select(x => $"r{x.Key}:[" + string.Join(",", x.GroupBy(q => (int)q.ReputationReward).OrderBy(y => y.Key).Select(y => $"{y.Key}x{y.Count()}")) + "]")));
    }
    Console.WriteLine("Required: " + string.Join(", ", data.RankRequired.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}")));
    return;
}

if (Environment.GetEnvironmentVariable("SIM") != null)
{
    // Day-by-day simulation to every society at max rank, for comparing Reputation-mode strategies.
    // A real character's ranks on 2026-12-28; reputation inside the bar is random (seeded), classes all 100.
    var start = new Dictionary<uint, int> { [1]=1,[2]=2,[3]=1,[4]=1,[5]=6,[6]=4,[7]=4,[8]=4,[9]=6,[10]=6,[11]=5,[12]=8,[13]=8,[14]=8,[15]=8,[16]=4,[17]=4,[18]=5,[19]=5,[20]=4 };
    int Run(int seed, Func<int, Func<uint, SocietyState?>, Plan> planner, out int bonusUsed, out int idle)
    {
        var rng = new Random(seed);
        var st = data.Societies.ToDictionary(s => s.Id, s =>
        {
            var r = start[s.Id];
            var need = r >= s.MaxRank ? 0 : data.RankRequired.GetValueOrDefault(r);
            var gain = Math.Max(1, data.RepAt(s.Id, r));
            return new SocietyState { Rank = r, Needed = need, Reputation = need == 0 ? 0 : rng.Next(0, need / gain) * gain };
        });
        bonusUsed = 0; idle = 0;
        for (var day = 1; day <= 400; day++)
        {
            if (data.Societies.All(s => st[s.Id].Rank >= s.MaxRank))
                return day - 1;
            foreach (var x in st.Values) { x.Done = 0; x.Accepted = 0; x.RankUpsToday = 0; }
            var plan = planner(SocietyData.AllowancesPerDay, id => st.GetValueOrDefault(id));
            var used = 0;
            foreach (var row in plan.Rows)
            {
                var s = row.Society; var x = st[s.Id];
                void RankUp()
                {
                    x.Rank++;
                    x.Reputation = 0;
                    x.Needed = x.Rank >= s.MaxRank ? 0 : data.RankRequired.GetValueOrDefault(x.Rank);
                    if (x.Rank < s.MaxRank) x.RankUpsToday++;
                }
                bool Full() => x.Needed > 0 && x.Reputation >= x.Needed;
                for (var q = 0; q < row.ToTake && used < SocietyData.AllowancesPerDay; q++)
                {
                    if (Full())
                    {
                        if (!row.RankUpToday && x.Rank + 1 < s.MaxRank) break; // plan says the rank-up waits: no wasted quests
                        RankUp();
                    }
                    if (x.Rank >= s.MaxRank || x.Done >= x.Cap) break;
                    if (x.Done >= SocietyData.QuestsPerSocietyPerDay) bonusUsed++;
                    x.Reputation = Math.Min(x.Needed, x.Reputation + data.RepAt(s.Id, x.Rank));
                    x.Done++; used++;
                }
                if (Full() && (row.RankUpToday || x.Rank + 1 >= s.MaxRank)) RankUp();
            }
            // A bar full at the rank below max only needs its rank-up quest.
            foreach (var s in data.Societies) { var x = st[s.Id]; if (x.Needed > 0 && x.Reputation >= x.Needed && x.Rank + 1 >= s.MaxRank) { x.Rank++; x.Needed = 0; } }
            idle += SocietyData.AllowancesPerDay - used;
        }
        return -1;
    }
    var strategies = new (string Name, Func<int, Func<uint, SocietyState?>, Plan> P)[]
    {
        ("v0.1.1.5: fill + 3, align with lookahead", (a, f) => Planner.Build(data, new PlanInput(a, f, _ => 100, 100, Mode: PlanMode.Reputation))),
        ("fill + 3, align always", (a, f) => Planner.Build(data, new PlanInput(a, f, _ => 100, 100, Mode: PlanMode.Reputation, AlignLookahead: false))),
        ("fill + 3, no alignment", (a, f) => Planner.Build(data, new PlanInput(a, f, _ => 100, 100, Mode: PlanMode.Reputation, Align: false))),
        ("v0.1.1.4: needs 6, align always", (a, f) => Planner.Build(data, new PlanInput(a, f, _ => 100, 100, Mode: PlanMode.Reputation, AlignLookahead: false, RankUpNeedsSix: true))),
        ("needs 6, no alignment", (a, f) => Planner.Build(data, new PlanInput(a, f, _ => 100, 100, Mode: PlanMode.Reputation, Align: false, RankUpNeedsSix: true))),
        ("v0.1.1.5 + Dawntrail first", (a, f) => Planner.Build(data, new PlanInput(a, f, _ => 100, 100, Mode: PlanMode.Reputation, LatestFirst: true))),
        ("needs 6, no alignment + Dawntrail first", (a, f) => Planner.Build(data, new PlanInput(a, f, _ => 100, 100, Mode: PlanMode.Reputation, Align: false, RankUpNeedsSix: true, LatestFirst: true))),
    };
    var seeds = Enumerable.Range(1, 40).ToList();
    var lb = new List<int>();
    foreach (var (name, p) in strategies)
    {
        var days = new List<int>(); var bonus = 0; var idleAll = 0;
        foreach (var seed in seeds) { days.Add(Run(seed, p, out var b, out var i)); bonus += b; idleAll += i; }
        Console.WriteLine($"{name,-42} days to all max: avg {days.Average():0.00}  min {days.Min()}  max {days.Max()}  bonus quests used {bonus / (double)seeds.Count:0.0}  idle allowances {idleAll / (double)seeds.Count:0.0}");
    }
    return;
}

// Estimated XP per quest at both ends of each XP band.
Console.WriteLine();
Console.WriteLine("Estimated XP per quest (ScaledQuestXP x QuestExpModifier x ExpFactor / 100):");
foreach (var s in data.Societies.Where(s => s.Kind == SocietyKind.Combat && s.LevelMax > 0))
    Console.WriteLine($"  {s.Name,-11} Lv {s.QuestLevel}: {data.EstimatedXp(s, s.QuestLevel),8:N0} ({data.XpShare(s, s.QuestLevel):P1})   Lv {s.LevelMax}: {data.EstimatedXp(s, s.LevelMax),8:N0} ({data.XpShare(s, s.LevelMax):P1})");

// Made-up characters. Levels by class abbreviation; anything not listed is at 100.
void Scenario(string title, int allowances, Dictionary<string, int> levels, Func<Society, SocietyState> state)
{
    var all = data.CombatClasses.Concat(data.Crafters).Concat(data.Gatherers).ToList();
    int LevelOf(int idx) => all.Where(c => c.ExpArrayIndex == idx).Select(c => levels.TryGetValue(c.Abbreviation, out var l) ? l : 100).FirstOrDefault(100);
    var states = data.Societies.ToDictionary(s => s.Id, state);
    var plan = Planner.Build(data, new PlanInput(allowances, id => states.GetValueOrDefault(id), LevelOf, 100));
    Console.WriteLine();
    Console.WriteLine($"== {title} ({allowances} allowances; levels: {string.Join(", ", levels.Select(l => $"{l.Key} {l.Value}"))}, rest 100)");
    foreach (var r in plan.Rows)
        Console.WriteLine($"  {r.Tier,-11} {r.Society.Name,-11} done {r.Done} journal {r.Accepted} take {r.ToTake}  {(r.Class != null ? $"as {r.Class.Abbreviation} {r.ClassLevel}" : "any combat"),-14} {(r.Tier == PlanTier.Xp ? $"~{r.XpShare:P1}, Lv {r.BandExitLevel} in {r.DaysOutOfBand} days" : "")} {r.Note}");
    Console.WriteLine($"  unplanned allowances: {plan.Unplanned}");
    foreach (var b in plan.Blocked) Console.WriteLine($"  skipped: {b.Society.Name}: {b.Note}");
}

SocietyState Maxed(Society s) => new() { Rank = s.MaxRank };
SocietyState Ranking(Society s) => new() { Rank = Math.Min(5, s.MaxRank), Reputation = 300, Needed = 990 };

Scenario("Three combat classes in XP bands, all societies maxed except DT crafting/gathering", 12,
    new() { ["DRG"] = 82, ["SMN/SCH"] = 74, ["WHM"] = 91 },
    s => s.Expansion == 5 && s.Kind != SocietyKind.Combat ? Ranking(s) : Maxed(s));

Scenario("No combat class in any band: fill with crafting/gathering, newest expansion first", 12,
    new() { ["MIN"] = 92, ["BTN"] = 88, ["FSH"] = 85 },
    s => s.Expansion >= 4 ? Ranking(s) : Maxed(s));

Scenario("Mid-day: Pixies 2 turned in + 1 in journal, 8 allowances left, Lv 90 gatherers missing", 8,
    new() { ["SMN/SCH"] = 74, ["MIN"] = 80, ["BTN"] = 80, ["FSH"] = 80 },
    s => s.Name == "Pixies" ? new SocietyState { Rank = 8, Done = 2, Accepted = 1 } : s.Expansion >= 4 ? Ranking(s) : Maxed(s));

Scenario("Two classes in one band: the higher one gets it", 12,
    new() { ["DRG"] = 81, ["BRD"] = 87, ["WHM"] = 72 },
    Maxed);

Scenario("Role first: caster BLM 81 beats PLD 88 and WHM 86; tank alone in the 70s still gets Pixies", 12,
    new() { ["PLD"] = 88, ["WHM"] = 86, ["BLM"] = 81, ["WAR"] = 75 },
    Maxed);

Scenario("More XP societies than allowances: highest level first, the 50s lose out", 12,
    new() { ["PLD"] = 50, ["WAR"] = 60, ["DRG"] = 70, ["BRD"] = 80, ["WHM"] = 90 },
    Maxed);

Scenario("Everything maxed, all classes 100: only combat societies for currency", 12,
    new(), Maxed);

Scenario("SAM 64 with Kojin, Ananta, Vanu Vanu and Vath ranking up: reputation tier, not XP", 12,
    new() { ["SAM"] = 64, ["SMN/SCH"] = 74 },
    s => s.Name is "Kojin" or "Ananta" or "Vanu Vanu" or "Vath" ? Ranking(s) : Maxed(s));


// XP recorder: feed it reads one second apart, as the plugin does.
Console.WriteLine();
Console.WriteLine("== XP recorder");
var arka = data.Societies.First(s => s.Name == "Arkasodara");
var drg = data.CombatClasses.First(c => c.Abbreviation == "DRG");
var smn = data.CombatClasses.First(c => c.Abbreviation == "SMN/SCH");
var t0 = new DateTime(2026, 11, 22, 18, 0, 0, DateTimeKind.Utc);
int fails = 0;
void Expect(string what, bool ok) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }
(ushort, uint)[] Done(Society s) => [((ushort)data.QuestToSociety.First(q => q.Value == s.Id).Key, s.Id)];

{   // XP lands one read after the quest flag.
    var r = new XpRecorder();
    r.Update(data, t0, drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, []);
    var a = r.Update(data, t0.AddSeconds(1), drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, Done(arka));
    var b = r.Update(data, t0.AddSeconds(2), drg.ExpArrayIndex, drg.ClassJobId, 82, 1_190_000, 100, []);
    Expect($"late XP: nothing at the flag, 190,000 a read later ({r.Status})", a.Count == 0 && b.Count == 1 && b[0].Xp == 190_000 && b[0].ClassLevel == 82);
}
{   // Level-up during the turn-in: 10,000 to finish 79, then 47,000 into 80.
    var pix = data.Societies.First(s => s.Name == "Pixies");
    var r = new XpRecorder();
    r.Update(data, t0, smn.ExpArrayIndex, smn.ClassJobId, 79, data.ExpToNext(79) - 10_000, 100, []);
    var a = r.Update(data, t0.AddSeconds(1), smn.ExpArrayIndex, smn.ClassJobId, 80, 47_000, 100, Done(pix));
    Expect($"level-up counted: {(a.Count > 0 ? a[0].Xp : 0):N0} = 57,000 at Lv 79", a.Count == 1 && a[0].Xp == 57_000 && a[0].ClassLevel == 79);
}
{   // Switching class before the XP shows up: dropped, not misattributed.
    var r = new XpRecorder();
    r.Update(data, t0, drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, []);
    r.Update(data, t0.AddSeconds(1), drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, Done(arka));
    var a = r.Update(data, t0.AddSeconds(2), smn.ExpArrayIndex, smn.ClassJobId, 74, 500_000, 100, []);
    Expect($"class change drops it ({r.Status})", a.Count == 0 && r.Status.Contains("class changed"));
}
{   // No XP within the wait: dropped; the next turn-in still records from a fresh snapshot.
    var r = new XpRecorder();
    r.Update(data, t0, drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, []);
    r.Update(data, t0.AddSeconds(1), drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, Done(arka));
    r.Update(data, t0.AddSeconds(7), drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, []);
    var timedOut = r.Status.Contains("no XP");
    r.Update(data, t0.AddSeconds(8), drg.ExpArrayIndex, drg.ClassJobId, 82, 1_000_000, 100, Done(arka));
    var a = r.Update(data, t0.AddSeconds(9), drg.ExpArrayIndex, drg.ClassJobId, 82, 1_150_000, 100, []);
    Expect("timeout drops it, next turn-in records", timedOut && a.Count == 1 && a[0].Xp == 150_000);
}
{   // At the level cap there's nothing to measure.
    var r = new XpRecorder();
    r.Update(data, t0, drg.ExpArrayIndex, drg.ClassJobId, 100, 0, 100, []);
    var a = r.Update(data, t0.AddSeconds(1), drg.ExpArrayIndex, drg.ClassJobId, 100, 0, 100, Done(arka));
    Expect("level cap: not recorded", a.Count == 0 && r.Status.Contains("cap"));
}

// Low-XP combat societies plan like crafting/gathering.
Console.WriteLine("== Reputation-only combat societies");
{
    var states = data.Societies.ToDictionary(s => s.Id, s => s.Name is "Kojin" or "Vath" ? Ranking(s) : Maxed(s));
    var plan = Planner.Build(data, new PlanInput(12, id => states.GetValueOrDefault(id), _ => 64, 100));
    var kojin = plan.Rows.FirstOrDefault(r => r.Society.Name == "Kojin");
    Expect("low-XP combat society goes to the reputation tier with days to max",
        kojin is { Tier: PlanTier.CraftGather, DaysToMax: > 0 } && plan.Rows.All(r => r.Tier != PlanTier.Xp || r.Society.GivesXp));
    Expect("maxed low-XP combat societies aren't planned at all", plan.Rows.All(r => r.Society.Name is not ("Ananta" or "Vanu Vanu" or "Amalj'aa")));
    Expect("XP societies are exactly Pixies, Arkasodara, Pelupelu",
        string.Join(",", data.Societies.Where(s => s.GivesXp).Select(s => s.Name).OrderBy(n => n)) == "Arkasodara,Pelupelu,Pixies");
}

// Role order for the XP class pick.
Console.WriteLine("== XP class by role");
{
    var lv = new Dictionary<string, int> { ["PLD"] = 88, ["WHM"] = 86, ["DRG"] = 89, ["MCH"] = 82, ["BLM"] = 81, ["RDM"] = 80, ["WAR"] = 75, ["SMN/SCH"] = 100 };
    var all = data.CombatClasses.ToList();
    int LevelOf(int idx) => all.Where(c => c.ExpArrayIndex == idx).Select(c => lv.TryGetValue(c.Abbreviation, out var l) ? l : 100).FirstOrDefault(100);
    PlanRow? Row(Dictionary<string, int> levels, string society)
    {
        lv = levels;
        var plan = Planner.Build(data, new PlanInput(12, id => Maxed(data.ById[id]), LevelOf, 100));
        return plan.Rows.FirstOrDefault(r => r.Society.Name == society && r.Tier == PlanTier.Xp);
    }
    var baseLv = new Dictionary<string, int>(lv);
    Expect($"casters first, highest caster: {Row(baseLv, "Arkasodara")?.Class?.Abbreviation}", Row(baseLv, "Arkasodara")?.Class?.Abbreviation == "BLM");
    var noCaster = new Dictionary<string, int>(baseLv) { ["BLM"] = 100, ["RDM"] = 100 };
    Expect($"no caster: physical ranged: {Row(noCaster, "Arkasodara")?.Class?.Abbreviation}", Row(noCaster, "Arkasodara")?.Class?.Abbreviation == "MCH");
    var melee = new Dictionary<string, int>(noCaster) { ["MCH"] = 100 };
    Expect($"then melee: {Row(melee, "Arkasodara")?.Class?.Abbreviation}", Row(melee, "Arkasodara")?.Class?.Abbreviation == "DRG");
    var healer = new Dictionary<string, int>(melee) { ["DRG"] = 100 };
    Expect($"then healer over tank: {Row(healer, "Arkasodara")?.Class?.Abbreviation}", Row(healer, "Arkasodara")?.Class?.Abbreviation == "WHM");
    Expect($"tank when it's the only one: {Row(healer, "Pixies")?.Class?.Abbreviation}", Row(healer, "Pixies")?.Class?.Abbreviation == "WAR");
    Expect("SMN/SCH counts as a caster", data.CombatClasses.First(c => c.Abbreviation == "SMN/SCH").Role == CombatRole.MagicalRanged);
}

// Reputation mode: every society below max rank, most days left first.
Console.WriteLine("== Reputation mode");
{
    var rng = new Random(7);
    var states = data.Societies.ToDictionary(s => s.Id, s => s.Name switch
    {
        "Pelupelu" or "Kojin" => Maxed(s),
        "Yok Huy" => new SocietyState { Rank = 3, Reputation = 0, Needed = 510 },
        "Pixies" => new SocietyState { Rank = 7, Reputation = 1700, Needed = 1730 },
        _ => new SocietyState { Rank = Math.Min(s.MaxRank - 1, 1 + rng.Next(6)), Reputation = 100, Needed = 0 },
    });
    var lv = new Dictionary<string, int> { ["BLM"] = 75, ["DRG"] = 79 };
    var all = data.CombatClasses.Concat(data.Crafters).Concat(data.Gatherers).ToList();
    int LevelOf(int idx) => all.Where(c => c.ExpArrayIndex == idx).Select(c => lv.TryGetValue(c.Abbreviation, out var l) ? l : 100).FirstOrDefault(100);
    var plan = Planner.Build(data, new PlanInput(12, id => states.GetValueOrDefault(id), LevelOf, 100, Mode: PlanMode.Reputation));
    Console.WriteLine($"  {plan.SocietiesLeft} below max, all done in ~{plan.AllMaxDays} days");
    foreach (var r in plan.Rows)
        Console.WriteLine($"  {r.Society.Name,-11} take {r.ToTake}  {(r.Class != null ? $"as {r.Class.Abbreviation} {r.ClassLevel}" : ""),-14} {r.DaysToMax} days {r.Note}");
    foreach (var b in plan.Blocked) Console.WriteLine($"  skipped: {b.Society.Name}: {b.Note}");
    Expect("4 societies x 3 = 12 allowances", plan.Rows.Count == 4 && plan.Rows.Sum(r => r.ToTake) == 12 && plan.Unplanned == 0);
    Expect("most days left first", plan.Rows.Zip(plan.Rows.Skip(1)).All(p => (p.First.DaysToMax ?? 0) >= (p.Second.DaysToMax ?? 0)));
    var leftDays = data.Societies.Where(s => states[s.Id].Rank < s.MaxRank).Select(s => data.DaysToMax(s, states[s.Id].Rank, states[s.Id].Reputation, states[s.Id].Needed, 0) ?? 0).ToList();
    Expect($"planned rows are the {plan.Rows.Count} longest", plan.Rows.Min(r => r.DaysToMax) >= leftDays.OrderByDescending(d => d).ElementAt(3));
    Expect("maxed societies (Pelupelu, Kojin) not planned", plan.Rows.Concat(plan.Blocked).All(r => r.Society.Name is not ("Pelupelu" or "Kojin")));
    Expect("all-done estimate >= longest society", plan.AllMaxDays >= leftDays.Max());
    var px = data.Societies.First(s => s.Name == "Pixies");
    var one = Planner.Build(data, new PlanInput(12, id => id == px.Id ? new SocietyState { Rank = 5, Reputation = 0, Needed = 990 } : Maxed(data.ById[id]), LevelOf, 100, Mode: PlanMode.Reputation));
    Expect($"combat society takes a class that also gets XP: {one.Rows.FirstOrDefault()?.Class?.Abbreviation} {one.Rows.FirstOrDefault()?.Note}",
        one.Rows.FirstOrDefault() is { Class.Abbreviation: "BLM", Note: "XP too" });
    Expect($"one society left: all done = its days ({one.AllMaxDays} vs {one.Rows[0].DaysToMax})", one.AllMaxDays == one.Rows[0].DaysToMax);
    var allMax = Planner.Build(data, new PlanInput(12, id => Maxed(data.ById[id]), LevelOf, 100, Mode: PlanMode.Reputation));
    Expect("everything maxed: nothing planned, 0 left", allMax.Rows.Count == 0 && allMax.SocietiesLeft == 0 && allMax.AllMaxDays == null);
}

// Latest expansion first (setting): Dawntrail's three societies, then the usual order.
Console.WriteLine("== Latest expansion first");
{
    // BLM 85 levels from Arkasodara; nobody is in Pelupelu's band (90-99), so it gives reputation only.
    var lv = new Dictionary<string, int> { ["BLM"] = 85 };
    var all = data.CombatClasses.Concat(data.Crafters).Concat(data.Gatherers).ToList();
    int LevelOf(int idx) => all.Where(c => c.ExpArrayIndex == idx).Select(c => lv.TryGetValue(c.Abbreviation, out var l) ? l : 100).FirstOrDefault(100);
    var dt = new[] { "Pelupelu", "Mamool Ja", "Yok Huy" };
    var states = data.Societies.ToDictionary(s => s.Id, s => s.Name switch
    {
        "Pelupelu" or "Mamool Ja" or "Yok Huy" or "Arkasodara" or "Loporrits" or "Omicrons" => new SocietyState { Rank = 3, Reputation = 0, Needed = 510 },
        _ => Maxed(s),
    });
    void Show(Plan p) { foreach (var r in p.Rows) Console.WriteLine($"  {(r.Latest ? "*" : " ")} {r.Society.Name,-11} {r.Tier,-11} take {r.ToTake}  {r.Note}"); }
    string Taken(Plan p) => string.Join(", ", p.Rows.Where(r => r.ToTake > 0).Select(r => r.Society.Name));

    var off = Planner.Build(data, new PlanInput(12, id => states.GetValueOrDefault(id), LevelOf, 100, FillWithCombat: false));
    Console.WriteLine("  XP mode, off:"); Show(off);
    Expect($"off: Pelupelu (no XP) gets nothing: {Taken(off)}", off.Rows.All(r => r.Society.Name != "Pelupelu" || r.ToTake == 0));
    var on = Planner.Build(data, new PlanInput(12, id => states.GetValueOrDefault(id), LevelOf, 100, FillWithCombat: false, LatestFirst: true));
    Console.WriteLine("  XP mode, on:"); Show(on);
    Expect($"on: the three Dawntrail societies first, then Arkasodara: {Taken(on)}",
        on.Rows.Take(3).All(r => r.Latest && dt.Contains(r.Society.Name)) && on.Rows[3].Society.Name == "Arkasodara"
        && on.Rows.Take(4).All(r => r.ToTake == 3) && on.Rows.Skip(4).All(r => r.ToTake == 0) && on.Unplanned == 0);
    Expect("on: Arkasodara is still an XP row", on.Rows[3] is { Tier: PlanTier.Xp, Latest: false });

    var lvl = data.Societies.ToDictionary(s => s.Id, s => s.Name switch
    {
        "Mamool Ja" or "Yok Huy" => new SocietyState { Rank = 6, Reputation = 240, Needed = 1320 },   // few days left, 18 quests: in step
        "Loporrits" or "Omicrons" or "Arkasodara" => new SocietyState { Rank = 1, Reputation = 0, Needed = 5000 }, // many days left, no rank-up today
        _ => Maxed(s),
    });
    var rep = Planner.Build(data, new PlanInput(12, id => lvl.GetValueOrDefault(id), LevelOf, 100, Mode: PlanMode.Reputation, LatestFirst: true));
    Console.WriteLine("  Reputation mode, on:"); Show(rep);
    Expect($"reputation: Mamool Ja and Yok Huy first despite fewer days: {Taken(rep)}",
        rep.Rows.Take(2).All(r => r.Latest && r.ToTake == 3) && rep.Rows.Skip(2).Count(r => r.ToTake == 3) == 2);
    var repOff = Planner.Build(data, new PlanInput(12, id => lvl.GetValueOrDefault(id), LevelOf, 100, Mode: PlanMode.Reputation));
    Expect($"reputation off: most days first, Dawntrail not first: {Taken(repOff)}", !repOff.Rows[0].Latest);
}

// 2026-12-22: Dawntrail first takes 9, Vanu Vanu's bar is full with 3 allowances left: its rank-up waits, the 3 go elsewhere.
Console.WriteLine("== Rank-up that doesn't fit waits");
{
    var ranks = new Dictionary<uint, int> { [1]=1,[2]=2,[3]=1,[4]=1,[5]=6,[6]=4,[7]=4,[8]=4,[9]=6,[10]=6,[11]=5,[12]=8,[13]=8,[14]=8,[15]=8,[16]=4,[17]=4,[18]=3,[19]=3,[20]=3 };
    var states = data.Societies.ToDictionary(s => s.Id, s => new SocietyState { Rank = ranks[s.Id], Reputation = s.Name == "Vanu Vanu" ? 990 : 0, Needed = s.Name == "Vanu Vanu" ? 990 : (ranks[s.Id] >= s.MaxRank ? 0 : 510) });
    var plan = Planner.Build(data, new PlanInput(12, id => states.GetValueOrDefault(id), _ => 100, 100, Mode: PlanMode.Reputation, LatestFirst: true));
    foreach (var r in plan.Rows) Console.WriteLine($"  {(r.Latest ? "*" : " ")} {r.Society.Name,-11} take {r.ToTake}  {r.Note}");
    foreach (var b in plan.Blocked) Console.WriteLine($"  skipped {b.Society.Name}: {b.Note}");
    // 2026-12-29 rule: rank up as early as possible. A full bar needs only 3 free allowances (rank-up quest, then 3).
    Expect("Dawntrail 3 x 3, then Vanu Vanu's rank-up with the last 3",
        plan.Rows.Take(3).All(r => r.Latest && r.ToTake == 3) && plan.Rows.Sum(r => r.ToTake) == 12
        && plan.Rows[3] is { ToTake: 3, RankUpToday: true } && plan.Rows[3].Society.Name == "Vanu Vanu");
    var noDt = Planner.Build(data, new PlanInput(12, id => states.GetValueOrDefault(id), _ => 100, 100, Mode: PlanMode.Reputation));
    Expect($"without Dawntrail first: Vanu Vanu's rank-up goes first -> {noDt.Rows[0].Society.Name} {noDt.Rows[0].ToTake}",
        noDt.Rows[0] is { RankUpToday: true } && noDt.Rows[0].ToTake >= 3 && noDt.Rows[0].Society.Name == "Vanu Vanu");
    var two = Planner.Build(data, new PlanInput(2, id => states.GetValueOrDefault(id), _ => 100, 100, Mode: PlanMode.Reputation));
    Expect($"2 allowances: Vanu Vanu's rank-up waits -> {two.Blocked.FirstOrDefault(b => b.Society.Name == "Vanu Vanu")?.Note}",
        two.Rows.All(r => r.Society.Name != "Vanu Vanu" || r.ToTake == 0) && two.Blocked.Any(b => b.Society.Name == "Vanu Vanu" && b.Note.Contains("3 allowances")));
}

// 2026-12-23: Pelupelu ranked up after 3 quests; its 3 bonus quests (today only) stay ahead of Yok Huy.
Console.WriteLine("== Bonus quests after a rank-up today");
{
    var ranks = new Dictionary<uint, int> { [1]=1,[2]=2,[3]=1,[4]=1,[5]=6,[6]=4,[7]=4,[8]=4,[9]=6,[10]=6,[11]=5,[12]=8,[13]=8,[14]=8,[15]=8,[16]=4,[17]=4,[18]=3,[19]=3,[20]=3 };
    var gain = data.RepAt(data.Societies.First(s => s.Name == "Pelupelu").Id, 3);
    var st = data.Societies.ToDictionary(s => s.Id, s => s.Name switch
    {
        "Pelupelu" => new SocietyState { Rank = 4, Reputation = 0, Needed = 900, Done = 3, RankUpsToday = 1 },
        "Mamool Ja" => new SocietyState { Rank = 3, Reputation = 510 - 3 * gain, Needed = 510 },
        _ => new SocietyState { Rank = ranks[s.Id], Reputation = 0, Needed = ranks[s.Id] >= s.MaxRank ? 0 : 510 },
    });
    var plan = Planner.Build(data, new PlanInput(9, id => st.GetValueOrDefault(id), _ => 100, 100, Mode: PlanMode.Reputation, LatestFirst: true));
    foreach (var r in plan.Rows) Console.WriteLine($"  {r.Society.Name,-11} done {r.Done} take {r.ToTake} {r.Note}");
    Expect("Pelupelu's 3 bonus quests and Mamool Ja's rank-up day use the 9 left, Yok Huy waits",
        plan.Rows.First(r => r.Society.Name == "Pelupelu").ToTake == 3 && plan.Rows.First(r => r.Society.Name == "Mamool Ja").ToTake == 6
        && plan.Rows.All(r => r.Society.Name != "Yok Huy" || r.ToTake == 0));
}

// 2026-12-27: 3-a-day cycle. A bar that needs a number of quests that isn't a multiple of 3 gets fewer today.
Console.WriteLine("== 3-a-day cycle");
{
    Expect("20 to fill, fresh day: 2 today (18 left)", Planner.AlignedTake(20, new SocietyState { Rank = 5, Needed = 990 }) == 2);
    Expect("22 to fill: 1 today", Planner.AlignedTake(22, new SocietyState { Rank = 5, Needed = 990 }) == 1);
    Expect("21 to fill: 3 today (in step)", Planner.AlignedTake(21, new SocietyState { Rank = 5, Needed = 990 }) == 3);
    Expect("20 still to fill, 1 done today: 2 more (18 left)", Planner.AlignedTake(20, new SocietyState { Rank = 5, Needed = 990, Done = 1 }) == 2);
    Expect("20 to fill, 1 accepted: 1 more", Planner.AlignedTake(20, new SocietyState { Rank = 5, Needed = 990, Accepted = 1 }) == 1);
    var moo = data.Societies.First(s => s.Name == "Moogles");
    var others = new[] { "Loporrits", "Omicrons", "Qitari", "Dwarves" };
    // Moogles Respected (990 at 50 a quest = 20 quests), plus four in-step societies to take the allowances it frees.
    var st = data.Societies.ToDictionary(s => s.Id, s => s.Name == "Moogles" ? new SocietyState { Rank = 5, Reputation = 0, Needed = 990 }
        : others.Contains(s.Name) ? new SocietyState { Rank = 4, Reputation = 0, Needed = 720 } : Maxed(s));
    var plan = Planner.Build(data, new PlanInput(12, id => st.GetValueOrDefault(id), _ => 100, 100, Mode: PlanMode.Reputation));
    foreach (var r in plan.Rows) Console.WriteLine($"  {r.Society.Name,-11} take {r.ToTake}  {r.Note}");
    var m = plan.Rows.FirstOrDefault(r => r.Society.Name == "Moogles");
    Expect($"Moogles 20 to fill: 2 today, the 10 others to the rest -> {m?.ToTake} {m?.Note}", m is { ToTake: 2 } && m.Note.Contains("3-a-day") && plan.Rows.Sum(r => r.ToTake) == 12);
    var alone = Planner.Build(data, new PlanInput(12, id => id == moo.Id ? new SocietyState { Rank = 5, Reputation = 0, Needed = 990 } : Maxed(data.ById[id]), _ => 100, 100, Mode: PlanMode.Reputation));
    Expect($"Moogles alone: allowances nobody else needs go back -> {alone.Rows.FirstOrDefault()?.ToTake}", alone.Rows.FirstOrDefault() is { ToTake: 3 });
    var sworn = Planner.Build(data, new PlanInput(12, id => id == moo.Id ? new SocietyState { Rank = 7, Reputation = 0, Needed = 1730 } : Maxed(data.ById[id]), _ => 100, 100, Mode: PlanMode.Reputation));
    Expect("rank before max: no realigning (no bonus at the last rank-up)", sworn.Rows.FirstOrDefault() is { ToTake: 3, Note: "" });
}

// 2026-12-29: aligning only while the rank-up day still fits in 12 allowances.
// 990 at 60 = 17 quests: 3 today, then 3,3,3,3 + 2 on day 5 (that day costs 2 + 3 bonus = 5). Aligned: 2 today, 3 x 5 (costs 6).
Console.WriteLine("== Aligned rank-ups only while the day fits in 12");
{
    int Aligned(params string[] names)
    {
        // In-step, shorter societies (12 to fill at Honored, rank-up on day 3) take the allowances the aligned ones free.
        var st = data.Societies.ToDictionary(s => s.Id, s => names.Contains(s.Name) ? new SocietyState { Rank = 5, Reputation = 0, Needed = 990 }
            : s.Name is "Dwarves" or "Kojin" or "Arkasodara" ? new SocietyState { Rank = 6, Reputation = 600, Needed = 1320 } : Maxed(s));
        var plan = Planner.Build(data, new PlanInput(12, id => st.GetValueOrDefault(id), _ => 100, 100, Mode: PlanMode.Reputation));
        foreach (var r in plan.Rows) Console.WriteLine($"  {r.Society.Name,-11} take {r.ToTake}  {r.Note}");
        return plan.Rows.Count(r => names.Contains(r.Society.Name) && r.Note.Contains("3-a-day"));
    }
    var two = Aligned("Loporrits", "Omicrons");
    Expect($"two rank-ups on day 5: both aligned (6 + 6 = 12) -> {two}", two == 2);
    var three = Aligned("Loporrits", "Omicrons", "Qitari");
    Expect($"three on day 5 (already 15): none aligned, they stay at 5 each -> {three}", three == 0);
}

// Rank-up days in Reputation mode: 6 quests (3, rank-up quest, 3 bonus), planned first; none for the rank-up to max.
Console.WriteLine("== Rank-up days (Reputation mode)");
{
    var names = new[] { "Dwarves", "Qitari", "Omicrons", "Loporrits", "Mamool Ja", "Yok Huy", "Namazu" };
    var states = data.Societies.ToDictionary(s => s.Id, s => s.Name switch
    {
        "Dwarves" => new SocietyState { Rank = 5, Reputation = 900, Needed = 990 },   // 2 quests fill the bar today
        "Qitari" => new SocietyState { Rank = 5, Reputation = 990, Needed = 990 },    // bar full: rank-up quest ready
        "Omicrons" => new SocietyState { Rank = 7, Reputation = 1730, Needed = 1730 }, // rank-up to Bloodsworn: no bonus
        "Loporrits" or "Mamool Ja" or "Yok Huy" or "Namazu" => new SocietyState { Rank = 3, Reputation = 0, Needed = 510 },
        _ => Maxed(s),
    });
    var plan = Planner.Build(data, new PlanInput(12, id => states.GetValueOrDefault(id), _ => 100, 100, Mode: PlanMode.Reputation));
    foreach (var r in plan.Rows)
        Console.WriteLine($"  {r.Society.Name,-11} take {r.ToTake}  {r.DaysToMax} days  {r.Note}");
    PlanRow R(string n) => plan.Rows.First(r => r.Society.Name == n);
    Expect("bar full goes first: rank-up quest, then 3", plan.Rows[0].Society.Name == "Qitari" && R("Qitari").ToTake == 3 && R("Qitari").RankUpToday);
    Expect("bar fills today: second, 2 to fill + 3 bonus", plan.Rows[1].Society.Name == "Dwarves" && R("Dwarves").ToTake == 5);
    Expect("rank-up to Bloodsworn: row kept, 0 quests, not finished", R("Omicrons") is { ToTake: 0, RankUpToday: true, Finished: false });
    Expect("rank-up days get fill + 3 first, the rest of the 12 goes on", plan.Unplanned == 0 && plan.Rows.Where(r => !r.RankUpToday).Sum(r => r.ToTake) == 4);

    // Already ranked up today with 3 done: 3 bonus left.
    var dwf = data.Societies.First(s => s.Name == "Dwarves");
    var after = new SocietyState { Rank = 6, Reputation = 0, Needed = 1320, Done = 3, RankUpsToday = 1 };
    var p2 = Planner.Build(data, new PlanInput(12, id => id == dwf.Id ? after : Maxed(data.ById[id]), _ => 100, 100, Mode: PlanMode.Reputation));
    Expect($"ranked up earlier today, 3 done: 3 bonus left -> {p2.Rows.FirstOrDefault()?.ToTake}", p2.Rows.FirstOrDefault() is { ToTake: 3 });
    Expect("days count today's bonus quests", data.DaysToMax(dwf, 6, 0, 1320, 3, 1) == data.DaysToMax(dwf, 6, 0, 1320, 0) );
    // Notes and flags follow the allowances left, and quests already in the journal count toward the bar.
    void PlanResult(SocietyState st, int allowances, out Plan p) => p = Planner.Build(data, new PlanInput(allowances, id => id == dwf.Id ? st : Maxed(data.ById[id]), _ => 100, 100, Mode: PlanMode.Reputation));
    PlanRow? One(SocietyState st, int allowances) => Planner.Build(data, new PlanInput(allowances, id => id == dwf.Id ? st : Maxed(data.ById[id]), _ => 100, 100, Mode: PlanMode.Reputation)).Rows.FirstOrDefault();
    PlanResult(new SocietyState { Rank = 5, Reputation = 990, Needed = 990 }, 0, out var ready0);
    Expect($"bar full, no allowances: rank-up quest waits -> {ready0.Blocked.FirstOrDefault()?.Note}",
        ready0.Rows.Count == 0 && ready0.Blocked.FirstOrDefault()?.Note.Contains("waits") == true);
    PlanResult(new SocietyState { Rank = 5, Reputation = 990, Needed = 990 }, 3, out var ready3);
    Expect($"bar full, 3 allowances and nobody else: they go back to it -> {ready3.Rows.FirstOrDefault()?.Note}",
        ready3.Rows.FirstOrDefault() is { ToTake: 3, RankUpToday: true });
    var short1 = One(new SocietyState { Rank = 5, Reputation = 900, Needed = 990 }, 1);
    Expect("2 quests to fill, 1 allowance: not a rank-up day", short1 is { ToTake: 1, RankUpToday: false, Note: "" });
    var four = One(new SocietyState { Rank = 5, Reputation = 900, Needed = 990 }, 4);
    Expect($"4 allowances: 2 to fill + 3 bonus don't fit: fill the bar only -> {four?.ToTake} {four?.Note}", four is { ToTake: 2, RankUpToday: false } && four.Note.Contains("3 allowances free after it"));
    var six = One(new SocietyState { Rank = 5, Reputation = 900, Needed = 990 }, 6);
    Expect($"6 allowances, nobody else: 2 + 3 bonus, then the last 1 -> {six?.Note}", six is { ToTake: 6, RankUpToday: true } && six.Note.EndsWith("then 4 more"));
    var five = One(new SocietyState { Rank = 5, Reputation = 900, Needed = 990 }, 5);
    Expect($"5 allowances: 2 + 3 bonus is a rank-up day -> {five?.Note}", five is { ToTake: 5, RankUpToday: true } && five.Note.EndsWith("then 3 bonus"));
    var journal = One(new SocietyState { Rank = 5, Reputation = 900, Needed = 990, Accepted = 3 }, 9);
    Expect("3 accepted quests fill the bar: rank-up day, 3 bonus to take", journal is { ToTake: 3, RankUpToday: true });
    Expect("a rank with no known requirement gives no estimate", data.DaysToMax(dwf, 99, 0, 0, 0) == null && data.StartRank(dwf.Id) == 3);
    // Rank-up to max rank opens no bonus quests.
    var toMaxWithBonus = data.DaysToMax(dwf, 7, 1700, 1730, 0);
    Expect($"Sworn 1700/1730: Bloodsworn today ({toMaxWithBonus})", toMaxWithBonus == 1);
}

// Days until the class levels out of an XP society's band.
Console.WriteLine("== Days out of band");
{
    var px = data.Societies.First(s => s.Name == "Pixies");
    var tbl = new XpTable(data, []);
    var need79 = data.ExpToNext(79);
    Expect($"Lv 79 one quest short of 80, none done: today -> {Planner.DaysOutOfBand(data, tbl, px, 79, need79 - 1, 80, 0)}", Planner.DaysOutOfBand(data, tbl, px, 79, need79 - 1, 80, 0) == 1);
    Expect($"same, 3 done today: tomorrow -> {Planner.DaysOutOfBand(data, tbl, px, 79, need79 - 1, 80, 3)}", Planner.DaysOutOfBand(data, tbl, px, 79, need79 - 1, 80, 3) == 1);
    Expect("already out of band: null", Planner.DaysOutOfBand(data, tbl, px, 80, 0, 80, 0) == null);
    var from70 = Planner.DaysOutOfBand(data, tbl, px, 70, 0, 80, 0);
    var from79 = Planner.DaysOutOfBand(data, tbl, px, 79, 0, 80, 0);
    Expect($"Lv 70 takes longer than Lv 79 ({from70} vs {from79} days, formula XP)", from70 > from79 && from79 >= 1);
    var real = new XpTable(data, [new XpSample { Society = px.Id, ClassLevel = 79, Xp = 337_716, Estimate = data.EstimatedXp(px, 79) }]);
    Console.WriteLine($"  with your Pixies turn-ins: Lv 79 from 0 XP -> {Planner.DaysOutOfBand(data, real, px, 79, 0, 80, 0)} days, Lv 70 -> {Planner.DaysOutOfBand(data, real, px, 70, 0, 80, 0)} days");
}

// XP table: one Arkasodara turn-in at Lv 82 paying 1.1x the formula.
Console.WriteLine("== XP table");
var est82 = data.EstimatedXp(arka, 82);
var table = new XpTable(data, [new XpSample { Society = arka.Id, ClassLevel = 82, Xp = (int)(est82 * 1.1), Estimate = est82 }]);
var at82 = table.Xp(arka, 82);
var at85 = table.Xp(arka, 85);
var pelu = table.Xp(data.Societies.First(s => s.Name == "Pelupelu"), 91);
Expect($"Lv 82 recorded {at82.Xp:N0}", at82.Source == XpSource.Recorded && at82.Xp == (int)(est82 * 1.1));
Expect($"Lv 85 calibrated {at85.Xp:N0} = 1.1 x {data.EstimatedXp(arka, 85):N0}", at85.Source == XpSource.Calibrated && Math.Abs(at85.Xp - data.EstimatedXp(arka, 85) * 1.1) < 2);
Expect($"Lv 95 (clamped to 89 band) still calibrated: {table.Xp(arka, 95).Source}", table.Xp(arka, 95).Source == XpSource.Calibrated);
var peluSoc = data.Societies.First(s => s.Name == "Pelupelu");
Expect($"Pelupelu with no samples of its own: other societies' ratio, {pelu.Xp:N0} = 1.1 x {data.EstimatedXp(peluSoc, 91):N0}", pelu.Source == XpSource.Calibrated && Math.Abs(pelu.Xp - data.EstimatedXp(peluSoc, 91) * 1.1) < 2);
Expect("no samples at all: formula", new XpTable(data, []).Xp(peluSoc, 91).Source == XpSource.Estimate);
Expect("crafting samples don't count towards the nearest-expansion ratio",
    new XpTable(data, [new XpSample { Society = data.Societies.First(s => s.Name == "Dwarves").Id, ClassLevel = 92, Xp = 1000, Estimate = 54000 }]).NearestRatio(peluSoc) == null);

// The real turn-ins saved by the plugin, if there are any.
var cfgPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"XIVLauncher\pluginConfigs\SocietyMammet.json");
if (File.Exists(cfgPath))
{
    using var cfg = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cfgPath));
    var real = cfg.RootElement.GetProperty("XpSamples").EnumerateArray().Select(e => new XpSample
    {
        Society = e.GetProperty("Society").GetUInt32(), ClassLevel = e.GetProperty("ClassLevel").GetInt32(),
        Xp = e.GetProperty("Xp").GetInt32(), Estimate = e.GetProperty("Estimate").GetInt32(),
    }).ToList();
    var rt = new XpTable(data, real);
    Console.WriteLine($"== Your {real.Count} recorded turn-ins");
    foreach (var s in data.Societies.Where(s => s.GivesXp))
    {
        var lo = rt.Xp(s, s.QuestLevel); var hi = rt.Xp(s, s.LevelMax);
        var from = rt.Ratio(s.Id) is { } own ? $"own {own:0.00}x" : rt.NearestRatio(s) is { } n ? $"{n.Ratio:0.00}x from {n.From}" : "formula";
        Console.WriteLine($"  [{from,-30}] {s.Name,-11} Lv {s.QuestLevel}: {lo.Xp,10:N0} {lo.Source,-10} ({(double)lo.Xp / data.ExpToNext(s.QuestLevel):P1})   Lv {s.LevelMax}: {hi.Xp,10:N0} {hi.Source,-10} ({(double)hi.Xp / data.ExpToNext(s.LevelMax):P1})");
    }
}
Console.WriteLine(fails == 0 ? "All XP checks passed." : $"{fails} XP check(s) FAILED.");


// Days to max rank for crafting/gathering societies, from a fresh start (wiki: Dwarves Friendly -> Bloodsworn 27 days).
Console.WriteLine("== Days to max rank (crafting/gathering), from the start rank with an empty bar");
foreach (var s in data.Societies.Where(s => s.StopsAtMax))
{
    var start = data.RepPerQuest[s.Id].Keys.Min();
    var days = data.DaysToMax(s, start, 0, 0, 0);
    Console.WriteLine($"  {s.Name,-11} from {data.RankName(start),-10} rep/quest {string.Join(",", data.RepPerQuest[s.Id].Select(p => $"r{p.Key}:{p.Value}"))}  -> {data.RankName(s.MaxRank)} in {days} days");
}
var dw = data.Societies.First(s => s.Name == "Dwarves");
Expect($"Dwarves from Friendly: {data.DaysToMax(dw, 3, 0, 0, 0)} days (wiki 27)", Math.Abs((data.DaysToMax(dw, 3, 0, 0, 0) ?? 0) - 27) <= 1);
Expect("maxed: no days", data.DaysToMax(dw, 8, 0, 0, 0) == null);
Expect($"Sworn 1700/1730, none done today: 1 day (today) -> {data.DaysToMax(dw, 7, 1700, 1730, 0)}", data.DaysToMax(dw, 7, 1700, 1730, 0) == 1);
Expect($"Sworn 1700/1730, 3 done today: tomorrow -> {data.DaysToMax(dw, 7, 1700, 1730, 3)}", data.DaysToMax(dw, 7, 1700, 1730, 3) == 1);
Expect($"bar full at Honored (rank-up waiting): {data.DaysToMax(dw, 6, 1320, 1320, 0)} days", data.DaysToMax(dw, 6, 1320, 1320, 0) is > 0);
Console.WriteLine("\nQuest level by rank (ARR societies rise with rank):");
{
    var sy = data.Societies.First(s => s.Name == "Sylphs");
    Expect("Sylphs need Lv 42 at Neutral", sy.QuestLevelAt(1) == 42);
    Expect("Sylphs need Lv 45 at Recognized", sy.QuestLevelAt(2) == 45);
    Expect("Sylphs need Lv 48 at Friendly and Trusted", sy.QuestLevelAt(3) == 48 && sy.QuestLevelAt(4) == 48);
    Expect("Kojin stay Lv 60 at every rank", data.Societies.First(s => s.Name == "Kojin").QuestLevelAt(6) == 60);
    var all = data.CombatClasses.Concat(data.Crafters).Concat(data.Gatherers).ToList();
    SocietyState? St(uint id) => id == sy.Id ? new SocietyState { Rank = 2, Reputation = 100, Needed = 500 } : Maxed(data.ById[id]);
    foreach (var mode in new[] { PlanMode.Leveling, PlanMode.Reputation })
    {
        // Every combat class at 44: below the Recognized pool's 45.
        var low = Planner.Build(data, new PlanInput(12, St, idx => data.CombatClasses.Any(c => c.ExpArrayIndex == idx) ? 44 : 100, 100, Mode: mode));
        Expect($"{mode}: Recognized Sylphs with only Lv 44 combat classes are skipped (needs Lv 45)",
            low.Rows.All(r => r.Society.Id != sy.Id || r.ToTake == 0) && low.Blocked.Any(b => b.Society.Id == sy.Id && b.Note.Contains("Lv 45")));
        var ok = Planner.Build(data, new PlanInput(12, St, idx => data.CombatClasses.Any(c => c.ExpArrayIndex == idx) ? 45 : 100, 100, Mode: mode));
        Expect($"{mode}: Recognized Sylphs planned with a Lv 45 class", ok.Rows.Any(r => r.Society.Id == sy.Id && r.ToTake == 3));
    }
}

Console.WriteLine("\nUnlocking societies:");
{
    Expect("every society has an unlock quest", data.Societies.All(s => data.UnlockQuestOf.ContainsKey(s.Id)));
    var ark = data.Societies.First(s => s.Name == "Arkasodara");
    var arkQ = data.UnlockQuestOf[ark.Id];
    Expect("Arkasodara unlock quest is Hippos Born to Run (Lv 80)", data.UnlockQuests[arkQ].Name == "Hippos Born to Run" && data.UnlockQuests[arkQ].Level == 80);
    foreach (var s in data.Societies)
    {
        var none = data.NextUnlockStep(s.Id, _ => false, _ => false);
        var allButUnlock = data.NextUnlockStep(s.Id, q => q != data.UnlockQuestOf[s.Id], _ => false);
        Console.WriteLine($"  {s.Name,-12} unlock: {data.UnlockQuests[data.UnlockQuestOf[s.Id]].Name} · with nothing done: {(none!.MainScenario ? "main scenario " : "")}{none.Quest.Name}");
        if (allButUnlock?.IsUnlockQuest != true) Expect($"{s.Name}: only the unlock quest left -> it is the next step", false);
    }
    Expect("Arkasodara with nothing done waits on the main scenario", data.NextUnlockStep(ark.Id, _ => false, _ => false)!.MainScenario);
    // Main scenario done, side quests not: the first side quest whose prerequisites are done.
    var msqDone = data.NextUnlockStep(ark.Id, q => data.UnlockQuests.TryGetValue(q, out var u) && u.MainScenario, _ => false)!;
    Expect($"Arkasodara with the main scenario done: a side quest first ({msqDone.Quest.Name})", !msqDone.MainScenario && !msqDone.IsUnlockQuest);
    var budding = data.NextUnlockStep(ark.Id, q => q != 70033 && q != arkQ, q => q == 70033)!;
    Expect("Arkasodara: only A Budding Adventure and the unlock left -> A Budding Adventure, in journal", budding.Quest.Id == 70033 && budding.Accepted);
    Expect("unlocked (unlock quest done) -> no step", data.NextUnlockStep(ark.Id, q => q == arkQ, _ => false) == null);

    // Planner: Arkasodara and Omicrons locked (unlock quest next), Pelupelu locked behind the main scenario, the rest maxed.
    var omi = data.Societies.First(s => s.Name == "Omicrons");
    var pel = data.Societies.First(s => s.Name == "Pelupelu");
    var qit = data.Societies.First(s => s.Name == "Qitari");
    SocietyState? St(uint id)
    {
        var s = data.ById[id];
        if (id == ark.Id || id == omi.Id) return new SocietyState { Rank = 0, Unlock = data.NextUnlockStep(id, q => q != data.UnlockQuestOf[id], _ => false) };
        if (id == pel.Id) return new SocietyState { Rank = 0, Unlock = data.NextUnlockStep(id, _ => false, _ => false) };
        if (id == qit.Id) return new SocietyState { Rank = 4, Reputation = 0, Needed = 1000 };
        return Maxed(s);
    }
    var plan = Planner.Build(data, new PlanInput(12, St, _ => 100, 100, Mode: PlanMode.Reputation));
    foreach (var r in plan.Rows) Console.WriteLine($"  {r.Tier,-11} {r.Society.Name,-11} take {r.ToTake} days {r.DaysToMax} {r.Note}");
    var unlockRows = plan.Rows.Where(r => r.Tier == PlanTier.Unlock).ToList();
    Expect("3 locked societies listed first, before the dailies", unlockRows.Count == 3 && plan.Rows.Take(3).All(r => r.Tier == PlanTier.Unlock));
    Expect("unlock rows take no allowances and aren't finished", unlockRows.All(r => r.ToTake == 0 && !r.Finished));
    Expect("doable unlocks before the one waiting on the main scenario", unlockRows[^1].Society.Id == pel.Id && unlockRows[^1].Unlock!.MainScenario);
    Expect("doable unlocks longest to max first", unlockRows[0].DaysToMax >= unlockRows[1].DaysToMax);
    Expect("Qitari still gets its 3 quests", plan.Rows.Any(r => r.Society.Id == qit.Id && r.ToTake == 3));
    Expect("estimate counts the locked societies (at least a full Neutral → Bloodsworn run)", plan.AllMaxDays >= unlockRows.Max(r => r.DaysToMax) && plan.SocietiesLeft == 4);
    var lev = Planner.Build(data, new PlanInput(12, St, _ => 100, 100, Mode: PlanMode.Leveling));
    Expect("Leveling mode lists no unlock rows", lev.Rows.All(r => r.Tier != PlanTier.Unlock));
}

Console.WriteLine("\nNearest aetheryte to each quest-giver:");
{
    var gd2 = new GameData(sqpack);
    var aeth = new Aetherytes(gd2.GetExcelSheet<Lumina.Excel.Sheets.Aetheryte>()!, gd2.GetSubrowExcelSheet<Lumina.Excel.Sheets.MapMarker>()!);
    var missing = 0;
    foreach (var s in data.Societies)
    {
        var a = aeth.Nearest(s);
        if (a == null) missing++;
        Console.WriteLine($"  {s.Name,-12} {s.Place,-24} ({s.X:0.0}, {s.Y:0.0}) -> " + (a == null ? "none in zone" : $"{a.Name} ({a.X:0.0}, {a.Y:0.0}), {Aetherytes.Dist(a.X, a.Y, s.X, s.Y):0.0} away"));
    }
    Expect("most societies have an aetheryte in the quest-giver's zone", missing <= 3);
    var nam = data.Societies.First(s => s.Name == "Namazu");
    Expect("Namazu -> Dhoro Iloh", aeth.Nearest(nam)?.Name == "Dhoro Iloh");
}

Console.WriteLine(fails == 0 ? "All checks passed." : $"{fails} check(s) FAILED.");

sealed class LuminaSheets(GameData gd) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => gd.GetExcelSheet<T>()!;
}
