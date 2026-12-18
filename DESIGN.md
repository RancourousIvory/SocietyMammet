# Society Mammet: design

A Dalamud plugin (API 15) that shows a **daily allied society quest plan**: which societies to do with today's 12 allowances, in what order, and **which class to be on** for each. It's a sibling of Island Mammet and Leve Mammet and uses their patterns: borderless Accountant-style overlay, a `/asq` checklist window, a server info bar entry, no chat messages.

> This is the original design, kept for background. The [README](README.md) describes the plugin as it is. Main differences: the class for an XP society is picked by role and then by highest level, not by XP share; a click can optionally change gearset and teleport (off by default); and per-society skips, leveling-focus classes, choosing the XP societies, a "newest expansion only" setting and a Classes tab were never built.

Status: steps 1 (widget), 2 (planner) and 3 (XP recording) built 2026-11-22; see README.md. Since 2026-11-22, every combat society with a scaling band (HW and SB too) is checked for the XP tier automatically, and leftover allowances go to crafting/gathering before combat societies that give no XP. On 2026-11-23 the XP tier was narrowed to Pixies, Arkasodara and Pelupelu (`Society.GivesXp`, Shadowbringers onward): Kojin paid only 2.65× the formula against 5.9× for Pixies and Arkasodara, so Vanu Vanu, Vath, Kojin, Ananta and the ARR combat societies are planned like crafting/gathering (reputation only, days to Bloodsworn, stop at max rank). On 2026-12-12 a toggle was added: Leveling (the plan above) or Reputation (every society to max rank, most days left first, rank-up days before that, `Planner.BuildReputation`). Step 4 is done except the Classes tab.

## Goals

1. **XP first.** Societies whose quests give significant XP go first, each paired with the combat class that gets the most out of it. This holds even when the society is already Bloodsworn and the reputation is wasted.
2. **Then the newest expansion.** Remaining allowances go to the other societies of the most recent expansion you have unlocked, then the one before, and so on.
3. **Crafting and gathering societies stop at Bloodsworn.** Combat societies keep going after max rank (XP and currency); crafting and gathering ones drop off the list for good.
4. **Live from the game.** Ranks, reputation, allowances, today's accepted/finished quests and class levels all come from the client. Everything static comes from the game's own sheets, so new patches mostly just work.

Non-goals: accepting, doing or turning in quests; acting without a click. (Teleporting was a non-goal at first. Since 2026-12-13 a click can do it, and it's off by default.)

## What the game data says

Pulled from the installed game's `BeastTribe`, `BeastReputationRank`, `Quest` and `ParamGrow` sheets on 2026-11-22.

### Societies

| Expansion | Society | Daily quests for | Quest level (XP scales to) | ExpFactor | Max rank |
|---|---|---|---|---|---|
| ARR | Amalj'aa, Sylphs, Kobolds, Sahagin | Combat | 41–49 (fixed) | 75 | 4 Trusted |
| ARR | Ixal | Crafting | 1+ | 600–800 | 7 Sworn |
| HW | Vanu Vanu, Vath | Combat | 50 (→59) | 100 | 8 Bloodsworn |
| HW | Moogles | Crafting | 50 | 620 | 8 |
| SB | Kojin, Ananta | Combat | 60 (→69) | 100 | 8 |
| SB | Namazu | Crafting + gathering | 60 | 600 | 8 |
| ShB | **Pixies** | Combat | **70 (→79)** | 100 | 8 |
| ShB | Qitari | Gathering | 70 | 100 | 8 |
| ShB | Dwarves | Crafting | 70 | 100 | 8 |
| EW | **Arkasodara** | Combat | **80 (→89)** | **150** | 8 |
| EW | Omicrons | Gathering | 80 | 100 | 8 |
| EW | Loporrits | Crafting | 80 | 100 | 8 |
| DT | **Pelupelu** | Combat | **90 (→99)** | **150** | 8 |
| DT | Mamool Ja | Gathering | 90 | 100 | 8 |
| DT | Yok Huy | Crafting | 90 | 100 | 8 |

Rank names: 1 Neutral, 2 Recognized, 3 Friendly, 4 Trusted, 5 Respected, 6 Honored, 7 Sworn, 8 **Bloodsworn** (shown as "Allied" in the sheet's other name column). ARR combat societies top out at Trusted and the Ixal at Sworn.

### Things this changes from the brief

- **Pelupelu belongs in the XP tier too.** Its quests scale 90→99 with the same 1.5× ExpFactor as Arkasodara, so it's the XP society for a combat class in its 90s. The design treats the XP tier as a rule, not a fixed list: any combat society whose quests scale (`LevelMax > 0`) and where you have a class in the band. Pixies, Arkasodara and Pelupelu are on by default; the HW and SB combat societies (50s and 60s) can be switched on in settings, but those levels go fast through other content.
- **XP only counts inside the band.** A Pixie quest pays XP for the quest level, which scales with your class up to 79. A Lv 85 class doing Pixies gets the Lv 79 amount, which is tiny next to what Lv 85 needs; a Lv 100 class gets nothing. A class below 70 can't accept it at all.
- **Step 2 is small in practice.** 3 XP societies × 3 quests = 9 of the 12 allowances, so on a day when all three XP societies apply, step 2 is one society (3 quests). When no class is in a band, that society leaves the XP tier and its 3 quests go to step 2.

### Rough XP per quest (estimate)

Using the usual community formula `ScaledQuestXP × QuestExpModifier × ExpFactor / 100`, at the bottom and top of each band:

| Society | Class level | XP per quest | % of that level |
|---|---|---|---|
| Pixies | 70 / 79 | ~54k / ~57k | 1.8% / 1.1% |
| Arkasodara | 80 / 89 | ~168k / ~191k | 2.8% / 1.8% |
| Pelupelu | 90 / 99 | ~373k / ~418k | 2.8% / 1.8% |

The formula is unverified, so the plugin records the real XP of each turn-in (class XP before and after) and uses those numbers once it has them. The ranking below only needs the *shape*: within a band, a lower class gets a bigger share of a level per quest.

## The daily plan

### Inputs

- Today's allowances left (`QuestManager.GetBeastTribeAllowance()`), resets at 15:00 UTC.
- Per society: unlocked or not, rank, reputation / needed (`QuestManager.BeastReputation`, `GetBeastTribeRank`, `GetBeastTribeCurrentReputation`, `GetBeastTribeNeededReputation`).
- Today's society quests: accepted and finished (`QuestManager.DailyQuests`, `IsDailyQuestCompleted`), so a society that already has 3 today drops out.
- Class levels (`PlayerState.ClassJobLevels` by `ClassJob.ExpArrayIndex`, so GLA/PLD count once; limited jobs like BLU excluded, as the quests exclude them).
- Static: society type, quest level and `LevelMax`, ExpFactor, issuer NPC and position, all from the sheets.

Member names are from the installed `FFXIVClientStructs.xml`; exact signatures get confirmed by reflection before coding, as for the other two plugins.

### Step 1: XP societies

For each enabled XP society that is unlocked and has quests left today:

1. **Candidate classes** = combat classes with level in the society's band (quest level ≤ class level ≤ `LevelMax`). Pixies: 70–79, Arkasodara: 80–89, Pelupelu: 90–99.
2. **Pick the class** with the highest XP per quest as a share of its current level (from recorded XP once known, else the estimate). In practice that's the lowest-level class in the band. Ties go to a class you've starred as a "leveling focus" in settings, then to the one closest to its next level (finishing a level feels better).
3. Plan up to 3 quests on that class. Reputation is shown but ignored for the decision, including at Bloodsworn.
4. No class in the band → the society isn't an XP society today and falls through to step 2 as an ordinary combat society.

Order within step 1: highest XP share first, so if you only have time for one block, it's the best one.

Classes change level mid-session. The plan recomputes on every level-up, so if a class hits 80 during its third Pixie quest, the next plan shows Arkasodara for it.

### Step 2: newest expansion, then older

Remaining allowances go through the other societies, newest expansion first (DT → EW → ShB → SB → HW → ARR):

- **Skip** societies that are locked, already have 3 today, or are crafting/gathering at max rank (Bloodsworn, or Sworn for Ixal and Trusted for ARR combat societies; read from `BeastTribe.MaxRank`, not hard-coded).
- **Keep** combat societies at max rank. They still pay currency and, if a class happens to be in the band, XP; the row says which.
- **Crafting/gathering rows** say which class type is needed and whether you have one at the quest level (e.g. "needs a Lv 90 gatherer: MIN 92 ✓").
- Within one expansion: societies still ranking up first, then maxed combat ones. Among those still ranking up, the one closest to its next rank goes first.
- If a society's bar is full and the next rank needs a story quest, the row says "rank-up quest waiting" instead of planning dailies that would earn no reputation (unless it's a combat society in the XP tier, where the XP still counts).

Settings can cap step 2 at one expansion ("only the newest") instead of falling back to older ones.

### Row states

`to do` → `accepted` (in journal) → `done` (3/3 today). Done comes from the daily quest flags, not from counting allowances, so quests done on another day or another class don't confuse it. Right-click a society to skip it for today.

## Widget

Borderless, shown after the daily reset until the allowances are spent (or dismissed for the day):

```
 Allied societies  9/12 left · reset in 6:12      [×]
 ─────────────────────────────────────────────────────
 XP
  Arkasodara   ☐☐☐  as DRG 82  ~2.6%/quest   Bloodsworn
  Pixies       ☑☐☐  as SMN 74  ~1.6%/quest   Sworn 1200/1730
  Pelupelu     ☐☐☐  as WHM 91  ~2.7%/quest   Honored
 Dawntrail
  Yok Huy      ☐☐☐  any crafter Lv 90 ✓       Friendly 300/510
 ─────────────────────────────────────────────────────
 Next: switch to DRG for Arkasodara (Thavnair)
```

(Values above are placeholders.)

- **Header:** allowances left and time to the 15:00 UTC reset.
- **Rows:** society, three boxes for today's quests, the recommended class and its level (XP tier), the estimated or recorded XP share, and rank with reputation.
- **Click a society** to flag its quest-giver on the map; hover for zone and nearest aetheryte.
- **Class hint:** if your current class isn't the one the next row wants, a line says so. The plugin never switches gearsets unless click to travel is on and you click a row.
- Hides in duties, combat and cutscenes (each configurable), lock position, opacity, **×** hides until the next reset: as in the other Mammets.
- **Server info bar:** `ASQ 9/12`; click to open the checklist.

## Checklist window (`/asq`)

1. **Today:** the widget's list, larger, with per-society skip and "recompute".
2. **Societies:** every society: unlocked, rank, reputation bar, max rank, type, quest band, days to max at 3/day (from rep per quest).
3. **Classes:** each combat class, its level, which XP society it's in band for, and recorded XP per quest.
4. **Settings:** which societies count as XP societies, leveling-focus classes, step-2 fallback depth, widget options.

`/asq` opens the checklist, `/asq widget` toggles the widget.

## Code layout (mirrors the other Mammets)

| File | Role |
|---|---|
| `Plugin.cs` | Services, commands, DTR entry, framework update throttle (1 s) |
| `SocietyData.cs` | Sheets → societies (type from daily quests' `ClassJobCategory0`, band from `ClassJobLevel`/`LevelMax`, ExpFactor, max rank, issuer and map position) |
| `GameState.cs` | Allowances, ranks and reputation, today's daily quests, class levels; raises "changed" |
| `XpLog.cs` | Estimated XP per quest from `ParamGrow`; recorded XP from turn-ins, per society and level |
| `Planner.cs` | Steps 1 and 2 (pure functions, testable offline) |
| `Widget.cs`, `PlanView.cs`, `SocietyView.cs` | Overlay, and the plan and society tables it shares with the window |
| `Travel.cs`, `Aetherytes.cs`, `Clicks.cs` | Optional click to travel: gearset, nearest aetheryte, teleport |
| `MainWindow.cs` | Checklist tabs |
| `Configuration.cs` | Settings, recorded XP, daily rank snapshots |
| `tests/SocietyHarness` | Builds `SocietyData` from the game's sqpack and runs `Planner` against made-up class levels and ranks |

## Build order

1. **MVP:** `SocietyData` + `GameState` + a widget listing societies with rank, reputation, today's count and allowances.
2. `Planner` + harness: XP tier with class picks, step 2 ordering.
3. XP recording on turn-in; switch the estimate to real numbers.
4. Checklist tabs, map flags, DTR entry.

## Risks

- Plugins are third-party tools and against the game's terms of service, read-only or not. This one only reads, except for click to travel.
- XP shares are estimates until a few turn-ins have been recorded per society.
