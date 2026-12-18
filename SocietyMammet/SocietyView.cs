using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;

namespace SocietyMammet;

/// <summary>The society list, shared by the widget and the checklist window.</summary>
public static class SocietyView
{
    /// <summary>Societies to show, newest expansion first, with today's state.</summary>
    public static List<(Society Society, SocietyState State)> Rows(Plugin plugin)
    {
        var c = plugin.Config;
        return plugin.Data.Societies
            .Select(s => (s, plugin.State[s.Id] ?? new SocietyState()))
            .Where(r => c.ShowLocked || r.Item2.Unlocked)
            .Where(r => c.ShowFinished || !(r.s.StopsAtMax && r.Item2.Rank >= r.s.MaxRank))
            .OrderByDescending(r => r.s.Expansion).ThenBy(r => r.s.Id)
            .ToList();
    }

    public static void Draw(Plugin plugin, bool detailed)
    {
        var rows = Rows(plugin);
        if (rows.Count == 0)
        {
            ImGui.TextColored(Widget.Grey, "No unlocked societies to show.");
            return;
        }

        var cols = detailed ? 7 : 4;
        if (!ImGui.BeginTable(detailed ? "societies" : "societiesw", cols, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoHostExtendX))
            return;

        var lastExpansion = -1;
        foreach (var (s, st) in rows)
        {
            if (s.Expansion != lastExpansion)
            {
                lastExpansion = s.Expansion;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(Widget.Grey, s.ExpansionName);
            }

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var maxed = st.Rank >= s.MaxRank;
            var finished = s.StopsAtMax && maxed;
            ImGui.TextColored(!st.Unlocked || finished ? Widget.Grey : st.Today >= SocietyData.QuestsPerSocietyPerDay ? Widget.Green : Widget.White, s.Name);
            if (ImGui.IsItemHovered())
            {
                var where = s.HasLocation ? $"{s.Issuer}, {s.Place} ({s.X:0.0}, {s.Y:0.0})\nClick: flag on the map" : "";
                var band = s.LevelMax > 0 ? $"Lv {s.QuestLevel}–{s.LevelMax} (XP scales)"
                    : s.PoolLevels.Values.Distinct().Count() > 1 ? $"Lv {s.QuestLevelAt(st.Rank)} at your rank (" + string.Join(" / ", s.PoolLevels.OrderBy(p => p.Key).Select(p => $"{plugin.Data.RankName(p.Key)} {p.Value}")) + ")"
                    : $"Lv {s.QuestLevel}";
                ImGui.SetTooltip($"{s.Name}: {s.KindName} quests, {band}, max rank {plugin.Data.RankName(s.MaxRank)}\n{where}");
                if (s.HasLocation && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    plugin.FlagSociety(s);
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Boxes(st));

            ImGui.TableNextColumn();
            ImGui.TextColored(maxed ? Widget.Green : Widget.Grey, plugin.Data.RankName(st.Rank));

            ImGui.TableNextColumn();
            if (!st.Unlocked)
            {
                ImGui.TextColored(Widget.Grey, "locked");
                if (st.Unlock is { } u && ImGui.IsItemHovered())
                    ImGui.SetTooltip(Planner.UnlockNote(u) + (u.Quest.HasLocation ? $"\n{u.Quest.Issuer}, {u.Quest.Place} ({u.Quest.X:0.0}, {u.Quest.Y:0.0})" : ""));
            }
            else if (maxed)
                ImGui.TextColored(Widget.Grey, finished ? "finished" : "max");
            else if (st.Needed > 0)
            {
                var full = st.Reputation >= st.Needed;
                ImGui.TextColored(full ? Widget.Amber : Widget.Grey, $"{st.Reputation}/{st.Needed}");
                if (full && ImGui.IsItemHovered())
                    ImGui.SetTooltip("Reputation bar is full: the next rank probably needs a rank-up quest.");
            }

            if (detailed)
            {
                ImGui.TableNextColumn();
                ImGui.TextColored(Widget.Grey, s.KindName);
                ImGui.TableNextColumn();
                ImGui.TextColored(Widget.Grey, s.LevelMax > 0 ? $"Lv {s.QuestLevel}–{s.LevelMax}" : $"Lv {s.QuestLevelAt(st.Rank)}");
                ImGui.TableNextColumn();
                if (s.StopsAtMax)
                    ImGui.TextColored(Widget.Grey, Fmt.ToMax(plugin.Data, s, plugin.Data.DaysToMax(s, st.Rank, st.Reputation, st.Needed, st.Done, st.RankUpsToday), st.Done));
            }
        }
        ImGui.EndTable();
    }

    /// <summary>"2/3" turned in today, "1/3 +1" with one more accepted (glyph-free: the game font lacks box symbols).</summary>
    public static string Boxes(SocietyState st) =>
        $"{st.Done}/{SocietyData.QuestsPerSocietyPerDay}" + (st.Accepted > 0 ? $" +{st.Accepted}" : "");
}
