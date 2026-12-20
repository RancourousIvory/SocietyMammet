using Dalamud.Bindings.ImGui;

namespace SocietyMammet;

/// <summary>Today's plan, shared by the widget and the window.</summary>
public static class PlanView
{
    public static void Draw(Plugin plugin, bool detailed)
    {
        if (plugin.Plan is not { } plan)
            return;
        if (plan.Mode == PlanMode.Reputation)
        {
            ImGui.TextColored(Widget.Amber, plan.SocietiesLeft == 0
                ? "Every society is at max rank."
                : $"{plan.SocietiesLeft} {(plan.SocietiesLeft == 1 ? "society" : "societies")} below max rank"
                  + (plan.AllMaxDays is { } all ? $" · all done in ~{all} day{(all == 1 ? "" : "s")}" : ""));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Reputation mode: rank-up days first (6 quests), then most days to max rank first, so four societies stay "
                    + "in play (no idle allowances) as long as possible and the last one finishes soonest. Estimate: the longest single society at 3 a day, or every quest left "
                    + "at 12 a day, whichever is longer. Rank-up bonus quests are left out, so it may come sooner. "
                    + "Locked societies count as if unlocked today: unlock them soon, longest first.");
        }
        if (plan.Rows.Count == 0)
        {
            ImGui.TextColored(Widget.Grey, "Nothing to plan: no unlocked society has quests left for you today.");
            if (detailed)
                DrawBlocked(plugin, plan);
            return;
        }

        if (!ImGui.BeginTable(detailed ? "plan" : "planw", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoHostExtendX))
            return;

        PlanTier? lastTier = null;
        var inLatest = false;
        foreach (var r in plan.Rows)
        {
            if (r.Latest && !inLatest)
            {
                // One header for the latest expansion's rows, whatever their tier.
                inLatest = true;
                lastTier = null;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(Widget.Grey, $"{r.Society.ExpansionName} first");
            }
            else if (!r.Latest && (inLatest || r.Tier != lastTier))
            {
                inLatest = false;
                lastTier = r.Tier;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(Widget.Grey, r.Tier switch
                {
                    PlanTier.Xp => "XP",
                    PlanTier.Unlock => "Unlock first: longest to max rank",
                    PlanTier.CraftGather => plan.Mode == PlanMode.Reputation ? "Reputation: most days left first" : "Reputation (to max rank)",
                    _ => "Combat (no XP)",
                });
            }

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(r.Finished ? Widget.Green : Widget.White, r.Society.Name);
            if (ImGui.IsItemHovered())
            {
                var s = r.Society;
                var st = plugin.State[s.Id];
                var travel = plugin.Config.ClickToTravel;
                var spot = Travel.Target(r);
                var click = !spot.Valid ? "" : travel ? plugin.Travel.Describe(r) : "Click: flag on the map";
                var where = r.Unlock is { } u
                    ? $"\n{(u.MainScenario ? "Main scenario quest" : u.IsUnlockQuest ? "Unlock quest" : "Before the unlock quest")}: {u.Quest.Name} (Lv {u.Quest.Level})"
                      + (u.Quest.HasLocation ? $"\n{u.Quest.Issuer}, {u.Quest.Place} ({u.Quest.X:0.0}, {u.Quest.Y:0.0})\n{click}" : "")
                    : s.HasLocation ? $"\n{s.Issuer}, {s.Place} ({s.X:0.0}, {s.Y:0.0})\n{click}" : "";
                var rank = st == null ? "" : $"\n{plugin.Data.RankName(st.Rank)}" + (st.Rank < s.MaxRank && st.Needed > 0 ? $" {st.Reputation}/{st.Needed}" : "");
                ImGui.SetTooltip($"{s.Name} ({s.ExpansionName}, {s.KindName})" + rank + (r.Note.Length > 0 ? $"\n{r.Note}" : "") + where);
                if (spot.Valid && Clicks.Clicked(ImGuiMouseButton.Left))
                {
                    if (travel)
                        plugin.Travel.Go(r);
                    else
                        plugin.Flag(spot);
                }
                else if (spot.Valid && Clicks.Clicked(ImGuiMouseButton.Right))
                    plugin.Flag(spot);
            }

            if (r.Unlock is { } step)
            {
                ImGui.TableNextColumn();
                ImGui.TextColored(Widget.Grey, "locked");
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TextColored(step.MainScenario ? Widget.Grey : Widget.Amber, r.Note
                    + (r.DaysToMax is { } d ? $" · ~{d} day{(d == 1 ? "" : "s")} to {plugin.Data.RankName(r.Society.MaxRank)} once unlocked" : ""));
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(step.MainScenario
                        ? $"{r.Society.Name} unlocks after main scenario quest {step.Quest.Name}."
                        : $"Unlock {r.Society.Name} soon: it has the most days to max rank, so starting it early keeps it from being the last one done.\n"
                          + "Unlock quests don't use allowances. Once unlocked it joins today's plan.");
                continue;
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{r.Done}/{r.Done + r.Left}" + (r.Accepted > 0 ? $" +{r.Accepted}" : ""));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{r.Done} turned in, {r.Accepted} in your journal, {r.ToTake} still to accept today");

            ImGui.TableNextColumn();
            if (r.Class != null)
                ImGui.TextUnformatted($"as {r.Class.Abbreviation} {r.ClassLevel}");
            else
                ImGui.TextColored(Widget.Grey, r.Tier == PlanTier.Combat ? "any combat" : "");

            ImGui.TableNextColumn();
            if (r.Tier == PlanTier.Xp)
            {
                var approx = r.XpSource == XpSource.Recorded ? "" : "~";
                ImGui.TextColored(Widget.Green, $"{approx}{r.XpShare:P1}/quest");
                if (r.DaysOutOfBand is { } band)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Widget.Grey, "· " + Fmt.OutOfBand(r.BandExitLevel, band, r.Done));
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{r.Class?.Abbreviation} {r.ClassLevel} reaches Lv {r.BandExitLevel} and leaves {r.Society.Name}'s range "
                            + $"after {band} day{(band == 1 ? "" : "s")} of its dailies (3 a day, counting today while it has quests left), "
                            + "at the planned XP per quest for each level. XP from anything else would make it sooner.");
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{approx}{r.XpEach:N0} XP per quest, {r.XpShare:P1} of level {r.ClassLevel}: " + r.XpSource switch
                        {
                            XpSource.Recorded => "recorded from your turn-ins at this quest level.",
                            XpSource.Calibrated => "formula scaled by what your turn-ins paid compared with it (this society's at other levels, or the nearest expansion's measured societies if none yet).",
                            _ => "formula estimate; nothing recorded for this society yet.",
                        }
                        + (r.Note.Length > 0 ? $"\n{r.Note}" : ""));
            }
            else if (r.Tier == PlanTier.CraftGather && r.DaysToMax != null)
            {
                ImGui.TextColored(r.RankUpToday ? Widget.Amber : Widget.Grey, Fmt.ToMax(plugin.Data, r.Society, r.DaysToMax, r.Done) + (r.Note.Length > 0 ? $" · {r.Note}" : ""));
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Days of dailies at 3 a day, counting today while it has quests left, if you do each rank-up quest "
                        + "the day it opens (that day gets 3 bonus quests, except the rank-up to max rank). Uses reputation per quest and per rank from the game data."
                        + (r.RankUpToday ? "\nRank-up day: this society can take 6 quests today, so it goes first." : ""));
            }
            else
                ImGui.TextColored(Widget.Grey, r.Note);
        }
        ImGui.EndTable();

        if (plugin.SwitchHint() is { } next)
            ImGui.TextColored(Widget.Amber, $"Next: switch to {next.Class!.Abbreviation} for {next.Society.Name}");
        if (plan.Unplanned > 0)
            ImGui.TextColored(Widget.Grey, $"{plan.Unplanned} allowance{(plan.Unplanned == 1 ? "" : "s")} with nothing worth planning");

        if (detailed)
            DrawBlocked(plugin, plan);
    }

    private static void DrawBlocked(Plugin plugin, Plan plan)
    {
        if (plan.Blocked.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(Widget.Grey, "Skipped today:");
            foreach (var b in plan.Blocked)
                ImGui.TextColored(Widget.Grey, $"  {b.Society.Name}: {b.Note}"
                    + (b.DaysToMax != null ? $" ({Fmt.ToMax(plugin.Data, b.Society, b.DaysToMax, b.Done)} once unblocked)" : ""));
        }
    }
}
