using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace SocietyMammet;

/// <summary>
/// Clicking a society in the plan: switch to the planned class's gearset, teleport to the aetheryte nearest the
/// quest-giver, and flag the quest-giver on the map.
/// </summary>
public sealed unsafe class Travel(Plugin plugin)
{
    private Aetherytes? aetherytes;

    public AetheryteSpot? Nearest(MapSpot s) =>
        (aetherytes ??= new Aetherytes(Plugin.DataManager.GetExcelSheet<Aetheryte>(), Plugin.DataManager.GetSubrowExcelSheet<MapMarker>())).Nearest(s);

    /// <summary>Where a row's click goes: the next unlock quest's giver for Unlock rows, else the daily quest-giver.</summary>
    public static MapSpot Target(PlanRow r) => r.Unlock is { } u ? u.Quest.Spot : r.Society.Spot;

    private static float Dist(float x1, float y1, float x2, float y2) => Aetherytes.Dist(x1, y1, x2, y2);

    /// <summary>Gearset number (0-based) for a class: an exact class/job match first, then any job sharing its level.</summary>
    public int? GearsetFor(CombatClass c)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return null;
        int? shared = null;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i))
                continue;
            var job = (uint)module->GetGearset(i)->ClassJob;
            if (job == c.ClassJobId)
                return i;
            if (shared == null && plugin.Data.ExpArrayIndex.TryGetValue(job, out var ix) && ix == c.ExpArrayIndex)
                shared = i;
        }
        return shared;
    }

    /// <summary>What a click on this row does, for the tooltip.</summary>
    public string Describe(PlanRow r)
    {
        var parts = new List<string>();
        if (r.Class != null && plugin.State.CurrentExpIndex != r.Class.ExpArrayIndex)
            parts.Add(GearsetFor(r.Class) is { } g ? $"switch to {r.Class.Abbreviation} (gearset {g + 1})" : $"no gearset for {r.Class.Abbreviation}");
        var spot = Target(r);
        if (Nearest(spot) is { } a)
            parts.Add(!ShouldTeleport(spot, a) ? "no teleport (you're nearer than the aetheryte)"
                : Plugin.AetheryteList.Any(e => e.AetheryteId == a.Id) ? $"teleport to {a.Name}" : $"not attuned to {a.Name}");
        else if (spot.Valid)
            parts.Add("no aetheryte in that zone");
        parts.Add("flag the quest-giver");
        return "Click: " + string.Join(", ", parts) + "\nRight-click: flag only";
    }

    /// <summary>Skip the teleport when you're already in the zone and nearer the quest-giver than the aetheryte is.</summary>
    private bool ShouldTeleport(MapSpot s, AetheryteSpot a)
    {
        if (Plugin.ClientState.TerritoryType != s.Territory || Plugin.ObjectTable.LocalPlayer is not { } me)
            return true;
        if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(s.Map) is not { } map)
            return true;
        var here = MapUtil.WorldToMap(new Vector2(me.Position.X, me.Position.Z), map);
        return Dist(here.X, here.Y, s.X, s.Y) > Dist(a.X, a.Y, s.X, s.Y);
    }

    /// <summary>Switch gearset, teleport, flag. A step that can't happen is skipped (logged, no chat message).</summary>
    public void Go(PlanRow r)
    {
        var s = Target(r);
        plugin.Flag(s);

        var switched = false;
        if (r.Class != null && plugin.State.CurrentExpIndex != r.Class.ExpArrayIndex && GearsetFor(r.Class) is { } g)
        {
            var module = RaptureGearsetModule.Instance();
            if (module != null)
            {
                module->EquipGearset(g);
                switched = true;
            }
        }

        if (Nearest(s) is not { } a || !ShouldTeleport(s, a))
            return;
        // Give the gearset change a moment before the teleport cast starts.
        if (switched)
            Plugin.Framework.RunOnTick(() => Teleport(a), TimeSpan.FromMilliseconds(400));
        else
            Teleport(a);
    }

    private static void Teleport(AetheryteSpot a)
    {
        var entry = Plugin.AetheryteList.FirstOrDefault(e => e.AetheryteId == a.Id);
        if (entry == null)
        {
            Plugin.Log.Information($"Society Mammet: not attuned to {a.Name}");
            return;
        }
        var telepo = Telepo.Instance();
        if (telepo == null || !telepo->Teleport(a.Id, entry.SubIndex))
            Plugin.Log.Information($"Society Mammet: couldn't teleport to {a.Name} right now");
    }
}
