using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SocietyMammet;

/// <summary>A point on a zone map (map coordinates), e.g. a quest-giver.</summary>
public readonly record struct MapSpot(uint Territory, uint Map, float X, float Y)
{
    public bool Valid => Map != 0;
}

/// <summary>An aetheryte you can teleport to, with its spot on its zone map.</summary>
public sealed record AetheryteSpot(uint Id, string Name, uint Territory, float X, float Y);

/// <summary>Main aetherytes by zone, placed by their map markers (texture pixels → map coordinates).</summary>
public sealed class Aetherytes
{
    private readonly Dictionary<uint, List<AetheryteSpot>> byTerritory = new();

    public Aetherytes(ExcelSheet<Aetheryte> aetherytes, SubrowExcelSheet<MapMarker> markers)
    {
        foreach (var a in aetherytes)
        {
            if (!a.IsAetheryte || a.Territory.RowId == 0 || a.Map.ValueNullable is not { } map || map.SizeFactor == 0)
                continue;
            if (!markers.TryGetRow(map.MapMarkerRange, out var subrows))
                continue;
            foreach (var m in subrows)
                if (m.DataType == 3 && m.DataKey.RowId == a.RowId)
                {
                    var scale = map.SizeFactor / 100f;
                    var spot = new AetheryteSpot(a.RowId, a.PlaceName.ValueNullable?.Name.ExtractText() ?? "",
                        a.Territory.RowId, 41f / scale * m.X / 2048f + 1f, 41f / scale * m.Y / 2048f + 1f);
                    if (!byTerritory.TryGetValue(spot.Territory, out var list))
                        byTerritory[spot.Territory] = list = new();
                    list.Add(spot);
                    break;
                }
        }
    }

    /// <summary>The aetheryte in the quest-giver's zone closest to them, or null when the zone has none.</summary>
    public AetheryteSpot? Nearest(Society s) => Nearest(s.Spot);

    public AetheryteSpot? Nearest(MapSpot s) =>
        s.Valid && byTerritory.TryGetValue(s.Territory, out var list)
            ? list.MinBy(a => Dist(a.X, a.Y, s.X, s.Y))
            : null;

    public static float Dist(float x1, float y1, float x2, float y2) => MathF.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));
}
