# Society Mammet

> [!NOTE]
> **AI disclosure:** This plugin was created with the use of AI (Anthropic's Claude).

A Dalamud plugin (API 15) for daily allied society quests. It shows your allowances, the time to the daily reset, and **today's plan**: which societies to do, in what order, and on which class.

It reads your quests, ranks and class levels from the game and does nothing on its own. One optional feature acts for you: with **click to travel** turned on in Settings (it's off by default), clicking a society in the plan changes your gearset and teleports you, which costs gil as usual.

## Today's plan

There are two plan modes. Switch with the **XP / Rep** button on the widget, the radio buttons in Settings, or `/asq xp`, `/asq rep`, `/asq mode` (toggle).

- **Leveling** (default): XP societies for your combat classes first, as described below.
- **Reputation**: every unlocked society below max rank (combat, crafting and gathering), ordered so that **all of them reach max rank on the earliest day**. **Rank-up days go first**: a society whose bar is already full (rank-up quest ready), then one whose remaining quests today fill it, is planned for 6 quests (its 3, the rank-up quest, then the 3 bonus quests the rank-up opens). The bonus only exists that day, so it's never left unused. **Rank up as early as possible:** a rank-up day needs the quests that fill the bar plus the 3 bonus quests the rank-up opens (a full bar: the rank-up quest, then 3). Those come first. The rest of that day's 6 are ordinary quests and only get allowances after every other society has had its share. If even that doesn't fit (for example after the three Dawntrail societies with "latest expansion first" on), a full bar waits under "Skipped today" for a day with 3 allowances free, and a bar that today's quests would fill is filled, with the rank-up quest left for a later day. Bonus quests from a rank-up earlier today stay at the top with the rank-up days, because they're gone after the reset. **3-a-day cycle:** each rank's bar takes a fixed number of quests (510 at 60 a quest is 9, but 990 at 50 for Moogles is 20), so a bar can fill partway through a day. When the quests left to fill aren't a whole number of 3-quest days, the plan does 1 or 2 that day instead of 3 (`2 today to get on a 3-a-day cycle`). From then on every day is 3 and the bar fills on a day's 3rd quest: accept 3, turn in 3, rank-up quest, 3 bonus. The allowances saved go to the next society, or back to this one if nobody else needs them. This is skipped before the rank-up to max rank, which opens no bonus. It is also skipped when the society's rank-up day (looking ahead at 3 a day for every society) would no longer fit in 12 allowances: an aligned rank-up day costs 6, so three on one day would need 18. A rank-up day that can't fit its bonus quests takes only the quests that fill the bar, because reputation past a full bar is lost. The rank-up to max rank (Bloodsworn, or Sworn/Trusted for Ixal and ARR) opens no bonus, so that row just says to do the rank-up quest. After that, **most days to max rank first**. No plan can beat the larger of (quests left ÷ 12) and (the longest society's days, at 3 a day); doing the long ones first keeps four societies in play, with no idle allowances, for as long as possible, which reaches that bound. Example: four 4-day and two 8-day societies finish on day 8 this way, but on day 12 if the short ones go first (the two long ones end up alone at 6 a day). With four societies or fewer the order makes no difference. Rows show days to max rank; the top line shows how many societies are left and `all done in ~N days` (the longest single society at 3 a day, or every quest left at 12 a day, whichever is longer, without rank-up bonus quests). A combat society gets a combat class that also earns XP from it when you have one in its band (same role order as Leveling, marked `XP too`); otherwise any class at the quest level. Societies already at max rank, including XP societies, aren't planned. Missing classes go under "Skipped today". To know a society already ranked up today (and so has 6 quests, not 3), the plugin saves each character's ranks at its first read after the daily reset; a rank-up before the plugin's first read that day isn't seen.
  - **Unlock first.** Locked societies are listed at the top of the plan, under "Unlock first", longest to max rank first (about 22 to 34 days to Bloodsworn, depending on the society). Unlocking one starts its clock, and the longest ones are the ones that end up last. Each row shows the next step: the unlock quest itself, the side quest before it that you can pick up now (`· in journal` when accepted), or the main scenario quest it waits on (those go below the ones you can do). Click it to teleport to the nearest aetheryte and flag that quest's giver. Unlock quests use no allowances, so the dailies below are planned as usual. Once a society is unlocked it joins the plan on the next read. The `all done in ~N days` estimate counts locked societies as if you unlocked them today. The chain comes from the game data: the society's first story quest and its prerequisite quests, followed back until a main scenario quest.
- **Latest expansion first** (Settings, off by default, works in both modes): every society from the newest expansion that's below max rank goes to the top of the plan under its own heading (`Dawntrail first`), XP or not, and gets allowances before anything else. The rest of the plan follows the mode's usual order. In Leveling, with no class in Pelupelu's band, that means Pelupelu, Mamool Ja and Yok Huy for reputation, then the fourth slot goes to the best XP society left (Arkasodara for a class in its 80s). Pelupelu is planned even when "spend leftover allowances on combat societies" is off. In Reputation mode the newest expansion's societies go ahead of rank-up days and most-days-left elsewhere.

Leveling mode, worked out again whenever your class levels, XP, ranks, allowances or today's quests change:

1. **XP.** The XP societies are Pixies (70–79), Arkasodara (80–89) and Pelupelu (90–99). Recorded turn-ins paid 5.9× the formula there but only 2.65× for Kojin, so the older combat societies are planned for reputation instead (see 2). Each XP society is checked against all your combat classes. If one of them is inside the band and below your level cap, the society goes in the XP group with one of the classes inside the band, picked by role first: magical ranged DPS (BLM, SMN/SCH, RDM, PCT), then physical ranged (BRD, MCH, DNC), melee, healer, tank. Within the first role that has a class in the band, the highest level wins. SMN and SCH share a level, so that slot counts as a caster. Rank doesn't matter: a Bloodsworn society still counts, marked "XP only". Each XP row also shows **days until the class leaves the band** (e.g. `Lv 80 in 6 days`, or `Lv 80 today`): its live XP into the level, 3 of that society's quests a day (today counted while it has quests left), at the planned XP per quest for each level on the way, until LevelMax + 1 (or the level cap for Pelupelu). XP from other content isn't counted, so it's the slowest case. With your recorded Pixies XP, Lv 79 from 0 XP is 6 days and Lv 70 is 39 days. The highest-level society goes first (Pelupelu, then Arkasodara, then Pixies, and so on), and gets allowances first when there aren't enough for every XP society.
2. **Reputation (to max rank).** Allowances left after that go to the reputation-only societies below max rank: crafting, gathering, and the low-XP combat ones (Vanu Vanu, Vath, Kojin, Ananta, and the ARR combat societies). They are ordered, newest expansion first (within one expansion, the one closest to its next rank). Each gets the lowest class of the right type (crafter, gatherer or combat) at the quest level that can still level, or your highest if all are capped. A society is skipped (listed under "Skipped today" in `/asq`) when you have no class at its quest level, or its bar is full and it needs a rank-up quest. Instead of XP, these rows show **days to max rank** (e.g. `Bloodsworn in 12 days`, or `Bloodsworn today`): 3 quests a day, today counted while it has quests left, each rank-up quest done the day it opens (it unlocks 3 bonus quests that day). It uses the live bar for the current rank, then each rank's required reputation (510 Friendly … 1730 Sworn) and reputation per quest (60 for Namazu onward, 50 Moogles, 20–50 Ixal) from the game data. From a fresh Friendly that's 26 days, one less than the wiki's 27 because the wiki counts the starting day as day 0. The Societies tab shows the same number for every reputation-only society, and they drop off once they reach max rank.
3. **XP societies with no class in band** (setting, on by default): anything still left goes to XP societies nobody can level from right now, ranking-up ones first, then max-rank ones for their currency.

ARR combat societies have fixed-level quests and are reputation-only. When a class levels out of a band mid-session, the plan moves it on the next read.

### XP per quest: recorded, then calibrated, then estimated

Each time an XP society quest (Pixies, Arkasodara, Pelupelu) turns in, the plugin records the XP your current class actually got: a snapshot of the class's level and XP from the read before, compared with the reads after (it waits up to 5 s for the XP to arrive, and counts across a level-up). It doesn't record if you change class first, if you're at the level cap, or if no XP arrives. Samples are kept in the plugin config (last 500). Crafting and gathering turn-ins aren't recorded: their quests don't scale with level, so a crafter above the quest level gets a meaningless number.

For the plan, each society/level uses the best number available:

1. **Recorded** at that quest level (median if several). Shown without `~`.
2. **Calibrated:** the formula scaled by the median recorded ÷ formula ratio of that society's other turn-ins, so one Arkasodara turn-in at Lv 82 also corrects Lv 80–89. A society with no turn-ins yet uses the median ratio of the measured XP societies from the nearest expansion: the formula was 5.9× low for both Pixies and Arkasodara on 2026-11-22, so Pelupelu is scaled by Arkasodara's ratio until it gets its own. With those turn-ins, Arkasodara at 89 comes out at 1,124,392, exactly the wiki's top figure; at 80 it's 992,970 against the wiki's 841,500 (about 18% high at the bottom of a band).
3. **Estimate:** the community formula on the game's `ParamGrow` table (`ScaledQuestXP × QuestExpModifier × ExpFactor / 100`), about 1.1–2.8% of a level per quest.

Rested XP, buffs or an Armoury Bonus (if they apply to quests) end up in the recorded number. That's fine for ranking when you mostly play the same way, but a recorded number can be higher than another class would get.

## What's in this version

**Widget** (small borderless window, like the other Mammets):

- `Allied societies 9/12 left · reset in 6:12` (reset is 15:00 UTC). Click the title to open the `/asq` window.
- Today's plan, grouped XP / Reputation (to max rank) / Combat (no XP): society, `done/planned` (`+1` for one in your journal), the class to use (`as DRG 82`), and for XP rows the estimated share of a level per quest. Hover for rank, notes and the quest-giver; click to flag it on the map (or travel there, see below).
- `Next: switch to DRG for Arkasodara` when the next row with quests left wants a different class than the one you're on.
- `N allowances with nothing worth planning` when the plan runs out of societies.
- Optional (Settings): every unlocked society below the plan, newest expansion first: today's count (`2/3`, `1/3 +1` when one more is in your journal), rank, and reputation / needed. When a bar is full it turns amber, because the next rank usually needs a rank-up quest.
- Reputation-only societies (crafting, gathering, and combat before Pixies) at max rank are marked finished and hidden by default. XP societies at max rank stay listed.
- Hover a society for its type, quest level band and quest-giver. Click it to flag the quest-giver on the map. Dragging the widget by a row doesn't count as a click.
- **Click to travel** (Settings, off by default): clicking a society in the plan also switches to the planned class's gearset (exact class/job first, else a job sharing its level) and teleports to the aetheryte nearest the quest-giver. The teleport is skipped if you're already in the zone and nearer than the aetheryte, not attuned, or the gearset change fails. In combat, in duties, or while casting or occupied, a click only flags. The tooltip says what a click will do, and right-click always flags only.
- Hides once today's allowances are spent and nothing is left in your journal, and in duties, combat and cutscenes (each configurable). **×** hides it until the reset; bring it back sooner with `/asq widget` or the **Show the widget again** button in `/asq`.
- Drag its edges or corners to resize it (a size too small for the plan scrolls). **Lock widget position and size** in Settings stops both moving and resizing.
- Server info bar: `ASQ 9/12`. Click it to open the window.

**`/asq` window:**

- **Today:** the plan, plus the societies skipped today and why.
- **Societies:** every society with type and quest levels.
- **XP:** the last turn-in's result, per society the number of turn-ins, the recorded ÷ formula ratio and what the plan uses at both ends of the band (recorded / cal. / est.), and the turn-in log. Ctrl+click **Clear recorded XP** to start over.
- **Checks:** the raw values the plugin reads: allowances, accepted count, rank and reputation from PlayerState next to QuestManager's raw `BeastReputation` entries, every `DailyQuests` entry with its flags, class levels, and the current class's XP slot, level and XP (plus how many turn-ins the fallback rule found). Compare with **Journal → Allied Societies** to confirm the reads.
- **Settings:** plan mode, widget options, click to travel, show locked societies, show finished crafting/gathering societies, latest expansion first, server info bar, list every society in the widget, spend leftover allowances on combat societies with no XP.

`/asq widget` brings back a widget closed with ×, or else turns the widget on or off. `/asq xp`, `/asq rep` and `/asq mode` change the plan mode.

## Language support

English game clients only, for now. Want another language? [Open an issue](https://github.com/RancourousIvory/SocietyMammet/issues/new) and say which one you play in.

## Install

Society Mammet isn't in the official Dalamud plugin list. Add the Mammet plugins repository, which covers all the Mammet plugins, instead:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into an empty row, click **+**, tick **Enabled**, and **Save**:
   ```
   https://raw.githubusercontent.com/RancourousIvory/MammetPlugins/main/repo.json
   ```
3. Type `/xlplugins`, search for **Society Mammet** and install it. Updates arrive through the plugin installer like any other plugin.

Custom repositories aren't reviewed by the Dalamud team. Only add repositories you trust.

## Building from source

1. Build: `dotnet build -c Release` in `SocietyMammet/` (needs the .NET 10 SDK and XIVLauncher installed).
2. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations** → add
   the full path to `SocietyMammet\bin\Release\SocietyMammet.dll` in your clone → Save.
3. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable **Society Mammet**.

After a rebuild, disable and re-enable the plugin (or turn on auto-reload in the dev plugin list).

## Releasing

Push a version tag such as `v0.1.0.0`. The Release workflow builds the plugin with that version, attaches `latest.zip` to a GitHub release, and updates `repo.json` on `main`.

## Checking outside the game

`tests/SocietyHarness` builds the society table from your installed game data and prints it (type, quest level band, ExpFactor, max rank, quest-giver), plus the combat classes:

```
dotnet run -c Release --project tests/SocietyHarness
```

Run on 2026-11-22: 20 societies, 566 daily quests, 20 combat classes (SMN/SCH share one level, Blue Mage excluded).

It then prints the estimated XP per quest at both ends of each band and runs the planner on four made-up characters: three combat classes in bands (Pelupelu, Arkasodara, Pixies, then Mamool Ja), no combat class in a band (four crafting/gathering societies, Dawntrail first), a mid-day state with Pixies 2/3 done and no Lv 90 gatherer (Mamool Ja skipped), and everything capped (combat societies for currency).

Last come checks of the XP recorder (XP a read late, a level-up during the turn-in, a class change, a timeout, the level cap) and the XP table (recorded, calibrated across the band, estimate with no samples). All passed on 2026-11-22.

## License

Society Mammet is licensed under the [GNU Affero General Public License v3.0](LICENSE).
