using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SDG.Framework.Modules;
using SDG.Unturned;
using Steamworks;
using UnityEngine;

namespace VanillaCore;

public abstract class Feature : IModuleNexus
{
    internal static readonly List<Feature> All = new();
    public void initialize() => All.Add(this);
    readonly List<string> registered = new();
    public void shutdown()
    {
        if (!All.Remove(this)) return;
        foreach (var name in registered) ServerLoop.Commands.Remove(name);
        registered.Clear();
        Stop();
    }
    public abstract void Start();
    public virtual void Stop() {}
    public virtual void Tick(float now) {}
    protected void Register(string name, Action<SteamPlayer,string> handler)
    {
        ServerLoop.Commands.Add(name, handler);
        registered.Add(name);
    }
}

public sealed class Nexus : IModuleNexus
{
    GameObject root;
    public void initialize()
    {
        root = new GameObject("VanillaCore");
        UnityEngine.Object.DontDestroyOnLoad(root);
        root.AddComponent<ServerLoop>();
    }
    public void shutdown()
    {
        if (root) { root.GetComponent<ServerLoop>().Close(); UnityEngine.Object.Destroy(root); }
    }
}

public sealed class ServerLoop : MonoBehaviour
{
    internal static readonly Dictionary<string, Action<SteamPlayer,string>> Commands =
        new(StringComparer.OrdinalIgnoreCase);
    bool started;
    float next;
    void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (now < next || !Provider.isServer || !Level.isLoaded || Level.info == null) return;
        next = now + .1f;
        if (!started)
        {
            started = true;
            try
            {
                Store.Init();
                foreach (var feature in Feature.All.ToArray())
                {
                    try
                    {
                        feature.Start();
                        Audit("Loaded " + feature.GetType().Name);
                    }
                    catch (Exception ex)
                    {
                        feature.shutdown();
                        Fail(new InvalidOperationException("Disabled " + feature.GetType().Name, ex));
                    }
                }
                ChatManager.onCheckPermissions += OnCommand;
                CommandWindow.Log("[VanillaCore] Ready: " + string.Join(", ", Commands.Keys));
            }
            catch (Exception ex) { Close(); Fail(ex); return; }
        }
        foreach (var f in Feature.All)
            try { f.Tick(now); } catch (Exception ex) { Fail(ex); next = now + 2; }
    }

    internal void Close()
    {
        enabled = false;
        ChatManager.onCheckPermissions -= OnCommand;
        Commands.Clear();
        foreach (var feature in Feature.All.ToArray()) feature.shutdown();
    }

    static void OnCommand(SteamPlayer user, string text, ref bool execute, ref bool list)
    {
        if (string.IsNullOrEmpty(text) || text[0] != '/') return;
        string[] parts = text.Substring(1).Split(new[]{' ','\t'}, 2);
        if (!Commands.TryGetValue(parts[0], out var run)) return;
        bool permitted = execute && user != null && user.isAdmin;
        execute = list = false;
        if (!permitted || !user.player) return;
        try { run(user, parts.Length == 1 ? "" : parts[1].Trim()); }
        catch (Exception ex) { Fail(ex); Tell(user, "Command failed. Check the server log."); }
    }

    public static void Tell(SteamPlayer to, string message)
    {
        if (to != null) ChatManager.serverSendMessage(message, Color.cyan, null, to, EChatMode.SAY, null, false);
    }
    public static void Audit(string text) => CommandWindow.Log("[VanillaCore] " + text);
    public static void Fail(Exception ex) => CommandWindow.LogError("[VanillaCore] " + ex);
}

public static class Store
{
    static string folder;
    internal static void Init()
    {
        folder = Path.GetFullPath(ReadWrite.PATH + ServerSavedata.transformPath("/VanillaCore"));
        Directory.CreateDirectory(folder);
        ServerLoop.Audit(folder);
    }
    public static T Read<T>(string name) where T : class, new()
    {
        var path = Path.Combine(folder, name + ".json");
        if (!File.Exists(path)) Save(name, new T());
        return JsonConvert.DeserializeObject<T>(File.ReadAllText(path),
            new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error })
            ?? throw new InvalidDataException(path);
    }
    public static void Save(string name, object value)
    {
        string path = Path.Combine(folder, name + ".json");
        File.WriteAllText(path + ".tmp", JsonConvert.SerializeObject(value, Formatting.Indented));
        if (File.Exists(path)) File.Replace(path + ".tmp", path, path + ".bak");
        else File.Move(path + ".tmp", path);
    }
}

public static class Discipline
{
    public static string Ban(SteamPlayer target, CSteamID judge, uint minutes, string reason,
        bool useIp = true, bool useHwids = true)
    {
        if (target.isAdmin) return "You cannot ban an administrator.";
        return Record(target.playerID.steamID, judge, minutes, reason, target, useIp, useHwids);
    }

    public static string BanOffline(CSteamID id, uint minutes, string reason)
    {
        if (!id.IsValid() || !id.BIndividualAccount() || SteamAdminlist.checkAdmin(id))
            return "Invalid SteamID64 or protected administrator.";
        return Record(id, CSteamID.Nil, minutes, reason, null, false, false);
    }

    static string Record(CSteamID id, CSteamID judge, uint minutes, string reason, SteamPlayer target,
        bool useIp, bool useHwids)
    {
        if (id == judge) return "You cannot ban yourself.";
        uint duration = minutes == 0 ? SteamBlacklist.PERMANENT : checked(minutes * 60);
        var ip = useIp ? target.getIPv4AddressOrZero() : 0u;
        var ids = useHwids ? target.playerID.GetHwids()?.Where(x => x != null && x.Length > 0).ToArray() : null;
        if (System.Text.Encoding.UTF8.GetByteCount(reason) > 160) return "Reason exceeds 160 UTF-8 bytes.";
        // The native list updates only duration and reason on an existing row.
        SteamBlacklist.list.RemoveAll(row => row.playerID == id && row.isExpired);
        if (SteamBlacklist.list.Any(row => row.playerID == id)) return "This SteamID already has an active ban.";
        if (!Provider.requestBanPlayer(judge, id, ip, ids, reason, duration)
            || !SteamBlacklist.list.Any(row => row.playerID == id))
            return "The server did not confirm the ban.";
        SteamBlacklist.save();
        string result = $"Banned {id} for " + (minutes == 0 ? "365 days" : $"{minutes} min")
            + ", SteamID" + (ip != 0 ? " + IP" : useIp ? " (IP unavailable)" : "")
            + (ids?.Length > 0 ? " + HWID" : useHwids ? " (HWID unavailable)" : "")
            + (target == null ? " only (offline)" : "");
        ServerLoop.Audit($"{judge} | {result} | {reason}");
        return result;
    }
}
