using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace SocietyMammet;

/// <summary>One character's society ranks at the start of a game day (the day ending at <see cref="ResetUtc"/>).</summary>
[Serializable]
public class RankSnapshot
{
    public ulong ContentId;
    public DateTime ResetUtc;
    public Dictionary<uint, int> Ranks = new();
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // Widget (small borderless window, like the other Mammets).
    public bool ShowWidget = true;
    public bool WidgetLocked = false;
    public float WidgetOpacity { get; set; } = 0.6f;
    public bool HideInDuty = true;
    public bool HideInCombat = true;
    public bool HideInCutscene = true;

    /// <summary>Hide the widget once today's allowances are spent and nothing is left in the journal.</summary>
    public bool HideWhenSpent = true;

    /// <summary>List societies you haven't unlocked yet.</summary>
    public bool ShowLocked = false;

    /// <summary>List crafting/gathering societies that are already at max rank (they're finished).</summary>
    public bool ShowFinished = false;

    public bool ShowServerInfoBar = true;

    /// <summary>Clicking a society in the plan switches to its class's gearset and teleports to the nearest aetheryte (off, the default: flag only).</summary>
    public bool ClickToTravel = false;

    /// <summary>Leveling (XP societies first) or Reputation (every society to max rank, all done on the earliest day: most days left first).</summary>
    public PlanMode Mode = PlanMode.Leveling;

    /// <summary>After XP and crafting/gathering societies, spend leftover allowances on combat societies nobody levels from.</summary>
    public bool FillWithCombat = true;

    /// <summary>Both modes: the newest expansion's societies below max rank first (all three Dawntrail ones), then the usual plan.</summary>
    public bool LatestFirst = false;

    /// <summary>Widget: also list every society under today's plan.</summary>
    public bool WidgetShowAll = false;

    /// <summary>Recorded turn-ins (newest last), kept to the last 500. Per character isn't needed: XP per quest is the same for everyone.</summary>
    public List<XpSample> XpSamples { get; set; } = new();

    /// <summary>Each character's society ranks at the first read after a daily reset, to spot today's rank-ups.</summary>
    public List<RankSnapshot> RankSnapshots { get; set; } = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
