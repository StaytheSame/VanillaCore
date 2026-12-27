using System;
using System.Collections.Generic;
using System.Linq;
using SDG.Unturned;
using UnityEngine;
using static VanillaCore.ServerLoop;

namespace VanillaCore;

public sealed class Demolition : Feature
{
    public sealed class Settings
    {
        public int MaxRadiusMeters = 100;
        public int RayMeters = 50;
        public int MaxObjects = 500;
        public int ConfirmSeconds = 15;
    }
    Settings cfg;
    sealed class Preview
    {
        public List<Building> Items;
        public Vector3 Center;
        public float Expires;
        public int Radius;
    }
    readonly Dictionary<SteamPlayer, Preview> previews = new();
    public override void Start()
    {
        cfg = Store.Read<Settings>("Demolition");
        if (cfg.MaxRadiusMeters is <1 or >1000 || cfg.RayMeters is <1 or >500 ||
            cfg.MaxObjects is <1 or >5000 || cfg.ConfirmSeconds is <1 or >120)
            throw new ArgumentException("Demolition.json");
        Register("wreck", Wreck);
        Register("wb", Aim);
    }
    public override void Tick(float now)
    {
        if (previews.Count == 0) return;
        foreach (var key in previews.Where(p => p.Value.Expires < now).Select(p => p.Key).ToList())
            previews.Remove(key);
    }
    void Wreck(SteamPlayer user, string arg)
    {
        if (arg.Equals("confirm", StringComparison.OrdinalIgnoreCase))
        {
            if (!previews.TryGetValue(user, out var job) || job.Expires < Time.realtimeSinceStartup)
            { Tell(user, "No pending demolition. Run /wreck again."); return; }
            previews.Remove(user);
            int count = job.Items.Count(b => b.Model && (b.Model.position - job.Center).sqrMagnitude <=
                job.Radius * job.Radius && b.Destroy());
            Audit($"{user.playerID.steamID} /wreck {job.Center} r={job.Radius} removed={count}");
            Tell(user, $"Removed {count} building objects.");
            return;
        }
        previews.Remove(user);
        if (!int.TryParse(arg, out int r) || r < 1 || r > cfg.MaxRadiusMeters)
        { Tell(user, $"/wreck <1-{cfg.MaxRadiusMeters} meters>"); return; }
        Vector3 center = user.player.transform.position;
        var items = Building.RegionsNear(center, r).SelectMany(Building.InRegion)
            .Where(b => b.Owned && (b.Model.position - center).sqrMagnitude <= r * r)
            .Take(cfg.MaxObjects + 1).ToList();
        if (items.Count == 0) { Tell(user, "No buildings in range."); return; }
        if (items.Count > cfg.MaxObjects) { Tell(user, "Too many objects. Use a smaller radius."); return; }
        previews[user] = new Preview { Center = center, Radius = r, Items = items,
            Expires = Time.realtimeSinceStartup + cfg.ConfirmSeconds };
        Tell(user, $"Remove {items.Count} objects within {r} m? Type /wreck confirm within {cfg.ConfirmSeconds} seconds.");
    }
    void Aim(SteamPlayer user, string arg)
    {
        if (arg != "") { Tell(user, "/wb"); return; }
        var aim = user.player.look.aim;
        int mask = RayMasks.DAMAGE_SERVER | RayMasks.STRUCTURE | RayMasks.BARRICADE |
            RayMasks.GROUND | RayMasks.GROUND2 | RayMasks.LARGE | RayMasks.MEDIUM | RayMasks.VEHICLE;
        if (Physics.Raycast(aim.position, aim.forward, out var hit, cfg.RayMeters, mask, QueryTriggerInteraction.Ignore))
        {
            for (var t = hit.collider.transform; t; t = t.parent)
            {
                var s = StructureManager.FindStructureByRootTransform(t);
                var b = BarricadeManager.FindBarricadeByRootTransform(t);
                if (s == null && b == null) continue;
                if (!(s != null ? new Building(s) : new Building(b)).Destroy()) break;
                Audit($"{user.playerID.steamID} /wb {hit.point}");
                Tell(user, "Object removed.");
                return;
            }
        }
        Tell(user, $"Aim at a building within {cfg.RayMeters} m.");
    }
}
