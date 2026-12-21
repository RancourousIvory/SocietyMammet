using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using RancourousIvory.Theme;

namespace SocietyMammet;

/// <summary>/asq window: every society, the raw game reads (to confirm them in game), and settings.</summary>
public sealed class MainWindow : ThemedWindow
{
    private readonly Plugin plugin;
    private bool openSettings;

    public MainWindow(Plugin plugin) : base("Society Mammet###SocietyMammetMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 300), MaximumSize = new Vector2(1400, 1200) };
        Size = new Vector2(560, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void OpenSettings()
    {
        IsOpen = true;
        openSettings = true;
    }

    public override void Draw()
    {
        if (!plugin.State.Valid)
        {
            openSettings = false;
            ImGui.TextColored(Widget.Grey, "Log in to a character to see allied societies.");
            ImGui.Separator();
            DrawSettings();
            return;
        }

        if (!ImGui.BeginTabBar("tabs"))
            return;
        if (ImGui.BeginTabItem("Today"))
        {
            DrawToday();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Societies"))
        {
            DrawSocieties();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("XP"))
        {
            DrawXp();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Checks"))
        {
            DrawChecks();
            ImGui.EndTabItem();
        }
        var flags = openSettings ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        openSettings = false;
        if (ImGui.BeginTabItem("Settings", flags))
        {
            DrawSettings();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawToday()
    {
        var s = plugin.State;
        ImGui.TextUnformatted($"{s.Allowances}/{SocietyData.AllowancesPerDay} allowances left · reset in {Fmt.Until(DateTime.UtcNow, s.NextResetUtc)} (15:00 UTC)");
        if (plugin.Config.LatestFirst)
            ImGui.TextWrapped("Latest expansion first: its societies below max rank, then the usual order.");
        ImGui.TextWrapped("Order: combat societies where one of your combat classes is inside the quests' XP band, highest level first (each with your highest "
            + "combat class inside that band), then crafting/gathering societies below max rank, newest expansion first"
            + (plugin.Config.FillWithCombat ? ", then combat societies for reputation or currency." : "."));
        DrawWidgetRestore();
        ImGui.Separator();
        PlanView.Draw(plugin, detailed: true);
    }

    /// <summary>A button to undo the widget's × (otherwise hidden until the reset).</summary>
    private void DrawWidgetRestore()
    {
        if (!plugin.Config.ShowWidget || !plugin.Widget.Dismissed)
            return;
        if (ImGui.Button("Show the widget again"))
            plugin.Widget.Restore();
        ImGui.SameLine();
        ImGui.TextColored(Widget.Grey, "Closed with ×, it comes back at the reset. Also: /asq widget.");
    }

    private void DrawSocieties()
    {
        var s = plugin.State;
        ImGui.TextUnformatted($"{s.Allowances}/{SocietyData.AllowancesPerDay} allowances left · reset in {Fmt.Until(DateTime.UtcNow, s.NextResetUtc)} (15:00 UTC)");
        ImGui.TextColored(Widget.Grey, "Hover a society for its quest-giver; click to flag it on the map.");
        ImGui.Separator();
        SocietyView.Draw(plugin, detailed: true);
    }

    /// <summary>Recorded turn-in XP, the per-society ratio to the formula, and what the plan uses at each band edge.</summary>
    private void DrawXp()
    {
        var d = plugin.Data;
        var samples = plugin.Config.XpSamples;
        ImGui.TextWrapped("Each XP society quest (Pixies, Arkasodara, Pelupelu) you turn in records the XP your class actually got (before/after, across level-ups). "
            + "The plan uses a recorded number when one exists at that quest level; otherwise it scales the formula by what "
            + "that society's turn-ins paid compared with the formula, or, for a society with no turn-ins yet, by the ratio of the "
            + "measured societies from the nearest expansion; with nothing recorded at all, the formula alone.");
        ImGui.TextColored(Widget.Grey, plugin.Recorder.Status);
        ImGui.Separator();

        if (ImGui.BeginTable("xpsoc", 5, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders))
        {
            foreach (var h in new[] { "Society", "Turn-ins", "Recorded ÷ formula", "Plan at band start", "Plan at band end" })
                ImGui.TableSetupColumn(h);
            ImGui.TableHeadersRow();
            foreach (var s in d.Societies.Where(s => s.GivesXp))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(s.Name);
                ImGui.TableNextColumn(); ImGui.TextUnformatted(samples.Count(x => x.Society == s.Id).ToString());
                ImGui.TableNextColumn(); ImGui.TextUnformatted(plugin.Xp.Ratio(s.Id) is { } r ? $"{r:0.00}×" : plugin.Xp.NearestRatio(s) is { } g ? $"— (using {g.Ratio:0.00}× from {g.From})" : "—");
                foreach (var lvl in new[] { s.QuestLevel, s.LevelMax > 0 ? s.LevelMax : s.QuestLevel })
                {
                    ImGui.TableNextColumn();
                    var (xp, src) = plugin.Xp.Xp(s, lvl);
                    ImGui.TextColored(src == XpSource.Recorded ? Widget.Green : src == XpSource.Calibrated ? Widget.White : Widget.Grey,
                        $"Lv {lvl}: {xp:N0}" + (src == XpSource.Recorded ? "" : src == XpSource.Calibrated ? " (cal.)" : " (est.)"));
                }
            }
            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.TextUnformatted($"Turn-ins ({samples.Count}, newest first):");
        if (ImGui.BeginTable("xplog", 6, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, new Vector2(0, 220)))
        {
            foreach (var h in new[] { "When", "Society", "Quest", "Class", "XP", "Formula" })
                ImGui.TableSetupColumn(h);
            ImGui.TableHeadersRow();
            foreach (var x in Enumerable.Reverse(samples))
            {
                if (d.ById.TryGetValue(x.Society, out var xs) && !xs.GivesXp)
                    continue; // reputation-only societies' turn-ins from before they stopped being recorded
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(x.At.ToLocalTime().ToString("MM-dd HH:mm"));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(d.ById.TryGetValue(x.Society, out var so) ? so.Name : x.Society.ToString());
                ImGui.TableNextColumn(); ImGui.TextUnformatted(d.QuestNames.GetValueOrDefault(x.QuestId, x.QuestId.ToString()));
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{d.ClassAbbrev.GetValueOrDefault(x.ClassJob, "?")} {x.ClassLevel}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(x.Xp.ToString("N0"));
                ImGui.TableNextColumn(); ImGui.TextColored(Widget.Grey, x.Estimate.ToString("N0"));
            }
            ImGui.EndTable();
        }

        var ctrl = ImGui.GetIO().KeyCtrl;
        if (!ctrl) ImGui.BeginDisabled();
        if (ImGui.Button("Clear recorded XP"))
            plugin.ClearXp();
        if (!ctrl) ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Hold Ctrl and click to delete every recorded turn-in.");
    }

    /// <summary>Raw values from QuestManager and PlayerState, to compare with the game's own windows.</summary>
    private void DrawChecks()
    {
        var s = plugin.State;
        var d = plugin.Data;
        ImGui.TextWrapped("Raw reads, to confirm against the game's Allied Society window (Journal → Allied Societies). "
            + "Rank/rep are PlayerState's methods; raw columns are QuestManager.BeastReputation[id − 1].");
        ImGui.TextUnformatted($"GetBeastTribeAllowance() = {s.Allowances}   NumAcceptedDailyQuests = {s.AcceptedCount}");
        ImGui.TextUnformatted($"Current class XP: slot {s.CurrentExpIndex}, Lv {s.CurrentLevel}, {s.CurrentExp:N0} / {d.ExpToNext(s.CurrentLevel):N0}"
            + $"   turn-ins found by the 'vanished' fallback: {s.VanishedCompletions}");
        var cur = s.CurrentClassJob;
        var curLvl = d.ExpArrayIndex.TryGetValue(cur, out var ix) && s.ClassLevels.TryGetValue(ix, out var lv) ? lv.ToString() : "?";
        ImGui.TextUnformatted($"Current class: {d.ClassAbbrev.GetValueOrDefault(cur, cur.ToString())} (row {cur}, Lv {curLvl})");

        if (ImGui.BeginTable("raw", 7, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders))
        {
            foreach (var h in new[] { "Id", "Society", "Rank", "Rep / needed", "Raw rank", "Raw value", "Today" })
                ImGui.TableSetupColumn(h);
            ImGui.TableHeadersRow();
            foreach (var soc in d.Societies)
            {
                var st = s[soc.Id];
                if (st == null) continue;
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(soc.Id.ToString());
                ImGui.TableNextColumn(); ImGui.TextUnformatted(soc.Name);
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{st.Rank} {d.RankName(st.Rank)}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{st.Reputation} / {st.Needed}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{st.RawRank} (0x{st.RawRank:X2})");
                ImGui.TableNextColumn(); ImGui.TextUnformatted(st.RawValue.ToString());
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{st.Done} done, {st.Accepted} taken");
            }
            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.TextUnformatted($"QuestManager.DailyQuests ({s.Dailies.Count} entries):");
        foreach (var e in s.Dailies)
        {
            var name = d.QuestNames.GetValueOrDefault(e.QuestId, "?");
            var soc = e.Society != 0 && d.ById.TryGetValue(e.Society, out var so) ? so.Name : "not a society quest";
            ImGui.TextUnformatted($"  {e.QuestId}  {name}  [{soc}]  flags 0x{e.Flags:X2}  completed {e.Completed}");
        }

        ImGui.Spacing();
        ImGui.TextUnformatted($"Class levels (cap {s.LevelCap}):");
        ImGui.TextWrapped(string.Join("  ", d.CombatClasses.Concat(d.Crafters).Concat(d.Gatherers)
            .Select(c => $"{c.Abbreviation} {s.ClassLevels.GetValueOrDefault(c.ExpArrayIndex)}")));
    }

    private void DrawSettings()
    {
        var c = plugin.Config;
        var changed = false;
        ImGui.TextUnformatted("Plan for:");
        if (ImGui.RadioButton("Leveling: XP societies (Pixies, Arkasodara, Pelupelu) for combat classes first", c.Mode == PlanMode.Leveling))
            plugin.SetMode(PlanMode.Leveling);
        if (ImGui.RadioButton("Reputation: every society to max rank, all done on the earliest day", c.Mode == PlanMode.Reputation))
            plugin.SetMode(PlanMode.Reputation);
        ImGui.TextColored(Widget.Grey, "Also: the mode button on the widget, or /asq xp, /asq rep, /asq mode (switch).");
        changed |= ImGui.Checkbox("Both modes: the latest expansion's societies first", ref c.LatestFirst);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Every society from the newest expansion (Dawntrail: Pelupelu, Mamool Ja, Yok Huy) below max rank goes first, "
                + "XP or not. The allowances left follow the mode's usual order: in Leveling, the next XP society (e.g. Arkasodara).");
        ImGui.Separator();
        if (ImGui.Checkbox("Show the widget", ref c.ShowWidget))
        {
            plugin.Widget.Restore();
            changed = true;
        }
        if (c.ShowWidget && plugin.Widget.Dismissed)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Show it again (closed with ×)"))
                plugin.Widget.Restore();
        }
        changed |= ImGui.Checkbox("Lock widget position and size", ref c.WidgetLocked);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Unlocked, drag the widget's edges or corners to resize it.");
        var opacity = c.WidgetOpacity;
        if (ImGui.SliderFloat("Widget background", ref opacity, 0f, 1f))
        {
            c.WidgetOpacity = opacity;
            changed = true;
        }
        changed |= ImGui.Checkbox("Hide once today's allowances are spent", ref c.HideWhenSpent);
        changed |= ImGui.Checkbox("Hide in duties", ref c.HideInDuty);
        changed |= ImGui.Checkbox("Hide in combat", ref c.HideInCombat);
        changed |= ImGui.Checkbox("Hide in cutscenes", ref c.HideInCutscene);
        ImGui.Separator();
        changed |= ImGui.Checkbox("List societies not unlocked yet", ref c.ShowLocked);
        changed |= ImGui.Checkbox("List crafting/gathering societies already at max rank", ref c.ShowFinished);
        changed |= ImGui.Checkbox("Server info bar entry", ref c.ShowServerInfoBar);
        changed |= ImGui.Checkbox("Click a planned society to switch gearset and teleport to the nearest aetheryte", ref c.ClickToTravel);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Off by default. Teleporting costs gil as usual. Does nothing in combat, in duties or while you're occupied.\n"
                + "Also flags the quest-giver. Off: a click only flags the map. Right-click always flags only.");
        changed |= ImGui.Checkbox("Widget: also list every society", ref c.WidgetShowAll);
        changed |= ImGui.Checkbox("Leveling: spend leftover allowances on combat societies that give no XP", ref c.FillWithCombat);
        if (changed)
            c.Save();
    }
}
