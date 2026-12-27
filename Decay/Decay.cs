using System;
using System.Collections.Generic;
using System.Linq;
using SDG.Unturned;
using UnityEngine;
using static VanillaCore.ServerLoop;

namespace VanillaCore;

public sealed class Decay : Feature
{
    public sealed class Settings
    {
        public int IntervalSeconds = 600;
        public ushort DamagePerTick = 5;
        public int BedRadiusMeters = 20;
        public int MaxZoneRadiusMeters = 1000;
        public int BatchSize = 100;
    }
    public sealed class Zone
    {
        public string Map, Name;
        public float X,Y,Z;
        public int Radius;
        internal Vector3 Center => new Vector3(X,Y,Z);
        internal bool Covers(Vector3 p) => (Center - p).sqrMagnitude <= Radius * Radius;
    }

    Settings cfg;
    List<Zone> zones;
    string map;
    float next;
    readonly Queue<RegionCoordinate> regions = new();
    readonly Queue<Building> batch = new();
    readonly List<Vector3> beds = new();
    RegionCoordinate current;
    public override void Start()
    {
        cfg = Store.Read<Settings>("Decay");
        map = Level.info.name;
        zones = Store.Read<List<Zone>>("Zones");
        if (cfg.IntervalSeconds is <1 or >604800 || cfg.DamagePerTick == 0 ||
            cfg.BedRadiusMeters < 1 || cfg.BedRadiusMeters > Regions.REGION_SIZE ||
            cfg.MaxZoneRadiusMeters is <1 or >4096 || cfg.BatchSize is <1 or >1000 ||
            zones.Any(z => z == null || string.IsNullOrWhiteSpace(z.Name) || string.IsNullOrEmpty(z.Map)
               || z.Radius < 1 || z.Radius > cfg.MaxZoneRadiusMeters || !float.IsFinite(z.Center.sqrMagnitude)))
            throw new ArgumentException("Decay.json / Zones.json");
        Register("decay", Command);
        next = Time.realtimeSinceStartup + cfg.IntervalSeconds;
    }
    void Command(SteamPlayer user, string arg)
    {
        if (arg.Equals("list", StringComparison.OrdinalIgnoreCase))
        {
            var local = zones.Where(z => z.Map == map).ToList();
            if (local.Count == 0) Tell(user, "No decay zones on this map.");
            foreach (var z in local) Tell(user, $"{z.Name} | {z.Radius} m | {z.Center}");
            return;
        }
        var p = arg.Split(new[]{' '}, 2, StringSplitOptions.RemoveEmptyEntries);
        bool remove = p.Length > 0 && p[0].Equals("remove", StringComparison.OrdinalIgnoreCase);
        int radius = 0;
        if (p.Length != 2 || p[1].Trim().Length is <1 or >32 ||
            (!remove && (!int.TryParse(p[0], out radius) || radius < 1 || radius > cfg.MaxZoneRadiusMeters)))
        { Tell(user, $"/decay <1-{cfg.MaxZoneRadiusMeters}> <name> | /decay list | /decay remove <name>"); return; }
        string name = p[1].Trim();
        var copy = zones.ToList();
        var match = copy.FirstOrDefault(z => z.Map == map && string.Equals(z.Name,name,StringComparison.OrdinalIgnoreCase));
        if (remove)
        {
            if (match == null) { Tell(user, "Decay zone not found."); return; }
            copy.Remove(match);
        }
        else
        {
            if (match != null) { Tell(user, "Name already in use. Remove the existing zone first."); return; }
            var center = user.player.transform.position;
            copy.Add(new Zone { Name=name, Map=map, Radius=radius, X=center.x, Y=center.y, Z=center.z });
        }
        Store.Save("Zones", copy);
        zones = copy;
        Audit($"{user.playerID.steamID} /decay {arg} on {map}");
        Tell(user, remove ? $"Removed decay zone '{name}'." : $"Created decay zone '{name}' with a radius of {radius} m.");
    }

    // Refresh the surrounding regions for each batch, including beds outside the zone.
    void ReadBeds()
    {
        beds.Clear();
        var all = BarricadeManager.BarricadeRegions;
        for (int x = Math.Max(0,current.x-1); x <= Math.Min(current.x+1,all.GetLength(0)-1); ++x)
        for (int y = Math.Max(0,current.y-1); y <= Math.Min(current.y+1,all.GetLength(1)-1); ++y)
        {
            var region = all[x,y];
            if (region == null) continue;
            foreach (var b in region.drops)
                if (b.model && b.interactable is InteractableBed) beds.Add(b.model.position);
        }
    }
    public override void Tick(float now)
    {
        if (regions.Count == 0 && batch.Count == 0)
        {
            if (now < next) return;
            next = now + cfg.IntervalSeconds;
            var seen = new HashSet<int>();
            foreach (var z in zones.Where(z => z.Map == map))
                foreach (var r in Building.RegionsNear(z.Center,z.Radius))
                    if (seen.Add(r.x * 256 + r.y)) regions.Enqueue(r);
        }
        for (int i = 0; i < 10 && batch.Count == 0 && regions.Count > 0; ++i)
        {
            current = regions.Dequeue();
            foreach (var b in Building.InRegion(current))
                if (b.Owned && Inside(b.Model.position)) batch.Enqueue(b);
        }
        if (batch.Count == 0) return;
        ReadBeds();
        for (int i = 0; i < cfg.BatchSize && batch.Count > 0; ++i)
        {
            var b = batch.Dequeue();
            if (!b.Exists || !b.Owned) continue;
            var pos = b.Model.position;
            if (Inside(pos) && !Protected(pos)) b.Damage(cfg.DamagePerTick);
        }
    }
    bool Inside(Vector3 pos)
    {
        foreach (var z in zones) if (z.Map == map && z.Covers(pos)) return true;
        return false;
    }
    bool Protected(Vector3 pos)
    {
        foreach (var bed in beds)
            if ((pos - bed).sqrMagnitude <= cfg.BedRadiusMeters * cfg.BedRadiusMeters) return true;
        return false;
    }
}
