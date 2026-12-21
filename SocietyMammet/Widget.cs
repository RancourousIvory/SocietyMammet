using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Windowing;
using RancourousIvory.Theme;

namespace SocietyMammet;

/// <summary>
/// Small borderless widget: allowances left, time to the daily reset, and each society's rank and quests today.
/// × hides it until the next reset; '/asq widget' or the button in /asq brings it back sooner.
/// Resizable from its edges and corners (unless locked); a size too small for the plan scrolls.
/// </summary>
public sealed class Widget : ThemedWindow
{
    public static readonly Vector4 Green = MammetTheme.Good;
    public static readonly Vector4 Amber = MammetTheme.Warn;
    public static readonly Vector4 Red = MammetTheme.Bad;
    public static readonly Vector4 Grey = MammetTheme.Muted;
    public static readonly Vector4 White = MammetTheme.Text;

    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoDocking;

    private readonly Plugin plugin;
    private readonly MainWindow mainWindow;

    /// <summary>Hidden with × until this time (the next reset).</summary>
    public DateTime? DismissedUntilUtc { get; set; }

    /// <summary>Hidden with × right now (shown again at the reset, or by <see cref="Restore"/>).</summary>
    public bool Dismissed => DismissedUntilUtc is { } until && DateTime.UtcNow < until;

    /// <summary>Undoes ×.</summary>
    public void Restore() => DismissedUntilUtc = null;

    public Widget(Plugin plugin, MainWindow mainWindow) : base("Allied societies###SocietyMammetWidget", BaseFlags)
    {
        this.plugin = plugin;
        this.mainWindow = mainWindow;
        IsOpen = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        Position = new Vector2(80, 620);
        PositionCondition = ImGuiCond.FirstUseEver;
        // No size until first use: ImGui fits the first frame to the contents, then it's yours to resize.
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(220, 60), MaximumSize = new Vector2(1600, 1400) };
    }

    public override bool DrawConditions()
    {
        var c = plugin.Config;
        var s = plugin.State;
        if (!c.ShowWidget || !Plugin.ClientState.IsLoggedIn || !s.Valid)
            return false;
        if (Dismissed)
            return false;
        if (c.HideWhenSpent && s.AllSpent)
            return false;

        var cond = Plugin.Condition;
        if (c.HideInDuty && (cond[ConditionFlag.BoundByDuty] || cond[ConditionFlag.BoundByDuty56] || cond[ConditionFlag.BoundByDuty95]))
            return false;
        if (c.HideInCombat && cond[ConditionFlag.InCombat])
            return false;
        if (c.HideInCutscene && (cond[ConditionFlag.OccupiedInCutSceneEvent] || cond[ConditionFlag.WatchingCutscene] || cond[ConditionFlag.WatchingCutscene78]))
            return false;
        return true;
    }

    public override void PreDraw()
    {
        base.PreDraw();
        Flags = BaseFlags;
        if (plugin.Config.WidgetLocked)
            Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        BgAlpha = plugin.Config.WidgetOpacity;
    }

    public override void Draw()
    {
        var s = plugin.State;
        var now = DateTime.UtcNow;

        ImGui.TextColored(s.Allowances > 0 ? Green : Grey, $"Allied societies  {s.Allowances}/{SocietyData.AllowancesPerDay} left");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Click: open Society Mammet");
            if (Clicks.Clicked(ImGuiMouseButton.Left))
                mainWindow.IsOpen = true;
        }
        ImGui.SameLine();
        ImGui.TextColored(Grey, $"· reset in {Fmt.Until(now, s.NextResetUtc)}");
        ImGui.SameLine();
        var mode = plugin.Config.Mode;
        if (ImGui.SmallButton(mode == PlanMode.Leveling ? "XP" : "Rep"))
            plugin.SetMode(mode == PlanMode.Leveling ? PlanMode.Reputation : PlanMode.Leveling);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Planning for {Plugin.ModeName(mode)}. Click to switch to {Plugin.ModeName(mode == PlanMode.Leveling ? PlanMode.Reputation : PlanMode.Leveling)}.");
        ImGui.SameLine();
        if (ImGui.SmallButton("×"))
            DismissedUntilUtc = s.NextResetUtc;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hide until the daily reset. Bring it back sooner with '/asq widget' or the button in /asq.");

        ImGui.Separator();
        PlanView.Draw(plugin, detailed: false);
        if (plugin.Config.WidgetShowAll)
        {
            ImGui.Separator();
            SocietyView.Draw(plugin, detailed: false);
        }
    }
}

public static class Fmt
{
    /// <summary>"Bloodsworn in 12 days", or "Bloodsworn today" when today's remaining quests get there.</summary>
    public static string ToMax(SocietyData data, Society s, int? days, int doneToday)
    {
        if (days is not { } d)
            return "";
        var rank = data.RankName(s.MaxRank);
        return d <= 1 && doneToday < SocietyData.QuestsPerSocietyPerDay ? $"{rank} today" : $"{rank} in {d} day{(d == 1 ? "" : "s")}";
    }

    /// <summary>"Lv 80 in 3 days", or "Lv 80 today" when today's remaining quests get there.</summary>
    public static string OutOfBand(int exitLevel, int days, int doneToday) =>
        days <= 1 && doneToday < SocietyData.QuestsPerSocietyPerDay ? $"Lv {exitLevel} today" : $"Lv {exitLevel} in {days} day{(days == 1 ? "" : "s")}";

    /// <summary>"4:12" under a day, "2d 3h" beyond.</summary>
    public static string Until(DateTime nowUtc, DateTime thenUtc)
    {
        var t = thenUtc - nowUtc;
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 24 ? $"{(int)t.TotalDays}d {t.Hours}h" : $"{(int)t.TotalHours}:{t.Minutes:00}";
    }
}
