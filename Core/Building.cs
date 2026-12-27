using System.Collections.Generic;
using SDG.Unturned;
using Steamworks;
using UnityEngine;

namespace VanillaCore;

public readonly struct Building
{
    readonly StructureDrop structure;
    readonly BarricadeDrop barricade;
    public Building(StructureDrop s) { structure = s; barricade = null; }
    public Building(BarricadeDrop b) { barricade = b; structure = null; }
    public Transform Model => structure != null ? structure.model : barricade.model;
    public bool Owned => structure != null ? structure.GetServersideData().owner != 0
        : !barricade.IsChildOfVehicle && barricade.GetServersideData().owner != 0;
    // Pooled models can still reference their old drop until reused.
    public bool Exists => Model && (structure != null ?
        NetIdRegistry.Get<StructureDrop>(structure.GetNetId()) == structure :
        NetIdRegistry.Get<BarricadeDrop>(barricade.GetNetId()) == barricade);
    public bool Destroy()
    {
        if (!Exists || !Owned) return false;
        if (structure != null)
        {
            if (!StructureManager.tryGetRegion(Model, out var x, out var y, out _)) return false;
            StructureManager.destroyStructure(structure, x, y, Vector3.zero);
        }
        else
        {
            if (!BarricadeManager.tryGetRegion(Model, out var x, out var y, out var plant, out _)
                || plant != ushort.MaxValue) return false;
            BarricadeManager.destroyBarricade(barricade, x, y, plant);
        }
        return true;
    }
    public void Damage(ushort hp)
    {
        if (structure != null)
            StructureManager.damage(Model, Vector3.zero, hp, 1, false, CSteamID.Nil, EDamageOrigin.Unknown);
        else BarricadeManager.damage(Model, hp, 1, false, CSteamID.Nil, EDamageOrigin.Unknown);
    }
    public static IEnumerable<Building> InRegion(RegionCoordinate region)
    {
        var s = StructureManager.regions[region.x, region.y];
        var b = BarricadeManager.BarricadeRegions[region.x, region.y];
        if (s != null) foreach (var drop in s.drops) if (drop.model) yield return new Building(drop);
        if (b != null) foreach (var drop in b.drops) if (drop.model) yield return new Building(drop);
    }
    public static IEnumerable<RegionCoordinate> RegionsNear(Vector3 center, float radius)
    {
        var result = new List<RegionCoordinate>();
        Regions.getRegionsInRadius(center, radius, result);
        return result;
    }
}
