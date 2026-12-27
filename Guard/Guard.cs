using System;
using System.Collections.Generic;
using System.Linq;
using SDG.Unturned;
using Steamworks;
using UnityEngine;
using static VanillaCore.ServerLoop;

namespace VanillaCore;

public sealed class Guard : Feature
{
    public sealed class Settings
    {
        public bool AutoBan = true;
        public uint BanMinutes = 60;
        public bool IncludeIpAndHwids = false;
        public int WindowSeconds = 600;
        public int CooldownSeconds = 5;
        public int MaxPingMs = 180;
        public int SilentAimWarnings = 8;
        public float SilentAimExtraDegrees = 12;
        public int NoRecoilWarnings = 12;
        public int NoRecoilShots = 14;
        public int VehicleFlyWarnings = 5;
        public int AirSeconds = 6;
        public int ClearanceMeters = 8;
        public ushort[] IgnoreVehicles = Array.Empty<ushort>();
        public ushort[] IgnoreGuns = Array.Empty<ushort>();
    }
    sealed class State
    {
        internal readonly Evidence Silent = new(), Recoil = new(), Fly = new();
        internal readonly Burst Burst = new();
        internal readonly Flight Flight = new();
        internal Vector3 LastAim;
        internal UseableGun LastGun;
        internal InteractableVehicle LastVehicle;
        internal float LastSeen;
        internal string Pending;
    }
    readonly Dictionary<CSteamID,State> records = new();
    Settings cfg;
    float nextScan, nextPrune;
    public override void Start()
    {
        cfg = Store.Read<Settings>("Guard");
        if (cfg.WindowSeconds is <30 or >86400 || cfg.CooldownSeconds < 1 ||
            cfg.CooldownSeconds >= cfg.WindowSeconds || cfg.MaxPingMs is <10 or >1000 ||
            cfg.BanMinutes is <1 or >525600 || cfg.SilentAimWarnings is <2 or >1000 ||
            cfg.NoRecoilWarnings is <2 or >1000 || cfg.VehicleFlyWarnings is <2 or >1000 ||
            cfg.NoRecoilShots is <5 or >100 || cfg.AirSeconds is <3 or >300 ||
            cfg.ClearanceMeters is <3 or >100 || !(cfg.SilentAimExtraDegrees >= 2 && cfg.SilentAimExtraDegrees <= 90)
            || cfg.IgnoreVehicles == null || cfg.IgnoreGuns == null)
            throw new ArgumentException("Guard.json");
        UseableGun.onBulletHit += Hit;
        UseableGun.onBulletSpawned += Fired;
        Audit("Guard AutoBan=" + cfg.AutoBan);
    }
    public override void Stop()
    {
        UseableGun.onBulletHit -= Hit;
        UseableGun.onBulletSpawned -= Fired;
        records.Clear();
    }
    State Get(SteamPlayer user, float now)
    {
        var id = user.playerID.steamID;
        if (!records.TryGetValue(id, out var state)) records[id] = state = new State();
        state.LastSeen = now;
        return state;
    }
    bool Eligible(SteamPlayer u) => u != null && !u.isAdmin && u.player && !u.player.life.isDead
        && u.ping * 1000 <= cfg.MaxPingMs;
    bool Shooter(UseableGun gun, BulletInfo bullet, out SteamPlayer user)
    {
        user = gun.player.channel.owner;
        return bullet.pellet == 0 && (bullet.magazineAsset == null || bullet.magazineAsset.pellets == 1)
            && Eligible(user) && !gun.player.movement.getVehicle() && gun.equippedGunAsset != null
            && !cfg.IgnoreGuns.Contains(gun.equippedGunAsset.id);
    }
    void Hit(UseableGun gun, BulletInfo bullet, InputInfo input, ref bool allowed)
    {
        try
        {
            if (!allowed || input == null || !input.player || input.player == gun.player ||
                !Shooter(gun,bullet,out var user)) return;
            Vector3 line = input.point - bullet.origin;
            var forward = bullet.ApproximatePlayerAimDirection;
            if (forward.sqrMagnitude < .9f) return;
            float angle = Vector3.Angle(line, forward);
            // Allow the full base spread even when aiming down sights.
            float spread = gun.equippedGunAsset.baseSpreadAngleRadians * Mathf.Rad2Deg;
            if (!Aim.Suspicious(line.magnitude, angle, cfg.SilentAimExtraDegrees, spread)) return;
            float now = Time.realtimeSinceStartup;
            var state = Get(user,now);
            Warn(user,state,state.Silent,now,"SilentAim",cfg.SilentAimWarnings,
                $"gun={gun.equippedGunAsset.id} angle={angle:F1} dist={line.magnitude:F0}m");
        }
        catch (Exception ex) { Fail(ex); }
    }
    void Fired(UseableGun gun, BulletInfo bullet)
    {
        try
        {
            if (!Shooter(gun,bullet,out var user)) return;
            var asset = gun.equippedGunAsset;
            if (!asset.hasAuto || asset.recoilMin_y < 2f) return;
            float now = Time.realtimeSinceStartup;
            var state = Get(user, now);
            Vector3 aim = bullet.ApproximatePlayerAimDirection;
            if (user.player.stance.stance != EPlayerStance.STAND || !gun.isAiming ||
                aim.sqrMagnitude < .9f || Mathf.Abs(aim.y) > .85f)
            { state.Burst.Reset(); return; }
            bool same = state.LastGun == gun && (aim - state.LastAim).sqrMagnitude <= 0.0000001f;
            state.LastGun = gun;
            state.LastAim = aim;
            if (state.Burst.Shot(now,same,cfg.NoRecoilShots))
                Warn(user,state,state.Recoil,now,"NoRecoil",cfg.NoRecoilWarnings,
                    $"gun={asset.id} shots={cfg.NoRecoilShots}");
        }
        catch (Exception ex) { Fail(ex); }
    }

    bool Supported(Vector3 p)
    {
        int mask = RayMasks.BLOCK_VEHICLE | RayMasks.GROUND | RayMasks.GROUND2 | RayMasks.STRUCTURE
            | RayMasks.BARRICADE | RayMasks.WATER | RayMasks.SMALL | RayMasks.MEDIUM | RayMasks.LARGE;
        return Physics.Raycast(p + Vector3.up, Vector3.down, cfg.ClearanceMeters+1, mask, QueryTriggerInteraction.Ignore);
    }
    void ScanVehicle(SteamPlayer user, State state, float now)
    {
        var car = user.player.movement.getVehicle();
        if (state.LastVehicle != car) { state.Flight.Reset(); state.LastVehicle = car; }
        if (!car || car.asset.engine != EEngine.CAR || car.GetDriverClient() != user || car.isDead ||
            car.isExploded || car.isUnderwater || car.isHooked || cfg.IgnoreVehicles.Contains(car.asset.id))
        { state.Flight.Reset(); return; }
        var t = car.transform;
        var pos = t.position;
        if (Supported(pos) || Supported(pos + t.forward*2) || Supported(pos - t.forward*2) ||
            Supported(pos + t.right) || Supported(pos - t.right))
        { state.Flight.Reset(); return; }
        if (state.Flight.Sample(now,pos.y,cfg.AirSeconds))
            Warn(user,state,state.Fly,now,"VehicleFly",cfg.VehicleFlyWarnings,
                $"car={car.asset.id} air={cfg.AirSeconds}s y={pos.y:F0}");
    }
    void Warn(SteamPlayer user, State state, Evidence evidence, float now, string flag, int threshold, string detail)
    {
        int n = evidence.Record(now,cfg.WindowSeconds,cfg.CooldownSeconds);
        if (n == 0 || state.Pending != null) return;
        if (cfg.AutoBan && n >= threshold) state.Pending = flag;
        Notify($"[Guard] {user.playerID.steamID} {flag} {n}/{threshold} {detail} ping={user.ping*1000:F0}");
    }
    static void Notify(string msg)
    {
        Audit(msg);
        foreach (var admin in Provider.clients) if (admin.isAdmin) Tell(admin,msg);
    }
    void CheckUser(SteamPlayer user, float now)
    {
        if (user == null || !user.player) return;
        var state = Get(user,now);
        if (!Eligible(user)) { state.Flight.Reset(); state.Burst.Reset(); return; }
        ScanVehicle(user,state,now);
        if (state.Pending == null) return;
        string flag = state.Pending;
        state.Pending = null;
        records.Remove(user.playerID.steamID);
        var result = Discipline.Ban(user,CSteamID.Nil,cfg.BanMinutes,"Guard: "+flag,
            cfg.IncludeIpAndHwids,cfg.IncludeIpAndHwids);
        Notify($"[Guard] {flag} | {result}");
    }
    public override void Tick(float now)
    {
        if (now < nextScan) return;
        nextScan = now + .4f;
        // A ban can disconnect the driver/shooter. Never do this in the gun callback or while iterating clients.
        foreach (var user in Provider.clients.ToArray())
            CheckUser(user,now);
        if (now < nextPrune) return;
        nextPrune = now + 30;
        foreach (var id in records.Where(p => now - p.Value.LastSeen >= cfg.WindowSeconds).Select(p => p.Key).ToList())
            records.Remove(id);
    }
}
