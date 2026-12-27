using System;
using System.Globalization;
using System.Linq;
using SDG.Unturned;
using Steamworks;
using static VanillaCore.ServerLoop;

namespace VanillaCore;

public sealed class Bans : Feature
{
    const string Usage = "ban <SteamID64 or \"exact name\"> [minutes, 0 = 365 days] [reason]";
    Command original;
    BanCommand replacement;

    public override void Start()
    {
        Register("ban", Run);
        original = Commander.commands.FirstOrDefault(c => c is CommandBan &&
            string.Equals(c.command, "ban", StringComparison.OrdinalIgnoreCase));
        if (original != null) Commander.deregister(original);
        replacement = new BanCommand(original);
        Commander.register(replacement);
    }

    public override void Stop()
    {
        if (Commander.commands == null) return;
        if (replacement != null) Commander.deregister(replacement);
        if (original != null && !Commander.commands.Contains(original)) Commander.register(original);
    }

    sealed class BanCommand : Command
    {
        readonly Command vanilla;
        internal BanCommand(Command original)
        {
            vanilla = original;
            _command = "ban";
            _info = "Ban a player by SteamID and available IP and HWIDs.";
            _help = Usage;
        }
        protected override void execute(CSteamID executor, string args)
        {
            if (executor == CSteamID.Nil)
            {
                // Keep the native console syntax for existing scripts using slash separators.
                string first = args.TrimStart().Split(new[] {' ', '\t'}, 2)[0];
                if (vanilla != null && first.Contains("/") && !first.StartsWith("\""))
                { vanilla.check(executor, vanilla.command, args); return; }
                Run(null, args);
                return;
            }
            var user = PlayerTool.getSteamPlayer(executor);
            if (user != null && user.isAdmin) Run(user,args);
        }
    }

    static void Run(SteamPlayer admin, string args)
    {
        bool console = admin == null;
        void Reply(string text)
        {
            if (console) Audit(text);
            else Tell(admin,text);
        }
        if (!BanArguments.TryParse(args, out var cmd))
        { Reply(console ? Usage : "/" + Usage); return; }

        string name = cmd.Target;
        bool numeric = ulong.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out ulong number);
        var matches = Provider.clients.Where(c => numeric ? c.playerID.steamID.m_SteamID == number :
            string.Equals(c.playerID.characterName, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(c.playerID.playerName, name, StringComparison.OrdinalIgnoreCase)).ToList();
        string result;
        if (matches.Count == 0 && console && numeric && name.Length == 17)
            result = Discipline.BanOffline(new CSteamID(number), cmd.Minutes, cmd.Reason);
        else if (matches.Count != 1)
        {
            Reply(matches.Count == 0 ? "Player not found. Use SteamID64 or the exact name in quotes."
                : "Multiple players match. Use SteamID64.");
            return;
        }
        else
        {
            var id = console ? CSteamID.Nil : admin.playerID.steamID;
            if (!console && matches[0].playerID.steamID == id)
            { Reply("You cannot ban yourself."); return; }
            result = Discipline.Ban(matches[0], id, cmd.Minutes, cmd.Reason);
        }
        // Successful bans have already been written to the server log by Discipline.
        if (!console || !result.StartsWith("Banned ", StringComparison.Ordinal)) Reply(result);
    }
}
